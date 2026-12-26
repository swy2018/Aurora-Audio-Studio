"""Offline Qwen3-ASR (+ optional Qwen3-ForcedAligner) subtitle runner shared by Windows and macOS."""
from __future__ import annotations

import argparse
import importlib.util
import json
import math
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import wave

os.environ["HF_HUB_OFFLINE"] = "1"
os.environ["TRANSFORMERS_OFFLINE"] = "1"
os.environ["HF_HUB_DISABLE_TELEMETRY"] = "1"
os.environ["TOKENIZERS_PARALLELISM"] = "false"

LANGUAGE_MAP = {
    "zh": "Chinese",
    "zh-cn": "Chinese",
    "zh-tw": "Chinese",
    "zh-hk": "Cantonese",
    "yue": "Cantonese",
    "en": "English",
    "ja": "Japanese",
    "ko": "Korean",
    "fr": "French",
    "de": "German",
    "es": "Spanish",
    "it": "Italian",
    "pt": "Portuguese",
    "ru": "Russian",
    "ar": "Arabic",
    "th": "Thai",
    "vi": "Vietnamese",
    "id": "Indonesian",
    "tr": "Turkish",
    "hi": "Hindi",
    "nl": "Dutch",
    "pl": "Polish",
}

ALIGNER_SUPPORTED_LANGUAGES = frozenset({
    "Chinese",
    "English",
    "Cantonese",
    "French",
    "German",
    "Italian",
    "Japanese",
    "Korean",
    "Portuguese",
    "Russian",
    "Spanish",
})

HARD_BREAK_PUNCTUATION = frozenset("。！？!?.…")
SOFT_BREAK_PUNCTUATION = frozenset("，,；;：:、")


def normalize_language(raw: str | None) -> str | None:
    if not raw:
        return None
    cleaned = raw.strip()
    if not cleaned or cleaned.lower() == "auto":
        return None
    lower = cleaned.lower()
    if lower in LANGUAGE_MAP:
        return LANGUAGE_MAP[lower]
    prefix = lower.split("-", 1)[0]
    if prefix in LANGUAGE_MAP:
        return LANGUAGE_MAP[prefix]
    return cleaned[0].upper() + cleaned[1:]


def format_srt_timestamp(seconds: float) -> str:
    ms = round(max(0.0, seconds) * 1000)
    h, ms = divmod(ms, 3_600_000)
    m, ms = divmod(ms, 60_000)
    s, ms = divmod(ms, 1000)
    return f"{h:02}:{m:02}:{s:02},{ms:03}"


def normalized_segment(start: float, end: float, text: str, words: list[dict] | None = None) -> dict | None:
    cleaned = " ".join((text or "").split())
    if not cleaned or not math.isfinite(start) or not math.isfinite(end) or end <= start or end <= 0:
        return None
    begin_ms = max(0, round(start * 1000))
    finish_ms = max(begin_ms + 1, round(end * 1000))
    row: dict = {"start": begin_ms / 1000.0, "end": finish_ms / 1000.0, "text": cleaned}
    if words:
        row["words"] = words
    return row


def save_subtitles(
    output_dir: Path,
    source: Path,
    language: str,
    rows: list[dict],
    *,
    device: str = "",
    aligned: bool = False,
    alignment_mode: str | None = None,
) -> tuple[Path, Path]:
    previous_ms = 0
    sanitized: list[dict] = []
    for row in rows:
        item = normalized_segment(row["start"], row["end"], row["text"], row.get("words"))
        if not item:
            continue
        if "aligned" in row:
            item["aligned"] = bool(row["aligned"])
        start_ms = round(item["start"] * 1000)
        if start_ms == previous_ms - 1:
            start_ms = previous_ms
            item["start"] = start_ms / 1000.0
            item["end"] = max(round(item["end"] * 1000), start_ms + 1) / 1000.0
        previous_ms = start_ms
        sanitized.append(item)
    sanitized.sort(key=lambda r: r["start"])
    srt_path = output_dir / (source.stem + ".srt")
    srt_text = "\n\n".join(
        f"{i}\n{format_srt_timestamp(s['start'])} --> {format_srt_timestamp(s['end'])}\n{s['text']}"
        for i, s in enumerate(sanitized, 1)
    )
    srt_path.write_text(srt_text + ("\n" if sanitized else ""), encoding="utf-8")
    json_path = srt_path.with_suffix(".json")
    mode = alignment_mode or ("full" if aligned and sanitized else "none")
    payload = {
        "language": language,
        "device": device,
        "aligned": aligned,
        "alignment_mode": mode,
        "segments": sanitized,
    }
    json_path.write_text(json.dumps(payload, ensure_ascii=False, indent=2), encoding="utf-8")
    return srt_path, json_path


