import argparse
from datetime import datetime
from pathlib import Path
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
    parser.add_argument("--language", default="zh")
    return parser.parse_args()


args = parse_args()
output_root = Path(args.output)
output_root.mkdir(parents=True, exist_ok=True)
is_en = str(args.language).lower().startswith("en")

LABELS = {
    "intro": "# MiniMax-Music3\nRunning locally in Aurora; your lyrics and outputs never leave this device." if is_en else "# MiniMax-Music3\n由 Aurora 在本机运行；生成过程不会上传你的歌词或成品。",
    "prompt": "Music description" if is_en else "音乐描述",
    "prompt_ph": "Genre, mood, tempo, key, vocals and arrangement..." if is_en else "曲风、情绪、速度、调性、演唱与编曲……",
    "lyrics": "Lyrics / section tags" if is_en else "歌词 / 段落标签",
    "lyrics_ph": "[Verse]\n...\n[Chorus]\n...; use [Instrumental] for instrumental tracks" if is_en else "[Verse]\n……\n[Chorus]\n……；纯音乐可填 [Instrumental]",
    "duration": "Duration (seconds)" if is_en else "时长（秒）",
    "seed": "Random seed" if is_en else "随机种子",
    "generate": "Generate music" if is_en else "生成音乐",
    "result": "Generated audio" if is_en else "生成结果",
    "empty_prompt": "Please enter a music description." if is_en else "请填写音乐描述。",
    "footer": "Model: MiniMax-Music3 · License: MiniMax-Music3 Community License · CUDA only, non-streaming generation." if is_en else "模型：MiniMax-Music3 · 许可：MiniMax-Music3 Community License · 仅支持 CUDA，当前为非流式生成。",
}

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
    temp_dir = Path(tempfile.gettempdir()) / "aurora-minimax-music3"
    temp_dir.mkdir(parents=True, exist_ok=True)
    destination = temp_dir / f"MiniMax-Music3-{datetime.now():%Y%m%d-%H%M%S}.wav"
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
