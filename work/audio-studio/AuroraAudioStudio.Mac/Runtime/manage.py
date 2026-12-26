"""Model lifecycle commands. All mutations are scoped to catalog-owned paths."""
import argparse
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
import uuid
from filelock import FileLock
from download_models import CATALOG, digest, download, emit, validate_required
from install_environment import install, environment_path, IMPORTS
import source_updates

SOURCES = {"ace": ("ace-step", "https://github.com/ace-step/ACE-Step-1.5.git"), "seed": ("seed-vc", "https://github.com/Plachtaa/seed-vc.git")}


def write_atomic(path, text):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    pending = path.with_name(path.name + ".tmp-" + uuid.uuid4().hex)
    pending.write_text(text, encoding="utf-8")
    os.replace(pending, path)


def trash_model(base):
    helper = Path(__file__).with_name("trash-item")
    if not helper.is_file(): raise RuntimeError("缺少 Mac 回收站组件，请重新安装 Aurora。")
    subprocess.run([str(helper), str(base)], check=True)


def environment(root, family, repair=False, update_source=False):
    if family in SOURCES:
        name, url = SOURCES[family]
        source = root / "sources" / name
        source.parent.mkdir(parents=True, exist_ok=True)
        if not (source / ".git").exists():
            staging = source.with_name(source.name + ".clone-" + uuid.uuid4().hex)
            try:
                subprocess.run(["git", "clone", "--depth", "1", url, str(staging)], check=True)
                if source.exists():
                    shutil.rmtree(source)
                staging.rename(source)
            except BaseException:
                if staging.exists():
                    shutil.rmtree(staging, ignore_errors=True)
                raise
    active = environment_path(root, family)
    marker = active / "aurora-runtime.json"
    needs_source_rebuild = False
    if update_source and not repair and family in source_updates.PACKAGES and marker.exists():
        check_info = source_updates.check(active, family)
        needs_source_rebuild = bool(check_info.get("available")) and not bool(check_info.get("newer_local"))
    if repair or not marker.exists() or needs_source_rebuild:
        emit("progress", stage="安装 Mac 运行环境", model=family)
        install(root, family, repair=repair or needs_source_rebuild, update_source=update_source)


def _has_acemusic_weights(models_dir):
    models_dir = Path(models_dir)
    if not models_dir.is_dir():
        return False
    for path in models_dir.rglob("*"):
        if path.is_file() and path.suffix.lower() in (".safetensors", ".gguf") and path.stat().st_size > 0:
            return True
    return False


def _find_external_acemusic(base):
    home = Path.home()
    base_resolved = base.resolve()
    bin_candidates = [
        home / ".local/bin/acemusic",
        Path("/opt/homebrew/bin/acemusic"),
        Path("/usr/local/bin/acemusic"),
        Path("/Applications/ACE Music.app/Contents/MacOS/acemusic"),
        Path("/Applications/ACE Music.app/Contents/Resources/acemusic"),
    ]
    which_bin = shutil.which("acemusic")
    if which_bin:
        bin_candidates.insert(1, Path(which_bin))
    ext_bin = None
    for candidate in bin_candidates:
        try:
            if candidate.is_file() and candidate.stat().st_size > 0 and not candidate.resolve().is_relative_to(base_resolved):
                ext_bin = candidate.resolve()
                break
        except OSError:
            continue
    model_candidates = [
        home / ".local/share/acemusic/models",
        home / "Library/Application Support/acemusic/models",
        home / ".config/acemusic/models",
        home / "acemusic/models",
    ]
    cfg = home / ".config/acemusic/settings.json"
    if cfg.is_file():
        try:
            data = json.loads(cfg.read_text(encoding="utf-8"))
            for key in ("models_dir", "modelsDir", "models"):
                val = data.get(key)
                if isinstance(val, str) and val.strip():
                    model_candidates.insert(0, Path(val.strip()).expanduser())
        except Exception:
            pass
    ext_models = None
    for candidate in model_candidates:
        try:
            if candidate.is_dir() and not candidate.resolve().is_relative_to(base_resolved) and _has_acemusic_weights(candidate):
                ext_models = candidate.resolve()
                break
        except OSError:
            continue
    return ext_bin, ext_models