def _is_no_space_cjk_char(ch: str) -> bool:
    """Chinese and Japanese scripts do not delimit words with spaces; Korean (Hangul) does."""
    code = ord(ch)
    return (
        0x3040 <= code <= 0x30FF
        or 0x3400 <= code <= 0x4DBF
        or 0x4E00 <= code <= 0x9FFF
        or 0xF900 <= code <= 0xFAFF
    )


def _join_tokens(tokens: list[str]) -> str:
    parts: list[str] = []
    for token in tokens:
        t = token.strip()
        if not t:
            continue
        if not parts:
            parts.append(t)
            continue
        prev = parts[-1]
        if _is_no_space_cjk_char(prev[-1]) or _is_no_space_cjk_char(t[0]) or t[0] in HARD_BREAK_PUNCTUATION or t[0] in SOFT_BREAK_PUNCTUATION:
            parts.append(t)
        else:
            parts.append(" " + t)
    return "".join(parts).strip()


def _map_alignment_to_original_text(original_text: str, aligned_cues: list[dict]) -> list[dict] | None:
    """Verify aligned words losslessly match every alphanumeric/CJK char of original_text in order,
    then slice original_text back onto each cue so punctuation, casing, and negations are never dropped."""
    def norm_chars(s: str) -> str:
        return "".join(ch.lower() for ch in s if ch.isalnum())

    orig_norm = norm_chars(original_text)
    if not orig_norm:
        return None
    aligned_norm = norm_chars("".join(c.get("text", "") for c in aligned_cues))
    if orig_norm != aligned_norm:
        return None

    # Walk original_text character-by-character so each cue preserves original text & punctuation losslessly.
    mapped: list[dict] = []
    cursor = 0
    n = len(original_text)
    trailing_punct = set(".,!?;:。，！？；：、…\"'”’）)]】》」』")
    for idx, cue in enumerate(aligned_cues):
        cue_norm = norm_chars(cue.get("text", ""))
        if not cue_norm:
            continue
        while cursor < n and original_text[cursor].isspace():
            cursor += 1
        start_pos = cursor
        matched = 0
        while cursor < n and matched < len(cue_norm):
            ch = original_text[cursor]
            if ch.isalnum():
                if ch.lower() != cue_norm[matched]:
                    return None
                matched += 1
            cursor += 1
        if matched != len(cue_norm):
            return None
        if idx == len(aligned_cues) - 1:
            cursor = n
        else:
            while cursor < n and original_text[cursor] in trailing_punct:
                cursor += 1
        sliced = original_text[start_pos:cursor].strip()
        if not sliced:
            return None
        mapped_cue = dict(cue)
        mapped_cue["text"] = sliced
        mapped.append(mapped_cue)
    if norm_chars("".join(c["text"] for c in mapped)) != orig_norm:
        return None
    for idx in range(1, len(mapped)):
        if float(mapped[idx]["start"]) < float(mapped[idx - 1]["start"]):
            return None
    return mapped if mapped else None


