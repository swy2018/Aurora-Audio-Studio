from pathlib import Path
import tempfile
import json
import unittest
from unittest.mock import patch
import urllib.error
import source_updates as source


class SourceUpdateTests(unittest.TestCase):
    def commit(self, letter):
        return dict(sha=letter * 40, commit=dict(committer=dict(date="2026-11-27T00:00:00Z")))

    def test_formal_release_is_selected_instead_of_unreleased_head(self):
        def metadata(url):
            if url.endswith("/releases/latest"):
                return dict(tag_name="v0.1.5", draft=False, prerelease=False)
            if url.endswith("/commits/v0.1.5"):
                return self.commit("a")
            return [self.commit("b")]
        root = Path(tempfile.mkdtemp(prefix="aurora-source-test-"))
        info = root / "lib/python3.11/site-packages/bs_roformer_infer-0.1.5.dist-info"
        info.mkdir(parents=True)
        (info / "METADATA").write_text("Version: 0.1.5\n")
        with patch.object(source, "metadata", side_effect=metadata):
            result = source.check(root, "roformer")
        self.assertFalse(result["available"])
        self.assertEqual(result["unreleased"], "b" * 8)
        self.assertEqual(result["target"]["commit"], "a" * 40)

    def test_no_formal_release_uses_dated_commit(self):
        with patch.object(source, "metadata", side_effect=[urllib.error.HTTPError("url", 404, "not found", {}, None), [self.commit("c")]]):
            result = source.release("mt3")
        self.assertEqual(result["tag"], "")
        self.assertEqual(result["version"], "2026.11.27+cccccccc")

    def test_manual_newer_and_divergent_source_never_downgrade(self):
        root = Path(tempfile.mkdtemp(prefix="aurora-source-test-"))
        info = root / "lib/python3.11/site-packages/bs_roformer_infer-0.1.5.dist-info"
        info.mkdir(parents=True)
        (info / "METADATA").write_text("Version: 0.1.5\n")
        (info / "direct_url.json").write_text(json.dumps(dict(url="https://github.com/openmirlab/bs-roformer-infer.git", vcs_info=dict(vcs="git", commit_id="b"*40))))
        for status in ("behind", "ahead", "diverged"):
            replies = [dict(tag_name="v0.1.5"), self.commit("a"), dict(status=status), [self.commit("b")]]
            with patch.object(source, "metadata", side_effect=replies):
                if status == "diverged":
                    with self.assertRaises(ValueError): source.check(root, "roformer")
                else:
                    result = source.check(root, "roformer")
                    self.assertEqual(result["available"], status == "ahead")
                    self.assertEqual(result["newer_local"], status == "behind")

    def test_metadata_failure_is_never_reported_current(self):
        with patch.object(source, "metadata", side_effect=urllib.error.HTTPError("url", 500, "server error", {}, None)):
            with self.assertRaises(urllib.error.HTTPError): source.release("mt3")

    def test_rate_limit_403_falls_back_to_git_ls_remote(self):
        ls_out = f"{'b'*40}\trefs/tags/v0.2.0\n{'c'*40}\trefs/tags/v0.2.0^{{}}\n"
        with patch.object(source, "metadata", side_effect=urllib.error.HTTPError("url", 403, "rate limit", {}, None)):
            with patch.object(source, "_latest_formal_tag_via_redirect", return_value=("v0.2.0", False)):
                with patch.object(source.subprocess, "check_output", return_value=ls_out):
                    rel = source.release("mt3")
                    self.assertEqual(rel["tag"], "v0.2.0")
                    self.assertEqual(rel["commit"], "c" * 40)

    def test_check_full_403_rate_limit_completes_via_git_ls_remote(self):
        root = Path(tempfile.mkdtemp(prefix="aurora-source-test-"))
        info = root / "lib/python3.11/site-packages/bs_roformer_infer-0.1.5.dist-info"
        info.mkdir(parents=True)
        (info / "METADATA").write_text("Version: 0.1.5\n")
        (info / "direct_url.json").write_text(json.dumps(dict(
            url="https://github.com/openmirlab/bs-roformer-infer.git",
            vcs_info=dict(vcs="git", commit_id="1" * 40)
        )))
        def fake_ls_remote(cmd, **kwargs):
            if "--tags" in cmd:
                return f"{'2'*40}\trefs/tags/v0.3.0\n"
            return f"{'3'*40}\tHEAD\n"
        with patch.object(source, "metadata", side_effect=urllib.error.HTTPError("url", 403, "rate limit", {}, None)):
            with patch.object(source, "_latest_formal_tag_via_redirect", return_value=("v0.3.0", False)):
                with patch.object(source.subprocess, "check_output", side_effect=fake_ls_remote):
                    result = source.check(root, "roformer")
        self.assertTrue(result["available"])
        self.assertFalse(result["newer_local"])
        self.assertEqual(result["target"]["tag"], "v0.3.0")
        self.assertEqual(result["unreleased"], "3" * 8)

    def test_check_403_compare_preserves_newer_local(self):
        root = Path(tempfile.mkdtemp(prefix="aurora-source-test-"))
        info = root / "lib/python3.11/site-packages/bs_roformer_infer-0.4.0.dist-info"
        info.mkdir(parents=True)
        (info / "METADATA").write_text("Version: 0.4.0\n")
        (info / "direct_url.json").write_text(json.dumps(dict(
            url="https://github.com/openmirlab/bs-roformer-infer.git",
            vcs_info=dict(vcs="git", commit_id="9" * 40)
        )))
        def fake_ls_remote(cmd, **kwargs):
            if "--tags" in cmd:
                return f"{'2'*40}\trefs/tags/v0.3.0\n"
            return f"{'2'*40}\tHEAD\n"
        with patch.object(source, "metadata", side_effect=urllib.error.HTTPError("url", 403, "rate limit", {}, None)):
            with patch.object(source, "_latest_formal_tag_via_redirect", return_value=("v0.3.0", False)):
                with patch.object(source.subprocess, "check_output", side_effect=fake_ls_remote):
                    result = source.check(root, "roformer")
        self.assertFalse(result["available"])
        self.assertTrue(result["newer_local"])

    def test_missing_formal_tag_does_not_silently_install_head(self):
        with patch.object(source, "metadata", side_effect=[dict(tag_name="v0.2.0"), urllib.error.HTTPError("url", 404, "missing tag", {}, None)]):
            with self.assertRaises(urllib.error.HTTPError): source.release("mt3")

    def test_prerelease_and_invalid_revision_are_rejected(self):
        with patch.object(source, "metadata", return_value=dict(tag_name="v0.3-beta", prerelease=True)):
            with self.assertRaises(ValueError): source.release("mt3")
        bad = self.commit("z")
        with patch.object(source, "metadata", side_effect=[dict(tag_name="v0.2.0"), bad]):
            with self.assertRaises(ValueError): source.release("mt3")

    def test_commit_403_after_200_release_resolves_exact_formal_tag(self):
        ls_out = f"{'1'*40}\trefs/tags/v0.2.0\n{'2'*40}\trefs/tags/v0.2.0^{{}}\n"
        with patch.object(source, "metadata", side_effect=[dict(tag_name="v0.2.0", draft=False, prerelease=False), urllib.error.HTTPError("url", 403, "rate limit", {}, None)]):
            with patch.object(source.subprocess, "check_output", return_value=ls_out) as mock_cmd:
                rel = source.release("mt3")
        self.assertEqual(rel["tag"], "v0.2.0")
        self.assertEqual(rel["commit"], "2" * 40)
        self.assertIn("refs/tags/v0.2.0", mock_cmd.call_args[0][0])

    def test_check_403_same_version_different_commit_raises_unverified(self):
        root = Path(tempfile.mkdtemp(prefix="aurora-source-test-"))
        info = root / "lib/python3.11/site-packages/bs_roformer_infer-0.3.0.dist-info"
        info.mkdir(parents=True)
        (info / "METADATA").write_text("Version: 0.3.0\n")
        (info / "direct_url.json").write_text(json.dumps(dict(
            url="https://github.com/openmirlab/bs-roformer-infer.git",
            vcs_info=dict(vcs="git", commit_id="9" * 40)
        )))
        with patch.object(source, "metadata", side_effect=urllib.error.HTTPError("url", 403, "rate limit", {}, None)):
            with patch.object(source, "_latest_formal_tag_via_redirect", return_value=("v0.3.0", False)):
                with patch.object(source.subprocess, "check_output", return_value=f"{'2'*40}\trefs/tags/v0.3.0\n"):
                    with self.assertRaises(ValueError):
                        source.check(root, "roformer")

    def test_rate_limit_403_does_not_promote_unreleased_tag(self):
        with patch.object(source, "metadata", side_effect=urllib.error.HTTPError("url", 403, "rate limit", {}, None)):
            with patch.object(source, "_latest_formal_tag_via_redirect", return_value=("", True)):
                with patch.object(source.subprocess, "check_output", return_value=f"{'e'*40}\tHEAD\n"):
                    rel = source.release("mt3")
        self.assertEqual(rel["tag"], "")
        self.assertEqual(rel["commit"], "e" * 40)


if __name__ == "__main__": unittest.main()