def _cow_copy_tree(src, dst):
    src, dst = Path(src), Path(dst)
    dst.parent.mkdir(parents=True, exist_ok=True)
    if sys.platform == "darwin":
        result = subprocess.run(["/bin/cp", "-cR", str(src), str(dst)], capture_output=True, text=True)
        if result.returncode == 0:
            return
        if dst.exists():
            shutil.rmtree(dst, ignore_errors=True)
    shutil.copytree(src, dst)


def _detect_acemusic_version(exe):
    try:
        out = subprocess.check_output([str(exe), "--version"], text=True, stderr=subprocess.STDOUT, timeout=15).strip()
        import re
        match = re.search(r"v?\d+\.\d+\.\d+", out)
        if match:
            return match.group(0)
    except Exception:
        pass
    return "local"


def _import_external_acemusic(base, ext_bin, ext_models):
    emit("progress", model="ace-music-flash", stage="检测到本机已安装 ACE Music V1 Flash，正在零拷贝导入")
    staging = base / ("staging-" + uuid.uuid4().hex)
    staging.mkdir(parents=True, exist_ok=True)
    try:
        exe = staging / "acemusic"
        shutil.copy2(ext_bin, exe)
        exe.chmod(0o755)
        _cow_copy_tree(ext_models, staging / "models")
        version = _detect_acemusic_version(exe)
        write_atomic(staging / "receipt.json", json.dumps(dict(
            model="ace-music-flash",
            origin="external",
            installed_at=time.time(),
            assets=[dict(revision=version)],
            files=[dict(path="acemusic", size=exe.stat().st_size, sha256=digest(exe))]
        )))
        write_atomic(staging / "health.json", json.dumps(dict(at=time.time(), files=True, imports=True, inference=False)))
        current = base / "current"
        previous = base / "previous"
        if current.exists():
            if previous.exists():
                shutil.rmtree(previous)
            current.rename(previous)
        try:
            staging.rename(current)
        except BaseException:
            if previous.exists() and not current.exists():
                previous.rename(current)
            raise
        emit("completed", model="ace-music-flash", message=f"已零拷贝导入本机 ACE Music V1 Flash ({version})，无需重复下载权重。")
    except BaseException:
        if staging.exists():
            shutil.rmtree(staging, ignore_errors=True)
        raise