def _validate_and_shift_timestamps(timestamps: list[dict], chunk_start: float, chunk_end: float) -> list[dict] | None:
    """Strictly validate ForcedAligner word timestamps lie within the chunk span and stay monotonic."""
    chunk_dur = max(0.05, chunk_end - chunk_start)
    shifted: list[dict] = []
    prev_start = 0.0
    has_prev = False
    for w in timestamps:
        text = str(w.get("text") or w.get("word") or "").strip()
        if not text:
            continue
        raw_s_val = w.get("start_time") if "start_time" in w else w.get("start")
        raw_e_val = w.get("end_time") if "end_time" in w else w.get("end")
        if raw_s_val is None or raw_e_val is None:
            return None
        try:
            raw_s = float(raw_s_val)
            raw_e = float(raw_e_val)
        except (TypeError, ValueError):
            return None
        if not math.isfinite(raw_s) or not math.isfinite(raw_e):
            return None
        # Strictly reject reversed timestamps (end < start), out-of-range starts/ends, or backwards word order.
        if raw_e < raw_s - 1e-6:
            return None
        if raw_s < -0.2 or raw_s > chunk_dur + 0.05 or raw_e > chunk_dur + 0.5:
            return None
        if has_prev and raw_s < prev_start - 1e-6:
            return None
        clamped_s = max(0.0, min(chunk_dur, raw_s))
        if has_prev and clamped_s < prev_start:
            clamped_s = prev_start
        clamped_e = max(clamped_s, min(chunk_dur, raw_e))
        prev_start = clamped_s
        has_prev = True
        shifted.append({
            "text": text,
            "start_time": chunk_start + clamped_s,
            "end_time": chunk_start + clamped_e,
        })
    return shifted if shifted else None


def group_aligned_words(
    words: list[dict],
    *,
    max_duration_sec: float = 5.5,
    pause_gap_sec: float = 0.7,
    max_chars_cjk: int = 24,
    max_chars_latin: int = 46,
    max_end_sec: float | None = None,
) -> list[dict]:
    """Group word-level ForcedAligner timestamps into readable subtitle cues."""
    valid = []
    for item in words:
        text = str(item.get("text") or item.get("word") or "").strip()
        start = float(item.get("start_time", item.get("start", 0.0)))
        end = float(item.get("end_time", item.get("end", start)))
        if not text or not math.isfinite(start) or not math.isfinite(end) or end < start:
            continue
        start = max(0.0, start)
        end = max(start, end)
        if max_end_sec is not None:
            start = min(start, max_end_sec)
            end = min(end, max_end_sec)
        if end <= start:
            if max_end_sec is not None:
                end = min(max_end_sec, start + 0.04)
                if end <= start:
                    start = max(0.0, end - 0.04)
            else:
                end = start + 0.04
        if end <= start:
            continue
        valid.append({"word": text, "start": start, "end": end})
    if not valid:
        return []

    cues: list[dict] = []
    bucket: list[dict] = []

    def flush() -> None:
        if not bucket:
            return
        cue_text = _join_tokens([w["word"] for w in bucket])
        seg = normalized_segment(bucket[0]["start"], bucket[-1]["end"], cue_text, list(bucket))
        if seg:
            cues.append(seg)
        bucket.clear()

    for w in valid:
        if bucket:
            gap = w["start"] - bucket[-1]["end"]
            projected_dur = w["end"] - bucket[0]["start"]
            projected_text = _join_tokens([x["word"] for x in bucket] + [w["word"]])
            cjk_count = sum(1 for ch in projected_text if _is_no_space_cjk_char(ch))
            char_limit = max_chars_cjk if cjk_count * 2 >= len(projected_text) else max_chars_latin
            prev_word = bucket[-1]["word"]
            should_break = (
                gap >= pause_gap_sec
                or projected_dur > max_duration_sec
                or len(projected_text) > char_limit
                or (prev_word and prev_word[-1] in HARD_BREAK_PUNCTUATION)
                or (prev_word and prev_word[-1] in SOFT_BREAK_PUNCTUATION and len(projected_text) > char_limit * 0.65)
            )
            if should_break:
                flush()
        bucket.append(w)
    flush()
    return cues


