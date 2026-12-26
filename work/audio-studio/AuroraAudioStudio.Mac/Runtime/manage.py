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

SOURCES = {
    "ace": ("ace-step", "https://github.com/ace-step/ACE-Step-1.5.git"),
    "seed": ("seed-vc", "https://github.com/Plachtaa/seed-vc.git"),
    "indextts": ("index-tts", "https://github.com/index-tts/index-tts.git"),
}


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


def _resolve_indextts_ref(url):
    """Resolve latest formal GitHub release tag for index-tts; raise if upstream lookup fails."""
    import urllib.error
    confirmed_no_release = False
    api_error = None
    try:
        info = source_updates.metadata("https://api.github.com/repos/index-tts/index-tts/releases/latest")
        if not info.get("draft") and not info.get("prerelease"):
            tag = (info.get("tag_name") or "").strip()
            if tag and not tag.startswith("-") and ".." not in tag and not any(c.isspace() for c in tag):
                return tag
    except urllib.error.HTTPError as err:
        if err.code == 404:
            confirmed_no_release = True
        else:
            api_error = err
    except Exception as err:
        api_error = err
    try:
        out = subprocess.check_output(["git", "ls-remote", "--tags", "--refs", url], text=True, timeout=30)
    except Exception as git_err:
        raise RuntimeError(f"无法查询 IndexTTS-2.5 官方正式版标签，已保留现有版本：{api_error or git_err}") from git_err
    tags = []
    for line in out.splitlines():
        parts = line.split("\t", 1)
        if len(parts) == 2 and parts[1].startswith("refs/tags/"):
            t = parts[1][len("refs/tags/"):].strip()
            if re.fullmatch(r"v?\d+(?:\.\d+)+", t):
                nums = tuple(int(x) for x in t.lstrip("vV").split("."))
                tags.append((nums, t))
    if tags:
        tags.sort()
        return tags[-1][1]
    if confirmed_no_release:
        return None
    raise RuntimeError("无法验证 IndexTTS-2.5 官方正式版标签，已保留现有版本。")


def _restore_source_backup(source_backup_info):
    if not isinstance(source_backup_info, tuple) or len(source_backup_info) != 2:
        return
    source, source_backup = source_backup_info
    if source_backup and source_backup.exists():
        if source.exists():
            failed = source.with_name(source.name + ".failed-" + uuid.uuid4().hex)
            try:
                source.rename(failed)
                shutil.rmtree(failed, ignore_errors=True)
            except Exception:
                shutil.rmtree(source, ignore_errors=True)
        source_backup.rename(source)


def _finalize_source_backup(source_backup_info, retain_previous=False):
    if not isinstance(source_backup_info, tuple) or len(source_backup_info) != 2:
        return
    source, source_backup = source_backup_info
    if not source_backup or not source_backup.exists():
        return
    if retain_previous:
        prev_slot = source.with_name(source.name + ".previous")
        if prev_slot.exists():
            archived = source.with_name(f"{source.name}.backup-{time.strftime('%Y%m%d-%H%M%S')}-{uuid.uuid4().hex[:8]}")
            prev_slot.rename(archived)
        source_backup.rename(prev_slot)
    else:
        archived = source.with_name(f"{source.name}.backup-{time.strftime('%Y%m%d-%H%M%S')}-{uuid.uuid4().hex[:8]}")
        source_backup.rename(archived)


