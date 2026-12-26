import argparse
from datetime import datetime
import os
from pathlib import Path
import sys
import tempfile

import gradio as gr
import soundfile as sf
import torch
from diffusers import ComponentsManager, ModularPipeline
from diffusers.hooks import apply_group_offloading


def parse_args():
    parser = argparse.ArgumentParser()
    parser.add_argument("--model", required=True)
    parser.add_argument("--output", required=True)
    parser.add_argument("--port", type=int, default=7860)
    parser.add_argument("--language", default="zh-CN")
    return parser.parse_args()


args = parse_args()
output_root = Path(args.output)
output_root.mkdir(parents=True, exist_ok=True)
lang = str(args.language).lower()
if lang.startswith("en"):
    locale = "en"
elif lang.startswith("ja"):
    locale = "ja"
elif lang.startswith("zh-tw") or lang.startswith("zh-hant"):
    locale = "zh-tw"
else:
    locale = "zh-cn"

TEXTS = {
    "zh-cn": {
        "intro": "# MiniMax-Music3\n由 Aurora 在本机运行；生成过程不会上传你的歌词或成品。",
        "prompt": "音乐描述",
        "prompt_ph": "曲风、情绪、速度、调性、演唱与编曲……",
        "lyrics": "歌词 / 段落标签",
        "lyrics_ph": "[Verse]\n……\n[Chorus]\n……；纯音乐可填 [Instrumental]",
        "duration": "时长（秒）",
        "seed": "随机种子",
        "generate": "生成音乐",
        "result": "生成结果",
        "empty_prompt": "请填写音乐描述。",
        "no_cuda": "MiniMax-Music3 当前仅支持 NVIDIA CUDA 显卡，本机未检测到可用 CUDA 设备。",
        "footer": "模型：MiniMax-Music3 · 许可：MiniMax-Music3 Community License · 仅支持 CUDA，当前为非流式生成。",
    },
    "zh-tw": {
        "intro": "# MiniMax-Music3\n由 Aurora 在本機執行；生成過程不會上傳你的歌詞或成品。",
        "prompt": "音樂描述",
        "prompt_ph": "曲風、情緒、速度、調性、演唱與編曲……",
        "lyrics": "歌詞 / 段落標籤",
        "lyrics_ph": "[Verse]\n……\n[Chorus]\n……；純音樂可填 [Instrumental]",
        "duration": "時長（秒）",
        "seed": "隨機種子",
        "generate": "生成音樂",
        "result": "生成結果",
        "empty_prompt": "請填寫音樂描述。",
        "no_cuda": "MiniMax-Music3 目前僅支援 NVIDIA CUDA 顯示卡，本機未偵測到可用 CUDA 裝置。",
        "footer": "模型：MiniMax-Music3 · 授權：MiniMax-Music3 Community License · 僅支援 CUDA，目前為非串流生成。",
    },
    "en": {
        "intro": "# MiniMax-Music3\nRunning locally in Aurora; your lyrics and outputs never leave this device.",
        "prompt": "Music description",
        "prompt_ph": "Genre, mood, tempo, key, vocals and arrangement...",
        "lyrics": "Lyrics / section tags",
        "lyrics_ph": "[Verse]\n...\n[Chorus]\n...; use [Instrumental] for instrumental tracks",
        "duration": "Duration (seconds)",
        "seed": "Random seed",
        "generate": "Generate music",
        "result": "Generated audio",
        "empty_prompt": "Please enter a music description.",
        "no_cuda": "MiniMax-Music3 currently requires an NVIDIA CUDA GPU, which is unavailable on this device.",
        "footer": "Model: MiniMax-Music3 · License: MiniMax-Music3 Community License · CUDA only, non-streaming generation.",
    },
    "ja": {
        "intro": "# MiniMax-Music3\nAurora のローカル環境で動作します。歌詞や生成結果が外部に送信されることはありません。",
        "prompt": "楽曲の説明",
        "prompt_ph": "ジャンル、雰囲気、テンポ、キー、ボーカル、編曲など……",
        "lyrics": "歌詞 / セクションタグ",
        "lyrics_ph": "[Verse]\n……\n[Chorus]\n……；インストゥルメンタルは [Instrumental]",
        "duration": "長さ（秒）",
        "seed": "シード値",
        "generate": "音楽を生成",
        "result": "生成音声",
        "empty_prompt": "楽曲の説明を入力してください。",
        "no_cuda": "MiniMax-Music3 は現在 NVIDIA CUDA GPU が必要ですが、利用可能な CUDA デバイスが検出されませんでした。",
        "footer": "モデル：MiniMax-Music3 · ライセンス：MiniMax-Music3 Community License · CUDA 専用・非ストリーミング生成。",
    },
}
LABELS = TEXTS[locale]

if not torch.cuda.is_available():
    print(LABELS["no_cuda"], file=sys.stderr, flush=True)
    sys.exit(2)

manager = ComponentsManager()
manager.enable_auto_cpu_offload(device="cuda")
pipe = ModularPipeline.from_pretrained(args.model, components_manager=manager)
pipe.load_components(dtype=torch.bfloat16)
apply_group_offloading(
    pipe.language_model,
    onload_device=torch.device("cuda"),
    offload_type="leaf_level",
    use_stream=True,
)

staging_dir = Path(os.environ.get("GRADIO_TEMP_DIR") or tempfile.gettempdir()) / ".aurora-minimax-staging"
staging_dir.mkdir(parents=True, exist_ok=True)


def generate(prompt, lyrics, duration, seed):
    if not prompt.strip():
        raise gr.Error(LABELS["empty_prompt"])
    if not lyrics.strip():
        lyrics = "[Instrumental]"
    audio = pipe(
        prompt=prompt.strip(),
        lyrics=lyrics.strip(),
        audio_duration=float(duration),
        generator=torch.Generator("cuda").manual_seed(int(seed)),
        output="audios",
    )[0]
    # Keep at most 2 recent staging WAVs so temporary copies never accumulate unboundedly.
    try:
        stale = sorted(staging_dir.glob("MiniMax-Music3-*.wav"), key=lambda p: p.stat().st_mtime, reverse=True)
        for old in stale[1:]:
            old.unlink(missing_ok=True)
    except OSError:
        pass
    destination = staging_dir / f"MiniMax-Music3-{datetime.now():%Y%m%d-%H%M%S}.wav"
    sf.write(destination, audio.T.float().cpu().numpy(), pipe.sampling_rate)
    return str(destination)


with gr.Blocks(title="MiniMax-Music3 · Aurora Audio Studio") as demo:
    gr.Markdown(LABELS["intro"])
    prompt = gr.Textbox(label=LABELS["prompt"], lines=5, placeholder=LABELS["prompt_ph"])
    lyrics = gr.Textbox(label=LABELS["lyrics"], lines=12, placeholder=LABELS["lyrics_ph"])
    with gr.Row():
        duration = gr.Slider(10, 300, value=60, step=1, label=LABELS["duration"])
        seed = gr.Number(value=7, precision=0, label=LABELS["seed"])
    button = gr.Button(LABELS["generate"], variant="primary")
    audio = gr.Audio(label=LABELS["result"], type="filepath")
    button.click(generate, [prompt, lyrics, duration, seed], audio)
    gr.Markdown(LABELS["footer"])

demo.queue(default_concurrency_limit=1).launch(server_name="127.0.0.1", server_port=args.port, share=False)
