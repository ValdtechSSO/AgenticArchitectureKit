"""P8 project setup (ADR-008): isolated preview, new files only, existing work kept, full rollback on failure."""

from __future__ import annotations

import os
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

REPOSITORY_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(REPOSITORY_ROOT / "src"))
sys.path.insert(0, str(REPOSITORY_ROOT / "tests"))

from agentic_architecture_kit import studio_setup  # noqa: E402
from test_studio_bridge import Bridge, _assets  # noqa: E402

OPTIONS = {"codeowner": "@example/architecture", "authorityId": "example-maintainers", "authorityMode": "team", "protectedBranch": "main"}


def _git(root: Path, *arguments: str) -> str:
    return subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@example.invalid", *arguments],
                          cwd=root, check=True, capture_output=True, text=True).stdout.strip()


def _tree(root: Path) -> dict[str, bytes]:
    return {path.relative_to(root).as_posix(): path.read_bytes() for path in root.rglob("*")
            if path.is_file() and ".git" not in path.relative_to(root).parts}


class StudioSetupTests(unittest.TestCase):
    def setUp(self) -> None:
        self.directory = tempfile.TemporaryDirectory()
        self.base = Path(self.directory.name)
        self.root = self.base / "existing"
        source = REPOSITORY_ROOT / "examples/dotnet-valid"
        shutil.copytree(source / "src", self.root / "src")
        (self.root / "README.md").write_text("# Existing project\n", encoding="utf-8")
        (self.root / "AGENTS.md").write_text("# Our own agent notes\n", encoding="utf-8")
        (self.root / ".github").mkdir()
        (self.root / ".github/CODEOWNERS").write_text("* @our/team\n", encoding="utf-8")
        _git(self.root, "init", "-q")
        _git(self.root, "add", "-A")
        _git(self.root, "commit", "-qm", "existing work")
        studio_setup.journal_path(self.root).unlink(missing_ok=True)
        self.assets = _assets(self.base)

    def tearDown(self) -> None:
        studio_setup.journal_path(self.root).unlink(missing_ok=True)
        self.directory.cleanup()

    def _bridge(self, root: Path | None = None, allow_edits: bool = True) -> Bridge:
        bridge = Bridge(root or self.root, self.assets, allow_edits=allow_edits)
        self.addCleanup(bridge.close)
        return bridge

    def _preview(self, bridge: Bridge, **values: str) -> dict:
        status, envelope = bridge.api("POST", "/setup/preview", {**OPTIONS, **values})
        self.assertEqual(200, status, envelope)
        return envelope["data"]

    def test_adoption_preview_lists_files_and_keeps_existing_work_untouched(self) -> None:
        bridge = self._bridge()
        self.assertEqual("adopt", bridge.api("GET", "/session")[1]["data"]["setupRecommendation"])
        before = _tree(self.root)

        preview = self._preview(bridge, mode="adopt", ci="github")
        self.assertTrue(preview["valid"], preview)
        paths = [item["path"] for item in preview["files"]]
        self.assertIn(".agentic/policies/architecture/project-policy.json", paths)
        self.assertIn(".github/workflows/architecture.yml", paths)
        self.assertNotIn(".github/CODEOWNERS", paths)
        self.assertIn(".github/CODEOWNERS", preview["preserved"])
        self.assertFalse(any(path.startswith((".agentic/generated/", ".agentic/runtime/")) for path in paths))
        self.assertIsNotNone(preview["validation"]["summary"])
        self.assertEqual(before, _tree(self.root))
        self.assertEqual("", _git(self.root, "status", "--porcelain"))

    def test_apply_creates_only_new_files_validates_and_never_commits(self) -> None:
        bridge = self._bridge()
        preview = self._preview(bridge, mode="adopt")
        head = _git(self.root, "rev-parse", "HEAD")
        (self.root / "domain").mkdir(exist_ok=True)
        raced = next(item["path"] for item in preview["files"] if item["path"].endswith("waivers.json"))
        (self.root / raced).parent.mkdir(parents=True, exist_ok=True)
        (self.root / raced).write_text('{"version": 1, "waivers": []}\n', encoding="utf-8")

        status, envelope = bridge.api("POST", f"/setup/{preview['id']}/apply", {"confirm": True})
        self.assertEqual(200, status, envelope)
        result = envelope["data"]
        self.assertIn(raced, result["preserved"])
        self.assertEqual('{"version": 1, "waivers": []}\n', (self.root / raced).read_text(encoding="utf-8"))
        self.assertEqual("# Our own agent notes\n", (self.root / "AGENTS.md").read_text(encoding="utf-8"))
        self.assertEqual("* @our/team\n", (self.root / ".github/CODEOWNERS").read_text(encoding="utf-8"))
        for item in preview["files"]:
            if item["path"] != raced:
                self.assertEqual(item["content"], (self.root / item["path"]).read_text(encoding="utf-8"), item["path"])
        self.assertFalse(result["committed"])
        self.assertIsNotNone(result["validation"]["summary"])
        self.assertEqual(head, _git(self.root, "rev-parse", "HEAD"))
        self.assertFalse(studio_setup.journal_path(self.root).exists())

    def test_a_failed_create_removes_everything_the_operation_created(self) -> None:
        bridge = self._bridge()
        preview = self._preview(bridge, mode="adopt")
        before = _tree(self.root)
        calls = {"count": 0}

        def failing(source: Path, target: Path) -> None:
            calls["count"] += 1
            if calls["count"] == 3:
                raise OSError("disk full")
            os.link(source, target)

        with mock.patch.object(studio_setup, "_create", failing):
            status, envelope = bridge.api("POST", f"/setup/{preview['id']}/apply", {"confirm": True})
        self.assertEqual((500, "setup-failed"), (status, envelope["error"]["code"]))
        self.assertIn("removed", envelope["error"]["message"])
        self.assertEqual(before, _tree(self.root))
        self.assertFalse((self.root / ".agentic").exists())
        self.assertFalse(studio_setup.journal_path(self.root).exists())

    def test_a_new_project_is_initialized_from_a_staging_copy(self) -> None:
        empty = self.base / "new-project"
        empty.mkdir()
        bridge = self._bridge(empty)
        self.assertEqual("init", bridge.api("GET", "/session")[1]["data"]["setupRecommendation"])
        preview = self._preview(bridge, mode="init", adapter="python")
        self.assertTrue(preview["valid"], preview)
        self.assertEqual([], [path.name for path in empty.iterdir()])
        status, envelope = bridge.api("POST", f"/setup/{preview['id']}/apply", {"confirm": True})
        self.assertEqual(200, status, envelope)
        self.assertTrue((empty / ".agentic/policies/architecture/project-policy.json").is_file())

    def test_inputs_are_checked_and_apply_needs_the_flag_and_confirmation(self) -> None:
        bridge = self._bridge(allow_edits=False)
        for bad in ({"mode": "adopt", "codeowner": "nobody"}, {"mode": "adopt", "codeowner": "@a", "adapter": "rust"},
                    {"mode": "init", "codeowner": "@a", "ci": "github"}, {"mode": "adopt", "codeowner": "@a", "extra": "x"},
                    {"mode": "adopt", "codeowner": "@a", "protectedBranch": "--force"}):
            self.assertEqual(400, bridge.api("POST", "/setup/preview", bad)[0], bad)
        preview = self._preview(bridge, mode="adopt")
        self.assertFalse(preview["editsEnabled"])
        self.assertEqual((404, "edits-disabled"), (lambda r: (r[0], r[1]["error"]["code"]))(bridge.api("POST", f"/setup/{preview['id']}/apply", {"confirm": True})))

        editing = self._bridge()
        preview = self._preview(editing, mode="adopt")
        self.assertEqual(400, editing.api("POST", f"/setup/{preview['id']}/apply", {"confirm": False})[0])
        self.assertEqual(404, editing.api("POST", f"/edits/{preview['id']}/apply", {"confirm": True, "originalDigest": "x"})[0])


if __name__ == "__main__":
    unittest.main()