def _segment_from_rms(
    rms,
    total: int,
    sample_rate: int,
    frame_len: int,
    *,
    max_chunk_sec: float = 28.0,
    min_chunk_sec: float = 4.0,
    silence_rms: float = 0.004,
    min_silence_sec: float = 0.35,
) -> list[tuple[int, int]]:
    import numpy as np

    n_frames = len(rms)
    if total == 0 or n_frames == 0 or sample_rate <= 0:
        return []
    if float(np.max(rms)) < silence_rms:
        return []

    active = rms >= silence_rms
    min_silence_frames = max(1, int(round(min_silence_sec / 0.05)))
    max_frames = max(2, int(round(max_chunk_sec / 0.05)))
    min_frames = max(1, int(round(min_chunk_sec / 0.05)))

    # First collect contiguous non-silent islands separated by >= min_silence_frames.
    islands: list[tuple[int, int]] = []
    idx = 0
    while idx < n_frames:
        while idx < n_frames and not active[idx]:
            idx += 1
        if idx >= n_frames:
            break
        start_f = idx
        last_active = idx
        silent_run = 0
        idx += 1
        while idx < n_frames:
            if active[idx]:
                last_active = idx
                silent_run = 0
            else:
                silent_run += 1
                if silent_run >= min_silence_frames:
                    break
            idx += 1
        # Keep small 1-frame pad around edges for clean word onset/offset.
        islands.append((max(0, start_f - 1), min(n_frames, last_active + 2)))

    # Merge tiny adjacent islands up to max_frames and split oversized islands at lowest-energy frame.
    merged: list[tuple[int, int]] = []
    for s_f, e_f in islands:
        if merged and (e_f - merged[-1][0]) <= max_frames and (s_f - merged[-1][1]) <= int(1.0 / 0.05):
            merged[-1] = (merged[-1][0], e_f)
        else:
            merged.append((s_f, e_f))

    chunks: list[tuple[int, int]] = []
    for s_f, e_f in merged:
        cur = s_f
        while cur < e_f:
            if e_f - cur <= max_frames:
                chunks.append((cur * frame_len, min(total, e_f * frame_len)))
                break
            search_lo = cur + min_frames
            search_hi = min(e_f, cur + max_frames)
            if search_hi <= search_lo:
                split_f = min(e_f, cur + max_frames)
            else:
                window = rms[search_lo:search_hi]
                split_f = search_lo + int(np.argmin(window))
            chunks.append((cur * frame_len, min(total, split_f * frame_len)))
            cur = split_f
    return chunks


def segment_audio(
    samples,
    sample_rate: int,
    *,
    max_chunk_sec: float = 28.0,
    min_chunk_sec: float = 4.0,
    silence_rms: float = 0.004,
    min_silence_sec: float = 0.35,
) -> list[tuple[int, int]]:
    """Split 1D float32 audio into speech-bearing (start_sample, end_sample) chunks."""
    import numpy as np

    total = int(len(samples))
    if total == 0 or sample_rate <= 0:
        return []
    frame_len = max(1, int(round(sample_rate * 0.05)))  # 50 ms RMS frames
    n_frames = (total + frame_len - 1) // frame_len
    rms = np.empty(n_frames, dtype=np.float32)
    block_frames = 200  # 10 seconds per block to bound peak memory on long inputs
    for f0 in range(0, n_frames, block_frames):
        f1 = min(n_frames, f0 + block_frames)
        s0 = f0 * frame_len
        s1 = min(total, f1 * frame_len)
        seg = np.asarray(samples[s0:s1], dtype=np.float32)
        need = (f1 - f0) * frame_len
        if len(seg) < need:
            seg = np.pad(seg, (0, need - len(seg)))
        frames = seg.reshape(f1 - f0, frame_len)
        rms[f0:f1] = np.sqrt(np.mean(frames * frames, axis=1, dtype=np.float64)).astype(np.float32)
    return _segment_from_rms(
        rms,
        total,
        sample_rate,
        frame_len,
        max_chunk_sec=max_chunk_sec,
        min_chunk_sec=min_chunk_sec,
        silence_rms=silence_rms,
        min_silence_sec=min_silence_sec,
    )


def segment_audio_file(
    wav_path: Path,
    *,
    max_chunk_sec: float = 28.0,
    min_chunk_sec: float = 4.0,
    silence_rms: float = 0.004,
    min_silence_sec: float = 0.35,
) -> tuple[int, list[tuple[int, int]]]:
    """Stream WAV in 10-second blocks to bound RAM on multi-hour recordings."""
    import numpy as np
    import soundfile as sf

    with sf.SoundFile(str(wav_path), mode="r") as f:
        sr = int(f.samplerate)
        total = int(len(f))
        if total == 0 or sr <= 0:
            return sr, []
        frame_len = max(1, int(round(sr * 0.05)))
        block_samples = frame_len * 200  # 10 seconds
        rms_parts = []
        while True:
            block = f.read(block_samples, dtype="float32", always_2d=False)
            if len(block) == 0:
                break
            if block.ndim > 1:
                block = block.mean(axis=1)
            n_b = (len(block) + frame_len - 1) // frame_len
            need = n_b * frame_len
            if len(block) < need:
                block = np.pad(block, (0, need - len(block)))
            frames = block.reshape(n_b, frame_len)
            rms_parts.append(np.sqrt(np.mean(frames * frames, axis=1, dtype=np.float64)).astype(np.float32))
    if not rms_parts:
        return sr, []
    rms = np.concatenate(rms_parts)
    return sr, _segment_from_rms(
        rms,
        total,
        sr,
        frame_len,
        max_chunk_sec=max_chunk_sec,
        min_chunk_sec=min_chunk_sec,
        silence_rms=silence_rms,
        min_silence_sec=min_silence_sec,
    )


