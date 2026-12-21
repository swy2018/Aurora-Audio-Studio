"""Model lifecycle commands. All mutations are scoped to catalog-owned paths."""
import argparse
import json
import os
from pathlib import Path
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
    marker = environment_path(root, family) / "aurora-runtime.json"
    if repair or not marker.exists():
        emit("progress", stage="安装 Mac 运行环境", model=family)
        install(root, family, repair=repair, update_source=update_source)


def _install_acemusic_flash(base):
    import tarfile
    import urllib.request
    emit("progress", model="ace-music-flash", stage="正在获取 ACE Music V1 Flash 官方发行版")
    req = urllib.request.Request("https://api.github.com/repos/ACE-Music/ACE-Music-V1-Flash/releases/latest",
                                 headers={"User-Agent": "Aurora-Audio-Studio", "Accept": "application/vnd.github+json"})
    with urllib.request.urlopen(req, timeout=45) as resp:
        rel = json.load(resp)
    tag = rel["tag_name"]
    asset = next((a for a in rel.get("assets", []) if a["name"] == "acemusic-darwin-arm64.tar.gz"), None)
    if not asset:
        raise RuntimeError("官方发行版缺少 acemusic-darwin-arm64.tar.gz。")
    expected = (asset.get("digest") or "").removeprefix("sha256:")
    downloads = base / "downloads"
    downloads.mkdir(parents=True, exist_ok=True)
    archive = downloads / f"acemusic-darwin-arm64-{tag}.tar.gz"
    pending = archive.with_suffix(".partial")
    emit("progress", model="ace-music-flash", stage=f"正在下载 ACE Music V1 Flash {tag}")
    with urllib.request.urlopen(urllib.request.Request(asset["browser_download_url"], headers={"User-Agent": "Aurora-Audio-Studio"}), timeout=120) as r, pending.open("wb") as out:
        shutil.copyfileobj(r, out)
    if expected and digest(pending) != expected:
        pending.unlink(missing_ok=True)
        raise ValueError("ACE Music V1 Flash SHA-256 校验失败。")
    pending.replace(archive)
    current = base / "current"
    current.mkdir(parents=True, exist_ok=True)
    with tarfile.open(archive, "r:gz") as tf:
        member = next((m for m in tf.getmembers() if Path(m.name).name == "acemusic" and m.isfile()), None)
        if not member:
            raise RuntimeError("压缩包中未找到 acemusic 可执行文件。")
        exe = current / "acemusic"
        with tf.extractfile(member) as src, exe.open("wb") as dst:
            shutil.copyfileobj(src, dst)
        exe.chmod(0o755)
    models_dir = current / "models"
    models_dir.mkdir(parents=True, exist_ok=True)
    emit("progress", model="ace-music-flash", stage="正在自动配置 ACE Music V1 Flash 运行环境")
    subprocess.run([str(current / "acemusic"), "setup", "--model", "flash", "--models", str(models_dir)], check=True)
    emit("progress", model="ace-music-flash", stage="正在自动下载适配 Apple Silicon 的 ACE Music V1 Flash 权重")
    subprocess.run([str(current / "acemusic"), "download", "--model", "flash", "--models", str(models_dir), "--source", "auto"], check=True)
    write_atomic(current / "receipt.json", json.dumps(dict(model="ace-music-flash", installed_at=time.time(),
                 assets=[dict(revision=tag)], files=[dict(path="acemusic", size=(current / "acemusic").stat().st_size, sha256=digest(current / "acemusic"))])))
    write_atomic(current / "health.json", json.dumps(dict(at=time.time(), files=True, imports=True, inference=False)))
    emit("completed", model="ace-music-flash", message=f"ACE Music V1 Flash {tag} 已安装并配置完成。")


def _check(root, model, deep=True):
    family = CATALOG[model]["family"]
    if family == "acemusic-flash":
        current = root / "models" / model / "current"
        if not (current / "acemusic").is_file():
            raise RuntimeError("未找到 acemusic 可执行文件。")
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
        try:
            if family == "acemusic-flash":
                with FileLock(str(base / ".lock"), timeout=0):
                    _install_acemusic_flash(base)
                if command == "update":
                    write_atomic(base / "current/update-status.json", json.dumps(dict(at=time.time(), available=False, message="模型更新完成。", updates=[])))
                return
            if not CATALOG[model].get("download_only"):
                source_update = command == "update" and family in source_updates.PACKAGES
                environment(root, family, repair=command=="repair" or source_update, update_source=source_update)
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
