"""Formal-release-first source tracking for packages no longer maintained on PyPI."""
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request

PACKAGES = {
    "roformer": ("bs-roformer-infer", "openmirlab/bs-roformer-infer"),
    "mt3": ("mt3-infer", "openmirlab/mt3-infer"),
}
_CACHE_TTL_SECONDS = 300
_MEMORY_CACHE = {}


def _cache_path():
    return Path(tempfile.gettempdir()) / "aurora-github-meta-cache.json"


def _read_cached_metadata(url):
    now = time.time()
    entry = _MEMORY_CACHE.get(url)
    if entry and now - entry[0] < _CACHE_TTL_SECONDS:
        return entry[1]
    try:
        path = _cache_path()
        if path.is_file():
            data = json.loads(path.read_text(encoding="utf-8"))
            disk_entry = data.get(url)
            if isinstance(disk_entry, dict) and now - float(disk_entry.get("at", 0)) < _CACHE_TTL_SECONDS:
                _MEMORY_CACHE[url] = (float(disk_entry["at"]), disk_entry["value"])
                return disk_entry["value"]
    except Exception:
        pass
    return None


def _write_cached_metadata(url, value):
    now = time.time()
    _MEMORY_CACHE[url] = (now, value)
    try:
        path = _cache_path()
        data = json.loads(path.read_text(encoding="utf-8")) if path.is_file() else {}
        data = {k: v for k, v in data.items() if isinstance(v, dict) and now - float(v.get("at", 0)) < _CACHE_TTL_SECONDS}
        data[url] = dict(at=now, value=value)
        tmp = path.with_suffix(".tmp")
        tmp.write_text(json.dumps(data), encoding="utf-8")
        os.replace(tmp, path)
    except Exception:
        pass


def metadata(url):
    cached = _read_cached_metadata(url)
    if cached is not None:
        return cached
    headers = {"User-Agent": "Aurora-Audio-Studio", "Accept": "application/vnd.github+json"}
    token = os.environ.get("GITHUB_TOKEN") or os.environ.get("GH_TOKEN")
    if token:
        headers["Authorization"] = f"Bearer {token.strip()}"
    request = urllib.request.Request(url, headers=headers)
    with urllib.request.urlopen(request, timeout=30) as response:
        value = json.load(response)
    _write_cached_metadata(url, value)
    return value


def _head_via_git_ls_remote(repo):
    url = "https://github.com/" + repo + ".git"
    try:
        output = subprocess.check_output(["git", "ls-remote", url, "HEAD"], text=True, timeout=30)
        for line in output.splitlines():
            parts = line.split("\t", 1)
            if len(parts) == 2 and re.fullmatch(r"[0-9a-f]{40}", parts[0].strip()):
                return parts[0].strip()
    except Exception:
        pass
    return ""


def _tag_commit_via_git_ls_remote(repo, tag):
    url = "https://github.com/" + repo + ".git"
    output = subprocess.check_output(
        ["git", "ls-remote", "--tags", url, f"refs/tags/{tag}", f"refs/tags/{tag}^{{}}"],
        text=True,
        timeout=30,
    )
    direct = ""
    deref = ""
    exact_ref = "refs/tags/" + tag
    deref_ref = exact_ref + "^{}"
    for line in output.splitlines():
        parts = line.split("\t", 1)
        if len(parts) != 2:
            continue
        sha, ref = parts[0].strip(), parts[1].strip()
        if not re.fullmatch(r"[0-9a-f]{40}", sha):
            continue
        if ref == deref_ref:
            deref = sha
        elif ref == exact_ref:
            direct = sha
    sha = deref or direct
    if not re.fullmatch(r"[0-9a-f]{40}", sha):
        raise ValueError("Unable to resolve exact formal release tag commit via git ls-remote")
    return dict(repository=url, commit=sha, tag=tag, date="", version=tag)


def _latest_formal_tag_via_redirect(repo):
    url = f"https://github.com/{repo}/releases/latest"
    request = urllib.request.Request(url, headers={"User-Agent": "Aurora-Audio-Studio"})
    with urllib.request.urlopen(request, timeout=30) as response:
        final_url = response.geturl()
    tag_match = re.search(r"/releases/tag/([^/?#]+)$", final_url)
    if tag_match:
        return urllib.parse.unquote(tag_match.group(1)), False
    if re.search(r"/releases/?$", final_url):
        return "", True
    raise ValueError("Unable to confirm formal release from GitHub redirect")


def _release_via_git_ls_remote(repo):
    url = "https://github.com/" + repo + ".git"
    formal_tag, confirmed_no_release = _latest_formal_tag_via_redirect(repo)
    if formal_tag:
        return _tag_commit_via_git_ls_remote(repo, formal_tag)
    if confirmed_no_release:
        sha = _head_via_git_ls_remote(repo)
        if not re.fullmatch(r"[0-9a-f]{40}", sha):
            raise ValueError("Invalid upstream source revision")
        return dict(repository=url, commit=sha, tag="", date="", version=sha[:8])
    raise ValueError("Unable to resolve formal release tag via git ls-remote")


