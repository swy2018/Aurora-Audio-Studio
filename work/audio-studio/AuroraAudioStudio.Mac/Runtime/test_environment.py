import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch
import install_environment as e


class EnvironmentTests(unittest.TestCase):
    def setUp(self):
        self.source = patch.object(e.source_updates, "release", side_effect=lambda family: dict(repository="https://github.com/" + e.source_updates.PACKAGES[family][1] + ".git", commit="a" * 40, tag="v1.0", date="2026.11.27", version="v1.0"))
        self.source.start()
        self.addCleanup(self.source.stop)
        self.uv = patch.object(e.shutil, "which", return_value="/Aurora.app/Runtime/bin/uv")
        self.uv.start()
        self.addCleanup(self.uv.stop)
        self.root = Path(tempfile.mkdtemp(prefix="aurora-environment-test-"))
        self.old = self.root / "envs/qwen"
        (self.old / "bin").mkdir(parents=True)
        (self.old / "bin/python").write_text("fixture")
        (self.old / "aurora-runtime.json").write_text('{"family":"qwen","at":1}')
        (self.old / "package-state.txt").write_text("working")

    def test_failed_repair_preserves_active_environment(self):
        def run(args, **kwargs):
            if args[1] == "venv":
                target = Path(args[-1]); (target / "bin").mkdir(parents=True)
                (target / "bin/python").write_text("fixture")
            elif "install" in args:
                target = Path(args[args.index("--python") + 1]).parent.parent
                (target / "package-state.txt").write_text("broken")
                raise subprocess.CalledProcessError(1, args)
        with patch.object(e.subprocess, "run", side_effect=run), patch.object(e.time, "sleep"):
            with self.assertRaises(subprocess.CalledProcessError): e.install(self.root, "qwen", repair=True)
        self.assertEqual((self.old / "package-state.txt").read_text(), "working")
        self.assertEqual(json.loads((self.old / "aurora-runtime.json").read_text())["at"], 1)
        self.assertFalse((self.root / "envs/qwen.active").exists())
        # Verify failed candidate venv directory was cleaned up (no leaked qwen-<uuid> dirs).
        leaked = [p for p in (self.root / "envs").iterdir() if p.is_dir() and p.name.startswith("qwen-")]
        self.assertEqual(leaked, [])

    def test_prunes_stale_environments_while_keeping_one_previous(self):
        def run(args, **kwargs):
            if args[1] == "venv":
                target = Path(args[-1]); (target / "bin").mkdir(parents=True)
                (target / "bin/python").write_text("new interpreter")
        with patch.object(e.subprocess, "run", side_effect=run), patch.object(e.subprocess, "check_output", return_value="package==1\n"):
            e.install(self.root, "qwen", repair=True)
            first_active = e.environment_path(self.root, "qwen")
            e.install(self.root, "qwen", repair=True)
            second_active = e.environment_path(self.root, "qwen")
        self.assertTrue(second_active.is_dir())
        self.assertTrue(first_active.is_dir())
        self.assertFalse(self.old.exists())

    def test_successful_repair_activates_checked_candidate_without_moving_old(self):
        def run(args, **kwargs):
            if args[1] == "venv":
                target = Path(args[-1]); (target / "bin").mkdir(parents=True)
                (target / "bin/python").write_text("new interpreter")
        with patch.object(e.subprocess, "run", side_effect=run) as process, patch.object(e.subprocess, "check_output", return_value="package==1\n"):
            e.install(self.root, "qwen", repair=True)
        active = e.environment_path(self.root, "qwen")
        self.assertNotEqual(active, self.old)
        self.assertTrue((active / "aurora-runtime.json").is_file())
        self.assertEqual((self.old / "package-state.txt").read_text(), "working")
        self.assertTrue(any(call.args[0][1:] == ["-c", "import qwen_tts"] for call in process.call_args_list))

    def test_legacy_environment_and_unsafe_selector(self):
        self.assertEqual(e.environment_path(self.root, "qwen"), self.old)
        (self.root / "envs/qwen.active").write_text("../../user-data")
        with self.assertRaises(ValueError): e.environment_path(self.root, "qwen")

    def test_cancel_during_install_keeps_previous_selection(self):
        with patch.object(e.subprocess, "run", side_effect=KeyboardInterrupt):
            with self.assertRaises(KeyboardInterrupt): e.install(self.root, "qwen", repair=True)
        self.assertEqual(e.environment_path(self.root, "qwen"), self.old)
        self.assertEqual((self.old / "package-state.txt").read_text(), "working")

    def test_missing_bundle_never_launches_homebrew_or_system_installer(self):
        with patch.object(e.shutil, "which", return_value=None), patch.object(e.subprocess, "run") as run:
            with self.assertRaisesRegex(RuntimeError, "内置 uv"):
                e.install(self.root, "qwen")
            run.assert_not_called()

    def test_installer_uses_app_provided_uv(self):
        with patch.object(e.subprocess, "run", side_effect=KeyboardInterrupt) as run:
            with self.assertRaises(KeyboardInterrupt): e.install(self.root, "qwen")
        self.assertEqual(run.call_args.args[0][0], "/Aurora.app/Runtime/bin/uv")

    def test_model_native_dependency_constraints(self):
        def create_environment(args, **kwargs):
            if args[1] == "venv":
                target = Path(args[-1]); (target / "bin").mkdir(parents=True)
                (target / "bin/python").write_text("fixture")
        required = {"f5": ["datasets>=3", "torchcodec==0.10.0"],
                    "transkun": ["ncls==0.0.70", "--only-binary=ncls", "numpy<2"],
                    "mt3": ["transformers==4.45.2", "numpy<2", "setuptools<81"],
                    "demucs": ["numpy<2"]}
        for family, constraints in required.items():
            with self.subTest(family=family), patch.object(e.subprocess, "run", side_effect=create_environment) as run, patch.object(e.subprocess, "check_output", return_value="package==1\n"):
                e.install(self.root, family)
            command = next(call.args[0] for call in run.call_args_list if call.args[0][1:3] == ["pip", "install"])
            for constraint in constraints:
                self.assertIn(constraint, command)
            if family == "mt3":
                self.assertTrue(any(call.args[0][1:] == ["-c", "import mt3_infer.models.yourmt3.inference_loader"] for call in run.call_args_list))
            if family == "demucs":
                self.assertTrue(any(call.args[0][1:] == ["-c", "import demucs.api"] for call in run.call_args_list))

    def test_indextts_ref_lookup_fails_closed_and_source_backup_lifecycle(self):
        import urllib.error
        import manage
        url = "https://github.com/index-tts/index-tts.git"
        with patch.object(manage.source_updates, "metadata", side_effect=urllib.error.HTTPError("u", 403, "rate limit", {}, None)):
            with patch.object(manage.subprocess, "check_output", side_effect=OSError("offline")):
                with self.assertRaises(RuntimeError):
                    manage._resolve_indextts_ref(url)
            with patch.object(manage.subprocess, "check_output", return_value="abc\trefs/tags/v2.5.0\n"):
                self.assertEqual(manage._resolve_indextts_ref(url), "v2.5.0")

        src = self.root / "sources" / "index-tts"
        bak = self.root / "sources" / "index-tts.prev-123"
        src.mkdir(parents=True)
        bak.mkdir(parents=True)
        (src / "webui.py").write_text("v2")
        (bak / "webui.py").write_text("v1")
        manage._restore_source_backup((src, bak))
        self.assertEqual((src / "webui.py").read_text(), "v1")
        self.assertFalse(bak.exists())

        bak2 = self.root / "sources" / "index-tts.prev-456"
        bak2.mkdir(parents=True)
        (bak2 / "webui.py").write_text("v1-prev")
        manage._finalize_source_backup((src, bak2), retain_previous=True)
        self.assertEqual((self.root / "sources" / "index-tts.previous" / "webui.py").read_text(), "v1-prev")
        self.assertFalse(bak2.exists())

        bak3 = self.root / "sources" / "index-tts.prev-789"
        bak3.mkdir(parents=True)
        (bak3 / "user_note.txt").write_text("keep-me")
        manage._finalize_source_backup((src, bak3), retain_previous=False)
        archived = list((self.root / "sources").glob("index-tts.backup-*"))
        self.assertEqual(len(archived), 1)
        self.assertEqual((archived[0] / "user_note.txt").read_text(), "keep-me")


if __name__ == "__main__": unittest.main()