def environment(root, family, repair=False, update_source=False, defer_backup_cleanup=False):
    source = None
    source_backup = None
    source_replaced = False
    if family in SOURCES:
        name, url = SOURCES[family]
        source = root / "sources" / name
        source.parent.mkdir(parents=True, exist_ok=True)
        missing_entry = family == "indextts" and not (source / "webui.py").is_file()
        needs_clone = not (source / ".git").exists() or missing_entry or (family == "indextts" and (repair or update_source))
        if needs_clone:
            staging = source.with_name(source.name + ".clone-" + uuid.uuid4().hex)
            backup = source.with_name(source.name + ".prev-" + uuid.uuid4().hex)
            try:
                clone_cmd = ["git", "clone", "--depth", "1"]
                if family == "indextts":
                    tag = _resolve_indextts_ref(url)
                    if tag:
                        clone_cmd += ["--branch", tag]
                clone_cmd += [url, str(staging)]
                subprocess.run(clone_cmd, check=True)
                if family == "indextts" and not (staging / "webui.py").is_file():
                    raise RuntimeError("IndexTTS-2.5 代码缺少 webui.py。")
                if source.exists():
                    source.rename(backup)
                    source_backup = backup
                staging.rename(source)
                source_replaced = True
            except BaseException:
                if backup.exists() and not source.exists():
                    backup.rename(source)
                if staging.exists():
                    shutil.rmtree(staging, ignore_errors=True)
                raise
    backup_info = (source, source_backup) if source is not None and source_backup is not None else None
    try:
        active = environment_path(root, family)
        marker = active / "aurora-runtime.json"
        needs_source_rebuild = source_replaced and family == "indextts"
        if update_source and not repair and family in source_updates.PACKAGES and marker.exists():
            check_info = source_updates.check(active, family)
            needs_source_rebuild = bool(check_info.get("available")) and not bool(check_info.get("newer_local"))
        if repair or not marker.exists() or needs_source_rebuild:
            emit("progress", stage="安装 Mac 运行环境", model=family)
            install(root, family, repair=repair or needs_source_rebuild, update_source=update_source)
    except BaseException:
        _restore_source_backup(backup_info)
        raise
    if defer_backup_cleanup:
        return backup_info
    _finalize_source_backup(backup_info, retain_previous=False)
    return None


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
        msg = "Qwen3 ForcedAligner 词级对齐模型文件校验通过，将在 Qwen3-ASR 字幕任务中自动启用。" if model == "qwen3-forced-aligner" else "模型文件校验通过；与 Windows 原版相同，此组件仅提供模型管理。"
        emit("completed", model=model, message=msg)
        return
    if family == "indextts" and not (root / "sources/index-tts/webui.py").is_file():
        raise RuntimeError("缺少 IndexTTS-2.5 推理代码（webui.py），请修复模型。")
    python = environment_path(root, family) / "bin/python"
    probe_expr = (
        f"import sys, torch, gradio; sys.path.insert(0, {str(root / 'sources/index-tts')!r}); from indextts.infer_v2_5 import IndexTTS2"
        if family == "indextts"
        else "import " + IMPORTS[family]
    )
    subprocess.run([str(python), "-c", probe_expr], check=True, timeout=180)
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
        source_backup_info = None
        try:
            if family == "acemusic-flash":
                with FileLock(str(base / ".lock"), timeout=0):
                    _install_acemusic_flash(base, update=command == "update")
                if command == "update":
                    write_atomic(base / "current/update-status.json", json.dumps(dict(at=time.time(), available=False, message="模型更新完成。", updates=[])))
                return
            if not CATALOG[model].get("download_only"):
                source_update = command == "update" and family in source_updates.PACKAGES
                source_backup_info = environment(
                    root, family,
                    repair=command == "repair",
                    update_source=source_update or (command == "update" and family == "indextts"),
                    defer_backup_cleanup=True,
                )
            prev_receipt_before = (base / "previous" / "receipt.json").read_bytes() if (base / "previous" / "receipt.json").is_file() else None
            if family == "subtitle-edit":
                from subtitle_edit import install as install_editor
                with FileLock(str(base / ".lock"), timeout=0):
                    install_editor(base, update=command=="update")
            else:
                download(root, model, update=command=="update")
            check(root, model)
            if family == "indextts" and env_pointer.is_file() and (base / "current").is_dir():
                write_atomic(base / "current" / "paired-runtime.txt", env_pointer.read_text(encoding="utf-8").strip())
            prev_receipt_after = (base / "previous" / "receipt.json").read_bytes() if (base / "previous" / "receipt.json").is_file() else None
            weights_rotated = prev_receipt_after is not None and prev_receipt_after != prev_receipt_before
            _finalize_source_backup(source_backup_info, retain_previous=(family == "indextts" and weights_rotated))
            if command == "update":
                write_atomic(base / "current/update-status.json", json.dumps(dict(at=time.time(), available=False, message="模型更新完成。", updates=[])))
        except Exception as error:
            _restore_source_backup(source_backup_info)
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
            src_current = root / "sources" / "index-tts" if family == "indextts" else None
            src_prev = root / "sources" / "index-tts.previous" if family == "indextts" else None
            src_swap = root / "sources" / "index-tts.swap" if family == "indextts" else None
            env_pointer = root / "envs" / (family + ".active")
            old_env_name = env_pointer.read_text(encoding="utf-8").strip() if env_pointer.is_file() else None
            target_env_name = None
            if family == "indextts" and (previous / "paired-runtime.txt").is_file():
                candidate_env = (previous / "paired-runtime.txt").read_text(encoding="utf-8").strip()
                if candidate_env and "/" not in candidate_env and "\\" not in candidate_env and ".." not in candidate_env and (root / "envs" / candidate_env).is_dir():
                    target_env_name = candidate_env
            moved_src_to_swap = False
            moved_prev_to_src = False
            switched_env = False
            current.rename(temporary)
            try:
                previous.rename(current)
                if src_current is not None and src_prev is not None and src_prev.is_dir() and src_swap is not None:
                    if src_swap.exists():
                        raise RuntimeError("检测到未完成的 IndexTTS-2.5 源码切换，请先修复。")
                    if src_current.exists():
                        src_current.rename(src_swap)
                        moved_src_to_swap = True
                    src_prev.rename(src_current)
                    moved_prev_to_src = True
                if target_env_name and target_env_name != old_env_name:
                    write_atomic(env_pointer, target_env_name)
                    switched_env = True
                check(root, model)
            except BaseException:
                if switched_env and old_env_name and (root / "envs" / old_env_name).is_dir():
                    try:
                        write_atomic(env_pointer, old_env_name)
                    except Exception:
                        pass
                if moved_prev_to_src and src_current is not None and src_prev is not None and src_current.exists() and not src_prev.exists():
                    src_current.rename(src_prev)
                if moved_src_to_swap and src_current is not None and src_swap is not None and src_swap.exists() and not src_current.exists():
                    src_swap.rename(src_current)
                if current.exists():
                    current.rename(previous)
                temporary.rename(current)
                raise
            temporary.rename(previous)
            if moved_src_to_swap and src_swap is not None and src_prev is not None and src_swap.exists():
                src_swap.rename(src_prev)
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
