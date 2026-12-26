"""Run an upstream Gradio entry point and persist completed audio with an explicit receipt."""
import argparse
import importlib.metadata
import importlib.util
import json
import os
from pathlib import Path
import runpy
import sys
import time
import uuid


def is_result_audio(label, streaming=False, key=None):
    if streaming:
        return False
    if key == "output_audio":
        return True
    label = (label or "").lower()
    return any(word in label for word in (
        "output audio",
        "generated",
        "synthesized",
        "synthesis result",
        "生成音乐",
        "生成音樂",
        "生成的音乐",
        "生成的音樂",
        "生成音频",
        "生成結果",
        "生成结果",
        "合成结果",
        "完整输出",
        "生成された音楽",
        "生成された音声",
        "生成音声",
        "合成音声",
        "生成オーディオ",
        "出力音声",
    ))


def install_identity_bridge(gr):
    instance = os.environ.get("AURORA_WORKBENCH_INSTANCE")
    if not instance:
        return
    # Gradio 5/6 constructs both /config and window.gradio_config through this method.
    # https://github.com/gradio-app/gradio/blob/gradio%405.49.1/gradio/blocks.py
    original = gr.Blocks.get_config_file

    def config(blocks, *args, **kwargs):
        # Gradio 6 no longer supplies implicit component-N DOM IDs. Use its public
        # elem_id property, preserving IDs explicitly chosen by the upstream app.
        for component in getattr(blocks, "blocks", {}).values():
            if component.get_block_name() in {"button", "audio"} and not component.elem_id:
                component.elem_id = "aurora-component-" + str(component._id)
        value = original(blocks, *args, **kwargs)
        value["aurora_instance"] = instance
        return value

    gr.Blocks.get_config_file = config


def install_bridge():
    import gradio as gr
    install_identity_bridge(gr)
    task_bridge = None
    if os.environ.get("AURORA_TASK_EVENTS"):
        spec = importlib.util.spec_from_file_location("aurora_task_bridge", Path(__file__).with_name("gradio_task_bridge.py"))
        task_bridge = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(task_bridge)
        task_bridge.install(gr)
    import soundfile as sf
    import torch
    original = gr.Audio.postprocess
    seen = {}

    def save_receipt(receipt):
        receipts = Path(os.environ["AURORA_RESULT_RECEIPTS"])
        receipts.mkdir(parents=True, exist_ok=True)
        pending = receipts / (receipt["id"] + ".tmp")
        target = receipts / (receipt["id"] + ".json")
        pending.write_text(json.dumps(receipt, ensure_ascii=False), encoding="utf-8")
        for attempt in range(5):
            try:
                pending.replace(target)
                return
            except PermissionError:
                if attempt == 4:
                    raise
                time.sleep(0.05 * (attempt + 1))

    if os.environ.get("AURORA_MODEL_ID") == "seed-vc":
        original_interface = gr.Interface.__init__

        def singing_interface(component, *args, **kwargs):
            # Replace the duplicated bilingual introduction, retaining both input limits.
            kwargs["description"] = "Reference audio is limited to 25 seconds. When source and reference exceed 30 seconds combined, the source is processed in chunks."
            original_interface(component, *args, **kwargs)

        gr.Interface.__init__ = singing_interface

    if os.environ.get("AURORA_MODEL_ID") == "indextts-2-5" and os.environ.get("HF_HUB_OFFLINE") == "1":
        # Prevent IndexTTS-2.5 webui.py from issuing external HTTP requests for sample audio or proxy probes when offline.
        try:
            import indextts.utils.examples_downloader as _ex_dl
            _ex_dl.ensure_examples_available = lambda *a, **kw: None
        except Exception:
            pass
        try:
            import indextts.utils.network_detection as _net_det
            _net_det.need_proxy = lambda *a, **kw: False
        except Exception:
            pass

    def postprocess(component, value):
        result = original(component, value)
        if result is None or not is_result_audio(component.label, getattr(component, "streaming", False), getattr(component, "key", None)):
            return result
        path = result.get("path") if isinstance(result, dict) else getattr(result, "path", None)
        if not path or not Path(path).is_file():
            return result
        signature = (str(Path(path).resolve()), Path(path).stat().st_mtime_ns)
        if signature in seen and Path(seen[signature]["path"]).is_file():
            task = task_bridge.active_task.get() if task_bridge is not None else None
            previous = seen[signature]
            if task is not None and previous.get("taskId") != task["id"]:
                try:
                    receipt = dict(previous, id=uuid.uuid4().hex, taskId=task["id"])
                    save_receipt(receipt)
                    seen[signature] = receipt
                    task["has_output"] = True
                except Exception as error:
                    print("AURORA_RESULT_ERROR " + str(error), file=sys.stderr, flush=True)
            return result
        try:
            output = Path(os.environ["AURORA_OUTPUT_ROOT"])
            identity = uuid.uuid4().hex
            directory = output / ("generated-" + identity)
            directory.mkdir(parents=True, exist_ok=False)
            audio, rate = sf.read(path, dtype="float32")
            if len(audio) == 0:
                raise ValueError("Generated audio is empty")
            destination = directory / "audio.wav"
            sf.write(destination, audio, rate, subtype="PCM_16")
            receipt = dict(id=identity, feature=os.environ["AURORA_FEATURE"], modelId=os.environ["AURORA_MODEL_ID"], path=str(destination.resolve()),
                           device=os.environ.get("AURORA_DEVICE") or ("cuda" if torch.cuda.is_available() else "cpu"))
            task = None
            if task_bridge is not None:
                task = task_bridge.active_task.get()
                if task is not None:
                    receipt["taskId"] = task["id"]
            if os.environ.get("AURORA_MODEL_VERSION"):
                receipt["modelVersion"] = os.environ["AURORA_MODEL_VERSION"]
            if os.environ.get("AURORA_RUNTIME_SIGNATURE"):
                receipt["runtimeSignature"] = os.environ["AURORA_RUNTIME_SIGNATURE"]
            save_receipt(receipt)
            if task is not None:
                task["has_output"] = True
            seen[signature] = receipt
            print("AURORA_RESULT " + str(destination), flush=True)
        except Exception as error:
            # The upstream result remains downloadable even if Aurora's library is unavailable.
            print("AURORA_RESULT_ERROR " + str(error), file=sys.stderr, flush=True)
        return result

    gr.Audio.postprocess = postprocess


def main():
    parser = argparse.ArgumentParser()
    target = parser.add_mutually_exclusive_group(required=True)
    target.add_argument("--script")
    target.add_argument("--console-script")
    args, remaining = parser.parse_known_args()
    if remaining and remaining[0] == "--":
        remaining.pop(0)
    if args.script:
        script = Path(args.script).resolve()
        sys.path.insert(0, str(script.parent))
        install_bridge()
        sys.argv = [str(script)] + remaining
        runpy.run_path(str(script), run_name="__main__")
    else:
        install_bridge()
        sys.argv = [args.console_script] + remaining
        entries = importlib.metadata.entry_points(group="console_scripts")
        entry = next(item for item in entries if item.name == args.console_script)
        entry.load()()


if __name__ == "__main__":
    main()