def _decode_to_mono16k(source: Path, destination: Path) -> None:
    ffmpeg = shutil.which("ffmpeg")
    if not ffmpeg:
        raise FileNotFoundError("缺少 FFmpeg 音频组件，无法解码输入文件。")
    subprocess.run(
        [
            ffmpeg,
            "-nostdin",
            "-v",
            "error",
            "-y",
            "-i",
            str(source),
            "-map",
            "0:a:0",
            "-vn",
            "-ar",
            "16000",
            "-ac",
            "1",
            "-c:a",
            "pcm_s16le",
            str(destination),
        ],
        check=True,
    )


def _write_pcm16_wav(path: Path, samples, sample_rate: int) -> None:
    import numpy as np

    clipped = np.clip(samples, -1.0, 1.0)
    pcm = (clipped * 32767.0).astype("<i2")
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(sample_rate)
        wf.writeframes(pcm.tobytes())


def _select_device_and_dtype(torch_mod, device_policy: str = "auto"):
    policy = (device_policy or "auto").strip().lower()
    if policy == "cpu":
        return "cpu", torch_mod.float32
    if policy in ("auto", "cuda") and torch_mod.cuda.is_available():
        dtype = torch_mod.bfloat16 if torch_mod.cuda.is_bf16_supported() else torch_mod.float16
        return "cuda", dtype
    if policy in ("auto", "mps") and hasattr(torch_mod.backends, "mps") and torch_mod.backends.mps.is_available():
        return "mps", torch_mod.float32
    return "cpu", torch_mod.float32


def _emit(mode: str, pct: float, stage: str) -> None:
    clamped = max(0.0, min(1.0, pct))
    if mode == "json":
        print(json.dumps({"aurora": "progress", "stage": stage, "progress": clamped}, ensure_ascii=False), flush=True)
    else:
        print(f"{clamped * 100:.0f}% {stage}", flush=True)


def _read_wav_slice(wav_path: Path, s_idx: int, e_idx: int):
    import numpy as np
    import soundfile as sf

    if hasattr(sf, "SoundFile"):
        with sf.SoundFile(str(wav_path), mode="r") as f:
            f.seek(s_idx)
            chunk = f.read(e_idx - s_idx, dtype="float32", always_2d=False)
    else:
        full, _ = sf.read(str(wav_path), dtype="float32")
        chunk = full[s_idx:e_idx]
    if getattr(chunk, "ndim", 1) > 1:
        chunk = chunk.mean(axis=1)
    return np.ascontiguousarray(chunk, dtype=np.float32)