def _install_acemusic_flash(base, update=False):
    import tarfile
    import urllib.request
    current = base / "current"
    ext_bin, ext_models = _find_external_acemusic(base)
    if not update and not (current / "acemusic").is_file() and ext_bin and ext_models:
        _import_external_acemusic(base, ext_bin, ext_models)
        return
    emit("progress", model="ace-music-flash", stage="正在获取 ACE Music V1 Flash 官方发行版")
    import urllib.error
    try:
        rel = source_updates.metadata("https://api.github.com/repos/ACE-Music/ACE-Music-V1-Flash/releases/latest")
        tag = rel["tag_name"]
        asset = next((a for a in rel.get("assets", []) if a["name"] == "acemusic-darwin-arm64.tar.gz"), None)
        if not asset:
            raise RuntimeError("官方发行版缺少 acemusic-darwin-arm64.tar.gz。")
        download_url = asset["browser_download_url"]
        expected = (asset.get("digest") or "").removeprefix("sha256:")
        if not re.fullmatch(r"[0-9a-fA-F]{64}", expected):
            raise RuntimeError("官方发行版缺少有效的 SHA-256 校验摘要，已停止安装。")
    except urllib.error.HTTPError as err:
        if err.code not in (403, 429):
            raise
        latest_req = urllib.request.Request("https://github.com/ACE-Music/ACE-Music-V1-Flash/releases/latest", headers={"User-Agent": "Aurora-Audio-Studio"})
        with urllib.request.urlopen(latest_req, timeout=30) as latest_resp:
            tag_match = re.search(r"/releases/tag/([^/?#]+)$", latest_resp.geturl())
        if not tag_match:
            raise RuntimeError("无法验证 ACE Music V1 Flash 官方正式版标签。")
        tag = tag_match.group(1)
        expanded_url = f"https://github.com/ACE-Music/ACE-Music-V1-Flash/releases/expanded_assets/{tag}"
        with urllib.request.urlopen(urllib.request.Request(expanded_url, headers={"User-Agent": "Aurora-Audio-Studio"}), timeout=45) as resp:
            expanded_html = resp.read().decode("utf-8", errors="replace")
        expected = ""
        found_asset = False
        for li in re.findall(r"<li\b[^>]*>.*?</li>", expanded_html, flags=re.IGNORECASE | re.DOTALL):
            if re.search(r"/releases/download/[^\"'\s]+/acemusic-darwin-arm64\.tar\.gz[\"']", li):
                found_asset = True
                m = re.search(r"sha256:([0-9a-f]{64})", li, flags=re.IGNORECASE)
                if m:
                    expected = m.group(1).lower()
                break
        if not found_asset:
            raise RuntimeError("官方发行版缺少 acemusic-darwin-arm64.tar.gz。")
        if not expected:
            raise RuntimeError("当前受 GitHub API 限流影响且无法获取官方 SHA-256 校验摘要，已停止安装。")
        download_url = f"https://github.com/ACE-Music/ACE-Music-V1-Flash/releases/download/{tag}/acemusic-darwin-arm64.tar.gz"
    downloads = base / "downloads"
    downloads.mkdir(parents=True, exist_ok=True)
    archive = downloads / f"acemusic-darwin-arm64-{tag}.tar.gz"
    pending = archive.with_suffix(".partial")
    emit("progress", model="ace-music-flash", stage=f"正在下载 ACE Music V1 Flash {tag}")
    with urllib.request.urlopen(urllib.request.Request(download_url, headers={"User-Agent": "Aurora-Audio-Studio"}), timeout=120) as r, pending.open("wb") as out:
        shutil.copyfileobj(r, out)
    if expected and digest(pending).lower() != expected.lower():
        pending.unlink(missing_ok=True)
        raise ValueError("ACE Music V1 Flash SHA-256 校验失败。")
    pending.replace(archive)
    staging = base / ("staging-" + uuid.uuid4().hex)
    staging.mkdir(parents=True, exist_ok=True)
    try:
        with tarfile.open(archive, "r:gz") as tf:
            member = next((m for m in tf.getmembers() if Path(m.name).name == "acemusic" and m.isfile()), None)
            if not member:
                raise RuntimeError("压缩包中未找到 acemusic 可执行文件。")
            exe = staging / "acemusic"
            with tf.extractfile(member) as src, exe.open("wb") as dst:
                shutil.copyfileobj(src, dst)
            exe.chmod(0o755)
        models_dir = staging / "models"
        existing_models = current / "models"
        if _has_acemusic_weights(existing_models):
            emit("progress", model="ace-music-flash", stage="正在零拷贝复用现有 ACE Music 权重")
            _cow_copy_tree(existing_models, models_dir)
        elif ext_models:
            emit("progress", model="ace-music-flash", stage="正在零拷贝复用本机已有 ACE Music 权重")
            _cow_copy_tree(ext_models, models_dir)
        else:
            models_dir.mkdir(parents=True, exist_ok=True)
        emit("progress", model="ace-music-flash", stage="正在自动配置 ACE Music V1 Flash 运行环境")
        subprocess.run([str(exe), "setup", "--model", "flash", "--models", str(models_dir)], check=True)
        emit("progress", model="ace-music-flash", stage="正在自动下载适配 Apple Silicon 的 ACE Music V1 Flash 权重")
        subprocess.run([str(exe), "download", "--model", "flash", "--models", str(models_dir), "--source", "auto"], check=True)
        if not _has_acemusic_weights(models_dir):
            raise RuntimeError("ACE Music V1 Flash 权重未通过完整性检查，现有版本未被修改。")
        write_atomic(staging / "receipt.json", json.dumps(dict(model="ace-music-flash", installed_at=time.time(),
                     assets=[dict(revision=tag)], files=[dict(path="acemusic", size=exe.stat().st_size, sha256=digest(exe))])))
        write_atomic(staging / "health.json", json.dumps(dict(at=time.time(), files=True, imports=True, inference=False)))
        previous = base / "previous"
        if current.exists():
            if previous.exists():
                shutil.rmtree(previous)
            current.rename(previous)
        try:
            staging.rename(current)
        except BaseException:
            if previous.exists() and not current.exists():
                previous.rename(current)
            raise
        emit("completed", model="ace-music-flash", message=f"ACE Music V1 Flash {tag} 已安装并配置完成。")
    except BaseException:
        if staging.exists():
            shutil.rmtree(staging, ignore_errors=True)
        raise