def release(family):
    _, repo = PACKAGES[family]
    base = "https://api.github.com/repos/" + repo
    try:
        version = metadata(base + "/releases/latest")
    except urllib.error.HTTPError as error:
        if error.code in (403, 429):
            return _release_via_git_ls_remote(repo)
        if error.code != 404:
            raise
        version = None
    try:
        if version is None:
            tag = ""
            commit = metadata(base + "/commits?per_page=1")[0]
        else:
            if version.get("draft") or version.get("prerelease"):
                raise ValueError("Expected a formal release")
            tag = version["tag_name"]
            commit = metadata(base + "/commits/" + urllib.parse.quote(tag, safe=""))
    except urllib.error.HTTPError as error:
        if error.code in (403, 429):
            if version is not None and tag:
                return _tag_commit_via_git_ls_remote(repo, tag)
            return _release_via_git_ls_remote(repo)
        raise
    sha = commit["sha"]
    if not re.fullmatch(r"[0-9a-f]{40}", sha):
        raise ValueError("Invalid upstream source revision")
    date = commit["commit"]["committer"]["date"][:10].replace("-", ".")
    return dict(repository="https://github.com/" + repo + ".git", commit=sha, tag=tag, date=date,
                version=tag or date + "+" + sha[:8])


def installed_source(environment):
    receipt = environment / "aurora-runtime.json"
    return json.loads(receipt.read_text(encoding="utf-8")).get("source") if receipt.exists() else None


def check(environment, family):
    target = release(family)
    local = installed_source(environment)
    version = ""
    if local is None:
        package = PACKAGES[family][0].replace("-", "_")
        paths = list(environment.glob("lib/python*/site-packages/" + package + "-*.dist-info/METADATA"))
        if len(paths) == 1:
            version = next((line[9:].strip() for line in paths[0].read_text(encoding="utf-8").splitlines() if line.startswith("Version: ")), "")
            direct = paths[0].with_name("direct_url.json")
            if direct.exists():
                info = json.loads(direct.read_text(encoding="utf-8"))
                if info.get("vcs_info", {}).get("vcs") != "git" or info.get("url", "").removesuffix(".git") != target["repository"].removesuffix(".git"):
                    raise ValueError("无法读取已安装版本")
                local = dict(repository=target["repository"], commit=info["vcs_info"].get("commit_id", ""))
    numbers = lambda value: tuple(map(int, value.split("."))) + (0,) * (4 - len(value.split(".")))
    if local is not None:
        if local.get("repository") != target["repository"] or not re.fullmatch(r"[0-9a-f]{40}", local.get("commit", "")):
            raise ValueError("无法读取已安装版本")
        if local["commit"] == target["commit"]:
            status = "identical"
        else:
            try:
                status = metadata(
                    "https://api.github.com/repos/" + PACKAGES[family][1] + "/compare/" + local["commit"] + "..." + target["commit"])["status"]
            except urllib.error.HTTPError as error:
                if error.code not in (403, 429):
                    raise
                local_ver = (local.get("tag") or version).lstrip("vV")
                formal = target["tag"].lstrip("vV")
                if re.fullmatch(r"\d+(\.\d+){1,3}", local_ver) and re.fullmatch(r"\d+(\.\d+){1,3}", formal):
                    if numbers(local_ver) > numbers(formal):
                        status = "behind"
                    elif numbers(local_ver) < numbers(formal):
                        status = "ahead"
                    else:
                        raise ValueError("无法读取已安装版本")
                else:
                    raise ValueError("无法读取已安装版本")
        if status not in ("ahead", "behind", "identical"):
            raise ValueError("无法读取已安装版本")
        current = status != "ahead"
        newer = status == "behind"
    else:
        formal = target["tag"].lstrip("vV")
        if not re.fullmatch(r"\d+(\.\d+){1,3}", version) or not re.fullmatch(r"\d+(\.\d+){1,3}", formal):
            raise ValueError("无法读取已安装版本")
        current, newer = numbers(version) >= numbers(formal), numbers(version) > numbers(formal)
    unreleased = ""
    if target["tag"]:
        head = ""
        try:
            head = metadata("https://api.github.com/repos/" + PACKAGES[family][1] + "/commits?per_page=1")[0]["sha"]
        except urllib.error.HTTPError as error:
            if error.code not in (403, 429):
                raise
            head = _head_via_git_ls_remote(PACKAGES[family][1])
        if head:
            if not re.fullmatch(r"[0-9a-f]{40}", head):
                raise ValueError("Invalid upstream source revision")
            if head != target["commit"]:
                unreleased = head[:8]
    return dict(available=not current, newer_local=newer, target=target, unreleased=unreleased)
