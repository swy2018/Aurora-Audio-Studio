from contextlib import nullcontext
import importlib.util
import json
import math
from pathlib import Path
import shutil
import sys
import tempfile
import types
import unittest
from unittest.mock import patch

RUNNER_PATH = Path(__file__).resolve().parents[2] / "AuroraAudioStudio" / "Tools" / "qwen3_asr_runner.py"
_SPEC = importlib.util.spec_from_file_location("qwen3_asr_runner", RUNNER_PATH)
assert _SPEC and _SPEC.loader
runner = importlib.util.module_from_spec(_SPEC)
_SPEC.loader.exec_module(runner)


class Qwen3AsrRunnerTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(tempfile.mkdtemp(prefix="aurora-qwen3-asr-test-"))

    def tearDown(self):
        shutil.rmtree(self.root, ignore_errors=True)

    def test_normalize_language(self):
        self.assertIsNone(runner.normalize_language(None))
        self.assertIsNone(runner.normalize_language(""))
        self.assertIsNone(runner.normalize_language("auto"))
        self.assertEqual(runner.normalize_language("zh"), "Chinese")
        self.assertEqual(runner.normalize_language("zh-CN"), "Chinese")
        self.assertEqual(runner.normalize_language("zh-hk"), "Cantonese")
        self.assertEqual(runner.normalize_language("yue"), "Cantonese")
        self.assertEqual(runner.normalize_language("en-US"), "English")
        self.assertEqual(runner.normalize_language("ja"), "Japanese")
        self.assertEqual(runner.normalize_language("swedish"), "Swedish")

    def test_group_aligned_words_splits_on_punctuation_and_pause(self):
        words = [
            {"word": "你好", "start": 0.0, "end": 0.4},
            {"word": "世界", "start": 0.4, "end": 0.9},
            {"word": "今天", "start": 1.8, "end": 2.2},
            {"word": "天气", "start": 2.2, "end": 2.6},
            {"word": "不错", "start": 3.5, "end": 4.0},
        ]
        cues = runner.group_aligned_words(words)
        self.assertEqual(len(cues), 3)
        self.assertEqual(cues[0]["text"], "你好世界")
        self.assertEqual(cues[1]["text"], "今天天气")
        self.assertEqual(cues[2]["text"], "不错")
        self.assertEqual(len(cues[0]["words"]), 2)

    def test_group_aligned_words_latin_spacing_and_duration_cap(self):
        words = [
            {"text": "Hello", "start_time": 0.0, "end_time": 0.5},
            {"text": "world", "start_time": 0.6, "end_time": 1.1},
            {"text": "from", "start_time": 5.2, "end_time": 6.2},
            {"text": "Aurora", "start_time": 6.3, "end_time": 6.9},
        ]
        cues = runner.group_aligned_words(words, max_duration_sec=5.5, pause_gap_sec=10.0)
        self.assertEqual([c["text"] for c in cues], ["Hello world", "from Aurora"])

    def test_korean_spacing_and_alignment_lossless_and_bounds_guard(self):
        ko_words = [
            {"word": "안녕", "start": 0.0, "end": 0.4},
            {"word": "하세요", "start": 0.4, "end": 0.9},
        ]
        cues = runner.group_aligned_words(ko_words)
        self.assertEqual(cues[0]["text"], "안녕 하세요")
        # Lossless mapping preserves exact original punctuation & casing.
        mapped = runner._map_alignment_to_original_text(
            "Do not enter, Aurora!",
            [{"text": "Do not", "start": 0.0, "end": 0.5}, {"text": "enter Aurora", "start": 0.6, "end": 1.2}],
        )
        self.assertIsNotNone(mapped)
        self.assertEqual([c["text"] for c in mapped], ["Do not", "enter, Aurora!"])
        # Even dropping a single negation word in a long sentence MUST reject alignment and preserve original text.
        long_orig = "Please remember that you should do not enter the restricted control room right now"
        long_dropped = [{"text": "Please remember that you should do enter the restricted control room right now", "start": 0.0, "end": 3.0}]
        self.assertIsNone(runner._map_alignment_to_original_text(long_orig, long_dropped))
        # Strict bounds & ordering guards (out-of-bounds, start past chunk end, reversed end < start, backwards order).
        self.assertIsNone(runner._validate_and_shift_timestamps([{"text": "bad", "start_time": 10.0, "end_time": 11.0}], 0.0, 2.0))
        self.assertIsNone(runner._validate_and_shift_timestamps([{"text": "past", "start_time": 2.2, "end_time": 2.3}], 0.0, 2.0))
        self.assertIsNone(runner._validate_and_shift_timestamps([{"text": "rev", "start_time": 1.2, "end_time": 0.8}], 0.0, 2.0))
        self.assertIsNone(runner._validate_and_shift_timestamps([{"text": "missing-ts"}], 0.0, 2.0))
        self.assertIsNone(runner._validate_and_shift_timestamps([
            {"text": "second", "start_time": 1.0, "end_time": 1.4},
            {"text": "first", "start_time": 0.96, "end_time": 1.2},
        ], 0.0, 2.0))
        # Clamped zero-duration token at chunk end never exceeds max_end_sec.
        bounded = runner.group_aligned_words([{"text": "end", "start_time": 2.0, "end_time": 2.0}], max_end_sec=2.0)
        self.assertEqual(len(bounded), 1)
        self.assertLessEqual(bounded[0]["end"], 2.0)
        self.assertLess(bounded[0]["start"], bounded[0]["end"])

    def test_save_subtitles_empty_silence_and_monotonic_order(self):
        source = self.root / "配音测试.wav"
        srt, js = runner.save_subtitles(self.root, source, "auto", [], device="cpu", aligned=False)
        self.assertEqual(srt.read_text(encoding="utf-8"), "")
        data = json.loads(js.read_text(encoding="utf-8"))
        self.assertEqual(data["segments"], [])
        self.assertEqual(data["device"], "cpu")
        self.assertFalse(data["aligned"])

        rows = [
            {"start": 2.0, "end": 3.0, "text": "second"},
            {"start": 0.5, "end": 1.5, "text": "first"},
            {"start": 1.0, "end": 1.0, "text": "zero-length ignored"},
        ]
        srt2, js2 = runner.save_subtitles(self.root, source, "English", rows, device="cuda", aligned=True)
        content = srt2.read_text(encoding="utf-8")
        self.assertIn("1\n00:00:00,500 --> 00:00:01,500\nfirst", content)
        self.assertIn("2\n00:00:02,000 --> 00:00:03,000\nsecond", content)
        parsed = json.loads(js2.read_text(encoding="utf-8"))
        self.assertEqual([s["text"] for s in parsed["segments"]], ["first", "second"])
        self.assertTrue(parsed["aligned"])

    def test_segment_audio_handles_silence_multi_island_and_long_split(self):
        try:
            import numpy as np
        except ImportError:
            self.skipTest("numpy not installed in host Python")

        sr = 16000
        silence = np.zeros(sr * 2, dtype=np.float32)
        self.assertEqual(runner.segment_audio(silence, sr), [])

        t = np.arange(sr, dtype=np.float32) / sr
        tone = (0.2 * np.sin(2.0 * math.pi * 440.0 * t)).astype(np.float32)
        gap = np.zeros(int(sr * 1.5), dtype=np.float32)
        two_islands = np.concatenate([tone, gap, tone])
        chunks = runner.segment_audio(two_islands, sr, max_chunk_sec=28.0)
        self.assertEqual(len(chunks), 2)
        self.assertLess(chunks[0][1], chunks[1][0])

        long_speech = np.tile(tone, 35)  # 35 seconds continuous speech
        long_chunks = runner.segment_audio(long_speech, sr, max_chunk_sec=10.0, min_chunk_sec=4.0)
        self.assertGreaterEqual(len(long_chunks), 4)
        for start, end in long_chunks:
            self.assertLessEqual((end - start) / sr, 10.05)

    def test_run_qwen3_asr_passes_ndarray_respects_cpu_policy_and_offsets_alignment(self):
        try:
            import numpy as np
        except ImportError:
            self.skipTest("numpy not installed in host Python")

        model_dir = self.root / "asr-model"
        aligner_dir = self.root / "aligner-model"
        out_dir = self.root / "out"
        model_dir.mkdir()
        aligner_dir.mkdir()
        (model_dir / "model.safetensors").write_bytes(b"w")
        (aligner_dir / "model.safetensors").write_bytes(b"w")
        source = self.root / "clip.wav"
        source.write_bytes(b"wav")

        sr = 16000
        lead_silence = np.zeros(sr * 2, dtype=np.float32)
        t = np.arange(sr, dtype=np.float32) / sr
        tone = (0.2 * np.sin(2.0 * math.pi * 440.0 * t)).astype(np.float32)
        audio_arr = np.concatenate([lead_silence, tone])

        seen_asr_audio_types = []
        seen_aligner_audio_types = []

        class FakeBatch(dict):
            def to(self, *args, **kwargs):
                return self

        class FakeAsrProcessor:
            def apply_transcription_request(self, audio, language=None):
                seen_asr_audio_types.append((type(audio), getattr(audio, "dtype", None)))
                return FakeBatch({"input_ids": np.zeros((1, 2), dtype=np.int64)})

            def decode(self, ids, return_format="parsed"):
                return [{"transcription": "Hello Aurora", "language": "English"}]

        class FakeAlignerProcessor:
            def prepare_forced_aligner_inputs(self, audio, transcript, language):
                seen_aligner_audio_types.append((type(audio), getattr(audio, "dtype", None)))
                return FakeBatch({"input_ids": np.zeros((1, 2), dtype=np.int64)}), [["Hello", "Aurora"]]

            def decode_forced_alignment(self, logits, input_ids, word_lists, timestamp_token_id):
                return [[
                    {"text": "Hello", "start_time": 0.1, "end_time": 0.4},
                    {"text": "Aurora", "start_time": 0.45, "end_time": 0.9},
                ]]

        class FakeModel:
            def __init__(self):
                self.device = "cpu"
                self.dtype = "float32"
                self.config = types.SimpleNamespace(timestamp_token_id=99)

            def to(self, dev):
                self.device = dev
                return self

            def eval(self):
                return self

            def generate(self, **kwargs):
                return np.zeros((1, 4), dtype=np.int64)

            def __call__(self, **kwargs):
                return types.SimpleNamespace(logits=np.zeros((1, 2, 10), dtype=np.float32))

        fake_torch = types.ModuleType("torch")
        fake_torch.float32 = "float32"
        fake_torch.float16 = "float16"
        fake_torch.bfloat16 = "bfloat16"
        fake_torch.cuda = types.SimpleNamespace(is_available=lambda: False, is_bf16_supported=lambda: False, empty_cache=lambda: None)
        fake_torch.backends = types.SimpleNamespace(mps=types.SimpleNamespace(is_available=lambda: True))
        fake_torch.inference_mode = lambda: nullcontext()

        fake_sf = types.ModuleType("soundfile")
        fake_sf.read = lambda path, dtype="float32": (audio_arr, sr)

        fake_tf = types.ModuleType("transformers")
        fake_tf.AutoProcessor = types.SimpleNamespace(
            from_pretrained=lambda p, local_files_only=True: FakeAlignerProcessor() if Path(p) == aligner_dir else FakeAsrProcessor()
        )
        fake_tf.AutoModelForMultimodalLM = types.SimpleNamespace(from_pretrained=lambda *a, **k: FakeModel())
        fake_tf.AutoModelForTokenClassification = types.SimpleNamespace(from_pretrained=lambda *a, **k: FakeModel())

        import io
        stdout_buf = io.StringIO()
        with patch.dict(sys.modules, {"torch": fake_torch, "soundfile": fake_sf, "transformers": fake_tf}), \
             patch.object(runner, "_decode_to_mono16k", side_effect=lambda src, dst: dst.write_bytes(b"RIFF")), \
             patch.object(sys, "stdout", stdout_buf):
            summary = runner.run_qwen3_asr(model_dir, source, out_dir, language="auto", aligner_dir=aligner_dir, events_mode="json", device_policy="cpu")

        self.assertEqual(summary["device"], "cpu")
        self.assertTrue(summary["aligned"])
        self.assertEqual(summary["alignment_mode"], "full")
        # Every stdout line in events_mode="json" must be valid JSON (no raw text leaks).
        stdout_lines = [line for line in stdout_buf.getvalue().splitlines() if line.strip()]
        self.assertTrue(len(stdout_lines) >= 3)
        for line in stdout_lines:
            parsed_event = json.loads(line)
            self.assertIn("aurora", parsed_event)
        self.assertEqual(seen_asr_audio_types, [(np.ndarray, np.float32)])
        self.assertEqual(seen_aligner_audio_types, [(np.ndarray, np.float32)])
        data = json.loads((out_dir / "clip.json").read_text(encoding="utf-8"))
        self.assertEqual(len(data["segments"]), 1)
        self.assertEqual(data["segments"][0]["text"], "Hello Aurora")
        self.assertTrue(data["segments"][0]["aligned"])
        self.assertEqual(data["alignment_mode"], "full")
        # Lead silence is ~2.0s (minus 1-frame 50ms pad = 1.95s) + word start 0.1s -> > 2.0s.
        self.assertGreaterEqual(data["segments"][0]["start"], 2.0)


if __name__ == "__main__":
    unittest.main()