def _check(root, model, deep=True):
    family = CATALOG[model]["family"]
    if family == "acemusic-flash":
        current = root / "models" / model / "current"
        if not (current / "acemusic").is_file():
            raise RuntimeError("未找到 acemusic 可执行文件。")
        if not _has_acemusic_weights(current / "models"):
            raise RuntimeError("未找到 ACE Music V1 Flash 模型权重文件。")
        write_atomic(current / "health.json", json.dumps(dict(at=time.time(), files=True, imports=True, inference=False)))
        emit("completed", model=model, message="ACE Music V1 Flash 检查通过。")
        return
    current = root / "models" / model / "current"
    receipt = json.loads((current / "receipt.json").read_text())
    if not receipt.get("files"):
        raise RuntimeError("模型安装记录没有权重文件，请修复模型。")
    for f in receipt["files"]:
        relative = Path(f["path"])
        if relative.is_absolute() or ".." in relative.parts:
            raise ValueError("Invalid receipt path")
        p = current / relative
        if not p.is_file() or p.stat().st_size != f["size"] or (deep and digest(p) != f["sha256"]):
            raise RuntimeError("文件缺失或损坏: " + f["path"])
        emit("progress", model=model, stage="校验 " + f["path"])
    validate_required(current, CATALOG[model])
    if family == "subtitle-edit":
        from subtitle_edit import verify, APP
        verify(current / APP)
        write_atomic(current / "health.json", json.dumps(dict(at=time.time(), files=True, imports=False, inference=False)))
        emit("completed", model=model, message="Subtitle Edit 文件、签名与 Apple 公证检查通过。")
        return
    if CATALOG[model].get("download_only"):
        write_atomic(current / "health.json", json.dumps(dict(at=time.time(), files=True, imports=False, inference=False)))
        emit("completed", model=model, message="模型文件校验通过；与 Windows 原版相同，此组件仅提供模型管理。")
        return
    python = environment_path(root, family) / "bin/python"
    subprocess.run([str(python), "-c", "import " + IMPORTS[family]], check=True, timeout=180)
    if family == "transkun":
        subprocess.run([str(python), "-c", "from importlib.resources import files; p=files('transkun')/'pretrained/2.0.pt'; assert p.is_file() and p.stat().st_size>50000000"],check=True)
    write_atomic(current / "health.json", json.dumps(dict(at=time.time(), files=True, imports=True, inference=False)))
    emit("completed", model=model, message="文件校验与运行环境检查通过；生成质量以实际任务为准。")


def check(root, model, deep=True):
    try:
        return _check(root, model, deep)
    except Exception as error:
        current = root / "models" / model / "current"
        if model in CATALOG and current.is_dir() and current.resolve().is_relative_to(root.resolve()):
            write_atomic(current / "health.json", json.dumps(dict(at=time.time(), failed=True, message=str(error)), ensure_ascii=False))
        raise