def run_qwen3_asr(
    model_dir: Path,
    source: Path,
    output_dir: Path,
    language: str = "auto",
    aligner_dir: Path | None = None,
    events_mode: str = "text",
    device_policy: str = "auto",
) -> dict:
    import numpy as np
    import soundfile as sf
    import torch
    from transformers import AutoModelForMultimodalLM, AutoProcessor

    if not model_dir.is_dir() or not (model_dir / "model.safetensors").exists():
        has_index = (model_dir / "model.safetensors.index.json").exists()
        if not has_index:
            raise FileNotFoundError(f"Qwen3-ASR 模型权重不完整：{model_dir}")

    output_dir.mkdir(parents=True, exist_ok=True)
    forced_language = normalize_language(language)
    device, dtype = _select_device_and_dtype(torch, device_policy)
    if events_mode == "json":
        print(json.dumps({"aurora": "device", "device": device}, ensure_ascii=False), flush=True)
    else:
        print(f"AURORA_DEVICE={device}", flush=True)

    _emit(events_mode, 0.05, "正在解码并切分音频")
    with tempfile.TemporaryDirectory(prefix="aurora-qwen3-asr-") as tmp:
        tmp_dir = Path(tmp)
        mono_wav = tmp_dir / "input_16k.wav"
        _decode_to_mono16k(source, mono_wav)
        if hasattr(sf, "SoundFile"):
            sr, chunks = segment_audio_file(mono_wav)
        else:
            samples, sr = sf.read(str(mono_wav), dtype="float32")
            if samples.ndim > 1:
                samples = samples.mean(axis=1)
            chunks = segment_audio(samples, sr)
        if not chunks:
            save_subtitles(output_dir, source, forced_language or "unknown", [], device=device, aligned=False, alignment_mode="none")
            return {"language": forced_language or "unknown", "device": device, "aligned": False, "alignment_mode": "none", "segments": 0}

        _emit(events_mode, 0.12, f"正在加载 Qwen3-ASR ({device.upper()})")
        processor = AutoProcessor.from_pretrained(str(model_dir), local_files_only=True)
        model = AutoModelForMultimodalLM.from_pretrained(
            str(model_dir), dtype=dtype, local_files_only=True
        ).to(device).eval()

        chunk_transcripts: list[tuple[float, float, int, int, str, str]] = []
        detected_language = forced_language or ""
        total_chunks = len(chunks)
        for idx, (s_idx, e_idx) in enumerate(chunks):
            chunk_start = s_idx / sr
            chunk_end = e_idx / sr
            # Read only the current speech slice on demand and pass float32 ndarray directly.
            chunk_audio = _read_wav_slice(mono_wav, s_idx, e_idx)
            req_kwargs: dict = {"audio": chunk_audio}
            if forced_language:
                req_kwargs["language"] = forced_language
            inputs = processor.apply_transcription_request(**req_kwargs).to(model.device, model.dtype)
            with torch.inference_mode():
                output_ids = model.generate(**inputs, max_new_tokens=512, do_sample=False)
            generated_ids = output_ids[:, inputs["input_ids"].shape[1]:]
            parsed = processor.decode(generated_ids, return_format="parsed")[0]
            if isinstance(parsed, dict):
                text = str(parsed.get("transcription") or "").strip()
                lang = str(parsed.get("language") or forced_language or "").strip()
            else:
                text = str(parsed or "").strip()
                lang = forced_language or ""
            if lang and not detected_language:
                detected_language = lang
            if text:
                chunk_transcripts.append((chunk_start, chunk_end, s_idx, e_idx, text, lang or detected_language or "English"))
            _emit(events_mode, 0.15 + 0.55 * (idx + 1) / total_chunks, f"正在识别语音片段 ({idx + 1}/{total_chunks})")

        del model
        if device == "cuda":
            torch.cuda.empty_cache()

        rows: list[dict] = []
        aligned_chunks = 0
        has_aligner = (
            aligner_dir is not None
            and aligner_dir.is_dir()
            and ((aligner_dir / "model.safetensors").exists() or (aligner_dir / "model.safetensors.index.json").exists())
        )
        if has_aligner and chunk_transcripts:
            try:
                from transformers import AutoModelForTokenClassification

                has_nagisa = importlib.util.find_spec("nagisa") is not None
                has_soynlp = importlib.util.find_spec("soynlp") is not None
                _emit(events_mode, 0.74, "正在加载 Qwen3-ForcedAligner 对齐词级时间轴")
                aligner_processor = AutoProcessor.from_pretrained(str(aligner_dir), local_files_only=True)
                aligner_model = AutoModelForTokenClassification.from_pretrained(
                    str(aligner_dir), dtype=dtype, local_files_only=True
                ).to(device).eval()
                for idx, (c_start, c_end, s_idx, e_idx, text, c_lang) in enumerate(chunk_transcripts):
                    align_lang = normalize_language(c_lang) or "English"
                    can_align_lang = align_lang in ALIGNER_SUPPORTED_LANGUAGES
                    if align_lang == "Japanese" and not has_nagisa:
                        can_align_lang = False
                        print("[Aurora] Japanese word alignment requires nagisa; using segment span.", file=sys.stderr, flush=True)
                    elif align_lang == "Korean" and not has_soynlp:
                        can_align_lang = False
                        print("[Aurora] Korean word alignment requires soynlp; using segment span.", file=sys.stderr, flush=True)
                    if can_align_lang:
                        try:
                            chunk_audio = _read_wav_slice(mono_wav, s_idx, e_idx)
                            a_inputs, word_lists = aligner_processor.prepare_forced_aligner_inputs(
                                audio=chunk_audio, transcript=text, language=align_lang
                            )
                            a_inputs = a_inputs.to(aligner_model.device, aligner_model.dtype)
                            with torch.inference_mode():
                                a_outputs = aligner_model(**a_inputs)
                            timestamps = aligner_processor.decode_forced_alignment(
                                logits=a_outputs.logits,
                                input_ids=a_inputs["input_ids"],
                                word_lists=word_lists,
                                timestamp_token_id=aligner_model.config.timestamp_token_id,
                            )[0]
                            shifted = _validate_and_shift_timestamps(timestamps, c_start, c_end)
                            grouped = group_aligned_words(shifted, max_end_sec=c_end) if shifted else []
                            mapped = _map_alignment_to_original_text(text, grouped) if grouped else None
                            if mapped:
                                for g_row in mapped:
                                    g_row["aligned"] = True
                                rows.extend(mapped)
                                aligned_chunks += 1
                                _emit(events_mode, 0.76 + 0.20 * (idx + 1) / len(chunk_transcripts), f"正在对齐时间轴 ({idx + 1}/{len(chunk_transcripts)})")
                                continue
                            if timestamps:
                                print(f"[Aurora] ForcedAligner chunk {idx} failed range/lossless text check; keeping original transcript.", file=sys.stderr, flush=True)
                        except Exception as exc:
                            print(f"[Aurora] ForcedAligner chunk {idx} fallback to segment span: {exc}", file=sys.stderr, flush=True)
                    seg = normalized_segment(c_start, c_end, text)
                    if seg:
                        seg["aligned"] = False
                        rows.append(seg)
                    _emit(events_mode, 0.76 + 0.20 * (idx + 1) / len(chunk_transcripts), f"正在对齐时间轴 ({idx + 1}/{len(chunk_transcripts)})")
            except Exception as exc:
                print(f"[Aurora] ForcedAligner unavailable, falling back to chunk timestamps: {exc}", file=sys.stderr, flush=True)
                rows = []
                aligned_chunks = 0

        if not rows:
            if not has_aligner:
                print("[Aurora] Tip: Install Qwen3 ForcedAligner 0.6B in Model Center for word-level subtitle timestamps.", file=sys.stderr, flush=True)
            for c_start, c_end, _s_idx, _e_idx, text, _c_lang in chunk_transcripts:
                seg = normalized_segment(c_start, c_end, text)
                if seg:
                    seg["aligned"] = False
                    rows.append(seg)

        total_spoken = len(chunk_transcripts)
        alignment_mode = "none" if aligned_chunks == 0 else ("full" if aligned_chunks == total_spoken else "partial")
        fully_aligned = alignment_mode == "full"
        final_lang = detected_language or forced_language or "unknown"
        save_subtitles(output_dir, source, final_lang, rows, device=device, aligned=fully_aligned, alignment_mode=alignment_mode)
        _emit(events_mode, 0.99, "字幕已生成")
        return {
            "language": final_lang,
            "device": device,
            "aligned": fully_aligned,
            "alignment_mode": alignment_mode,
            "segments": len(rows),
        }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Aurora offline Qwen3-ASR subtitle runner")
    parser.add_argument("--model-dir", type=Path, required=True)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--language", default="auto")
    parser.add_argument("--aligner-dir", type=Path, default=None)
    parser.add_argument("--events", choices=("text", "json"), default="text")
    parser.add_argument("--device", choices=("auto", "cuda", "mps", "cpu"), default="auto")
    args = parser.parse_args(argv)
    run_qwen3_asr(
        args.model_dir,
        args.source,
        args.output,
        language=args.language,
        aligner_dir=args.aligner_dir,
        events_mode=args.events,
        device_policy=args.device,
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
