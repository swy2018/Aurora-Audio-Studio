"""Create isolated native Mac runtimes. Invoked by Aurora's model manager."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time
import uuid
import re
from filelock import FileLock
import source_updates

PACKAGES = {
    "mt3": ["mt3-infer==0.2.0", "torch==2.8.0", "torchaudio==2.8.0", "torchvision==0.23.0", "transformers==4.45.2", "numpy<2", "setuptools<81"],
    "piano": ["piano-transcription-inference==0.0.6", "torch==2.8.0", "librosa==0.10.2.post1", "numpy<2", "setuptools<81"],
    "f5": ["f5-tts==1.1.22", "torch==2.10.0", "torchaudio==2.10.0", "torchcodec==0.10.0", "datasets>=3", "numpy<2", "setuptools<81", "faster-whisper==1.2.1"],
    "qwen": ["qwen-tts==0.1.1", "torch==2.8.0", "torchaudio==2.8.0", "gradio==5.49.1", "numpy<2", "setuptools<81"],
    "roformer": ["bs-roformer-infer==0.1.5", "torch==2.8.0", "numpy<2"],
    "transkun": ["transkun==2.0.1", "torch==2.8.0", "torchaudio==2.8.0", "ncls==0.0.70", "--only-binary=ncls", "numpy<2", "setuptools<81"],
    "whisper": ["faster-whisper==1.2.1", "soundfile"],
    "qwen_asr": ["transformers>=5.13.0", "torch==2.8.0", "accelerate", "soundfile", "soxr", "nagisa", "soynlp", "numpy"],
    "basic": ["basic-pitch[onnx]==0.4.0", "numpy<2", "setuptools<81"],
    "demucs": ["demucs==4.1.0", "torch==2.8.0", "soundfile", "numpy<2"],
}

IMPORTS = {"ace":"acestep.acestep_v15_pipeline", "seed":"torch,librosa,gradio", "indextts":"torch,gradio", "qwen":"qwen_tts", "qwen_asr":"transformers,torch,soundfile", "roformer":"bs_roformer", "transkun":"transkun.transcribe", "whisper":"faster_whisper", "basic":"basic_pitch", "demucs":"demucs.api", "mt3":"mt3_infer.models.yourmt3.inference_loader", "piano":"piano_transcription_inference", "f5":"f5_tts.infer.utils_infer"}


def environment_path(root, family):
    base = root / "envs"
    pointer = base / (family + ".active")
    if pointer.is_symlink(): raise ValueError("Runtime pointer must not be a symlink")
    name = pointer.read_text(encoding="utf-8").strip() if pointer.exists() else family
    if not re.fullmatch(re.escape(family) + r"(?:-[0-9a-f]{32})?", name):
        raise ValueError("Invalid runtime selection")
    env = base / name
    if env.is_symlink() or env.resolve().parent != base.resolve(): raise ValueError("Invalid runtime directory")
    return env


def _prune_old_environments(base, family, keep_names):
    pattern = re.compile("^" + re.escape(family) + r"(?:-[0-9a-f]{32})?$")
    for entry in base.iterdir():
        if entry.name in keep_names or entry.is_symlink() or not entry.is_dir():
            continue
        if pattern.fullmatch(entry.name):
            shutil.rmtree(entry, ignore_errors=True)


def _run_pip_install(args):
    for attempt in range(3):
        try:
            subprocess.run(args, check=True)
            return
        except subprocess.CalledProcessError:
            if attempt >= 2:
                raise
            time.sleep(2 * (attempt + 1))


def install(root, family, repair=False, update_source=False):
    uv = shutil.which("uv")
    if not uv:
        raise RuntimeError("Aurora 缺少内置 uv 组件，请重新安装完整应用。")
    # A venv cannot safely be renamed after creation: scripts contain absolute paths.
    # https://docs.python.org/3.11/library/venv.html
    env = root / "envs" / (family + "-" + uuid.uuid4().hex)
    env.parent.mkdir(parents=True, exist_ok=True)
    with FileLock(str(env.parent / (family + ".lock")), timeout=0):
        active = environment_path(root, family)  # Reject unsafe existing selectors before changing anything.
        source = None
        if family in source_updates.PACKAGES:
            source = None if update_source else source_updates.installed_source(active)
            source = source or source_updates.release(family)
            expected_repo = "https://github.com/" + source_updates.PACKAGES[family][1] + ".git"
            if source.get("repository") != expected_repo or not re.fullmatch(r"[0-9a-f]{40}", source.get("commit", "")):
                raise ValueError("Invalid recorded source revision")
        try:
            if family == "indextts":
                sync_env = os.environ.copy()
                sync_env["UV_PROJECT_ENVIRONMENT"] = str(env)
                subprocess.run([uv, "sync", "--project", str(root / "sources/index-tts"), "--extra", "webui", "--no-editable"], check=True, env=sync_env)
            else:
                subprocess.run([uv, "venv", "--python", "3.11", str(env)], check=True)
                python = str(env / "bin/python")
                args = [uv, "pip", "install", "--python", python]
                if repair: args.append("--reinstall")
                if family == "ace":
                    args += [str(root / "sources/ace-step"), "torch==2.10.0", "torchaudio==2.10.0", "torchvision==0.25.0"]
                elif family == "seed":
                    requirements = (root / "sources/seed-vc/requirements-mac.txt").read_text(encoding="utf-8").splitlines()
                    # The upstream Mac file still includes CUDA indexes, comments, flags and nightly torch.
                    cleaned = [line.split("#", 1)[0].strip() for line in requirements]
                    args += [r for r in cleaned if r and not r.startswith(("-", "torch", "resemblyzer"))]
                    args += ["torch==2.5.1", "torchaudio==2.5.1", "torchvision==0.20.1", "setuptools<81", "gradio_client"]
                else:
                    dependencies = list(PACKAGES[family])
                    if source:
                        dependencies[0] = source_updates.PACKAGES[family][0] + " @ git+" + source["repository"] + "@" + source["commit"]
                    args += dependencies
                _run_pip_install(args)
            python = str(env / "bin/python")
            subprocess.run([uv, "pip", "check", "--python", python], check=True)
            probe_expr = (
                f"import sys, torch, gradio; sys.path.insert(0, {str(root / 'sources/index-tts')!r}); from indextts.infer_v2_5 import IndexTTS2"
                if family == "indextts"
                else "import " + IMPORTS[family]
            )
            subprocess.run([python, "-c", probe_expr], check=True, timeout=180)
            frozen = subprocess.check_output([uv, "pip", "freeze", "--python", python], text=True)
            (env / "aurora-packages.txt").write_text(frozen)
            (env / "aurora-runtime.json").write_text(json.dumps(dict(family=family, at=time.time(), python=python, source=source)))
            pointer = env.parent / (family + ".active")
            pending = env.parent / (family + ".active-" + uuid.uuid4().hex)
            pending.write_text(env.name, encoding="utf-8")
            pending.replace(pointer)
        except BaseException:
            if env.exists():
                shutil.rmtree(env, ignore_errors=True)
            raise
        # Retain the immediately previous environment for rollback safety, and prune older stale copies.
        _prune_old_environments(env.parent, family, {env.name, active.name})

if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--root", type=Path, required=True)
    p.add_argument("--family", choices=[*PACKAGES, "ace", "seed", "indextts"], required=True)
    a = p.parse_args()
    install(a.root, a.family)