def action(root, model, command):
    if model not in CATALOG:
        raise ValueError("此模型尚无 Mac 安装适配器。")
    root = root.expanduser().resolve()
    base = root / "models" / model
    base.mkdir(parents=True, exist_ok=True)
    if not base.resolve().is_relative_to(root) or base.is_symlink():
        raise ValueError("模型目录不能指向模型根目录之外。")
    for name in ["current", "previous", "staging"]:
        if (base / name).is_symlink():
            raise ValueError("模型版本目录不能是符号链接。")
    family = CATALOG[model]["family"]
    if family == "subtitle-edit" and command not in ("check", "updates"):
        from subtitle_edit import require_closed
        require_closed(base)
    if command in ("install", "repair", "update"):
        env_pointer = root / "envs" / (family + ".active")
        previous_env_name = env_pointer.read_text(encoding="utf-8").strip() if env_pointer.is_file() else None
        try:
            if family == "acemusic-flash":
                with FileLock(str(base / ".lock"), timeout=0):
                    _install_acemusic_flash(base, update=command == "update")
                if command == "update":
                    write_atomic(base / "current/update-status.json", json.dumps(dict(at=time.time(), available=False, message="模型更新完成。", updates=[])))
                return
            if not CATALOG[model].get("download_only"):
                source_update = command == "update" and family in source_updates.PACKAGES
                environment(root, family, repair=command == "repair", update_source=source_update)
            if family == "subtitle-edit":
                from subtitle_edit import install as install_editor
                with FileLock(str(base / ".lock"), timeout=0):
                    install_editor(base, update=command=="update")
            else:
                download(root, model, update=command=="update")
            check(root, model)
            if command == "update":
                write_atomic(base / "current/update-status.json", json.dumps(dict(at=time.time(), available=False, message="模型更新完成。", updates=[])))
        except Exception as error:
            if previous_env_name and (root / "envs" / previous_env_name).is_dir():
                try:
                    write_atomic(env_pointer, previous_env_name)
                except Exception:
                    pass
            if command == "update" and (base / "current").exists():
                write_atomic(base / "current/update-status.json", json.dumps(dict(at=time.time(), available=True, message="更新未完成，可重试：" + str(error)), ensure_ascii=False))
            raise
    elif command == "check":
        with FileLock(str(base / ".lock"), timeout=0):
            check(root, model)
    elif command == "updates":
        with FileLock(str(base / ".lock"), timeout=0):
            if family == "subtitle-edit":
                from subtitle_edit import updates
                updates(base)
                return
            if family == "acemusic-flash":
                import urllib.error
                current = base / "current"
                old = ""
                if (current / "receipt.json").is_file():
                    assets = json.loads((current / "receipt.json").read_text(encoding="utf-8")).get("assets") or []
                    if assets:
                        old = str(assets[0].get("revision") or "")
                try:
                    latest = source_updates.metadata("https://api.github.com/repos/ACE-Music/ACE-Music-V1-Flash/releases/latest")["tag_name"]
                except urllib.error.HTTPError as error:
                    if error.code not in (403, 429):
                        raise
                    latest = source_updates._release_via_git_ls_remote("ACE-Music/ACE-Music-V1-Flash")["tag"]
                available = bool(old) and old.lstrip("vV") != latest.lstrip("vV")
                msg = f"ACE Music V1 Flash 有新版本：{latest}" if available else f"ACE Music V1 Flash 已是最新版本（{latest}）。"
                result = dict(at=time.time(), available=available, message=msg, updates=[latest] if available else [])
                if current.is_dir():
                    write_atomic(current / "update-status.json", json.dumps(result, ensure_ascii=False))
                emit("completed", model=model, message=msg, updates=result["updates"])
                return
            from huggingface_hub import HfApi
            receipt = json.loads((base / "current/receipt.json").read_text(encoding="utf-8"))
            changes = [a["repo"] for a in receipt["assets"] if "repo" in a and
                (HfApi().space_info if a.get("repo_type") == "space" else HfApi().model_info)(a["repo"]).sha != a["revision"]]
            message = "发现更新：" + ", ".join(changes) if changes else "已检查可追踪的模型权重，未发现更新。源码与运行依赖不在本次检查范围内。"
            code = None
            if family in source_updates.PACKAGES:
                code = source_updates.check(environment_path(root, family), family)
                message = "运行代码：" + code["target"]["version"] + "。未发布源码：" + (code["unreleased"] or "—") + "。权重更新数：" + str(len(changes)) + "。"
                if code.get("newer_local"):
                    message = "本地源码较新，未建议降级。" + message
            result = dict(at=time.time(), available=bool(changes) or bool(code and code["available"]), message=message, updates=changes, source=code)
            write_atomic(base / "current/update-status.json", json.dumps(result, ensure_ascii=False))
            emit("completed", model=model, message=message, updates=changes)
    elif command == "rollback":
        with FileLock(str(base / ".lock"), timeout=0):
            previous, current, temporary = base / "previous", base / "current", base / "swap"
            if not (previous / "receipt.json").exists():
                raise RuntimeError("没有可回退的版本。")
            if temporary.exists():
                raise RuntimeError("检测到未完成的版本切换，请先修复。")
            current.rename(temporary)
            try:
                previous.rename(current)
                check(root, model)
            except BaseException:
                if current.exists():
                    current.rename(previous)
                temporary.rename(current)
                raise
            temporary.rename(previous)
    elif command == "uninstall":
        with FileLock(str(base / ".lock"), timeout=0):
            trash_model(base)
            emit("completed", model=model, message="模型已移到废纸篓，共享运行环境和创作结果已保留。")


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--root", type=Path, required=True)
    p.add_argument("--model", required=True)
    p.add_argument("--action", choices=["install","repair","check","updates","update","rollback","uninstall"],required=True)
    a = p.parse_args()
    try:
        action(a.root, a.model, a.action)
    except Exception as e:
        emit("error", model=a.model, message=str(e))
        raise SystemExit(1)
