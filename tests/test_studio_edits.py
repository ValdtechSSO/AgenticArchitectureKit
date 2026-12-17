"""P6 policy edits (ADR-007): opt-in, byte-exact, validated in isolation, refused on conflict, restored on failure."""

from __future__ import annotations

import json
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

from agentic_architecture_kit import studio_edits  # noqa: E402
from test_studio_bridge import Bridge, _assets  # noqa: E402

POLICY = ".agentic/policies/architecture/project-policy.json"


def _git(root: Path, *arguments: str) -> str:
    return subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@example.invalid", *arguments],
                          cwd=root, check=True, capture_output=True, text=True).stdout.strip()


class ByteExactReplacementTests(unittest.TestCase):
    TEXT = """{
  "version": 1,
  "unknownTopLevel": {"keep": [1, 2, {"deep": "yes"}]},
  "modules": [
    {"id": "a", "root": "src/A", "featureRoot": "src/A/Features", "featureAreas": ["One"], "x-note": "kept"},
    {
      "id": "b",   "root": "src/B",
      "featureRoot": "src/B/Features"
    },
    {"id": "c", "root": "src/C"}
  ]
}
"""

    def test_only_the_feature_areas_value_changes(self) -> None:
        result = studio_edits.replace_feature_areas(self.TEXT, "a", ["One", "Two"])
        self.assertEqual(self.TEXT.replace('["One"]', '["One", "Two"]'), result)
        self.assertEqual(json.loads(result)["unknownTopLevel"], json.loads(self.TEXT)["unknownTopLevel"])

    def test_missing_feature_areas_are_inserted_after_the_feature_root(self) -> None:
        result = studio_edits.replace_feature_areas(self.TEXT, "b", ["New"])
        self.assertEqual(self.TEXT.replace('"featureRoot": "src/B/Features"', '"featureRoot": "src/B/Features", "featureAreas": ["New"]'), result)

    def test_unknown_modules_and_modules_without_a_feature_root_are_refused(self) -> None:
        for module, code in (("z", "unknown-module"), ("c", "no-feature-root")):
            with self.assertRaises(studio_edits.EditError) as raised:
                studio_edits.replace_feature_areas(self.TEXT, module, ["X"])
            self.assertEqual(code, raised.exception.code)

    def test_names_are_checked(self) -> None:
        for value in ("One", ["../x"], ["a", "a"], ["a b"], [1]):
            with self.assertRaises(studio_edits.EditError):
                studio_edits.validate_areas(value)


class PolicyEditBridgeTests(unittest.TestCase):
    def setUp(self) -> None:
        self.directory = tempfile.TemporaryDirectory()
        self.base = Path(self.directory.name)
        self.root = self.base / "repository"
        shutil.copytree(REPOSITORY_ROOT / "examples/dotnet-valid", self.root)
        _git(self.root, "init", "-q")
        _git(self.root, "add", "-A")
        _git(self.root, "commit", "-qm", "base")
        self.head = _git(self.root, "rev-parse", "HEAD")
        billing = self.root / "src/Modules/Orders/Features/Billing"
        billing.mkdir()
        (billing / "Invoice.cs").write_text("namespace Example.Orders.Features.Billing;\npublic class Invoice {}\n", encoding="utf-8")
        self.original = (self.root / POLICY).read_bytes()

    def tearDown(self) -> None:
        self.directory.cleanup()

    def _bridge(self, allow_edits: bool = True) -> Bridge:
        bridge = Bridge(self.root, _assets(self.base), allow_edits=allow_edits)
        self.addCleanup(bridge.close)
        return bridge

    def _prepare(self, bridge: Bridge, areas: list[str]) -> tuple[int, dict]:
        return bridge.api("POST", "/edits/feature-areas", {"module": "orders", "featureAreas": areas})

    def test_editing_does_not_exist_without_the_flag(self) -> None:
        bridge = self._bridge(allow_edits=False)
        status, envelope = self._prepare(bridge, ["OrderLifecycle", "Billing"])
        self.assertEqual((404, "edits-disabled"), (status, envelope["error"]["code"]))
        self.assertFalse(bridge.api("GET", "/session")[1]["data"]["editsEnabled"])

    def test_a_valid_change_is_previewed_without_touching_the_worktree(self) -> None:
        bridge = self._bridge()
        session = bridge.api("GET", "/session")[1]["data"]
        self.assertTrue(session["editsEnabled"])
        self.assertIn("@example-maintainer", session["policyAuthorities"])

        status, envelope = self._prepare(bridge, ["OrderLifecycle", "Billing"])
        self.assertEqual(200, status, envelope)
        candidate = envelope["data"]
        self.assertTrue(candidate["valid"], candidate["rejection"])
        self.assertIn('+    "featureAreas": ["OrderLifecycle", "Billing"],', candidate["diff"])
        self.assertEqual(self.head, candidate["base"])
        self.assertIn("CHG001", [item["rule"] for item in candidate["requiredDecisions"]])
        self.assertEqual(studio_edits.digest(self.original), candidate["originalDigest"])
        self.assertNotIn("_candidate", candidate)
        self.assertEqual(self.original, (self.root / POLICY).read_bytes())
        self.assertEqual("?? src/Modules/Orders/Features/Billing/", _git(self.root, "status", "--porcelain"))

        status, envelope = bridge.api("POST", f"/edits/{candidate['id']}/apply", {"confirm": False, "originalDigest": candidate["originalDigest"]})
        self.assertEqual((400, "confirmation-required"), (status, envelope["error"]["code"]))
        status, envelope = bridge.api("POST", f"/edits/{candidate['id']}/apply", {"confirm": True, "originalDigest": candidate["originalDigest"]})
        self.assertEqual(200, status, envelope)
        result = envelope["data"]
        self.assertEqual((True, False), (result["written"], result["committed"]))
        written = (self.root / POLICY).read_bytes()
        self.assertEqual(result["writtenDigest"], studio_edits.digest(written))
        self.assertEqual(self.original.replace(b'"featureAreas": ["OrderLifecycle"]', b'"featureAreas": ["OrderLifecycle", "Billing"]'), written)
        self.assertEqual(self.head, _git(self.root, "rev-parse", "HEAD"))
        self.assertIsNotNone(result["revalidation"]["summary"])
        self.assertEqual([], list((self.root / POLICY).parent.glob(".aak-studio-*")))

    def test_an_invalid_change_is_rejected_and_cannot_be_written(self) -> None:
        bridge = self._bridge()
        candidate = self._prepare(bridge, ["OrderLifecycle", "Ghost"])[1]["data"]
        self.assertFalse(candidate["valid"])
        self.assertIn("FEAT001", candidate["rejection"])
        status, envelope = bridge.api("POST", f"/edits/{candidate['id']}/apply", {"confirm": True, "originalDigest": candidate["originalDigest"]})
        self.assertEqual((409, "candidate-rejected"), (status, envelope["error"]["code"]))
        self.assertEqual(self.original, (self.root / POLICY).read_bytes())
        self.assertEqual(400, self._prepare(bridge, ["../escape"])[0])
        self.assertEqual(400, bridge.api("POST", "/edits/feature-areas", {"module": "missing", "featureAreas": ["A"]})[0])

    def test_a_concurrent_edit_is_detected(self) -> None:
        bridge = self._bridge()
        candidate = self._prepare(bridge, ["OrderLifecycle", "Billing"])[1]["data"]
        concurrent = self.original.replace(b'"version": 1', b'"version": 1 ')
        (self.root / POLICY).write_bytes(concurrent)
        status, envelope = bridge.api("POST", f"/edits/{candidate['id']}/apply", {"confirm": True, "originalDigest": candidate["originalDigest"]})
        self.assertEqual((409, "concurrent-edit"), (status, envelope["error"]["code"]))
        self.assertEqual(concurrent, (self.root / POLICY).read_bytes())

    def test_a_failed_write_restores_the_original(self) -> None:
        bridge = self._bridge()
        for failure in ("raise", "corrupt"):
            candidate = self._prepare(bridge, ["OrderLifecycle", "Billing"])[1]["data"]

            def broken(source: Path, destination: Path, mode: str = failure) -> None:
                if mode == "raise":
                    raise OSError("disk full")
                os.replace(source, destination)
                destination.write_bytes(b"{ half written")

            with mock.patch.object(studio_edits, "_replace", broken):
                status, envelope = bridge.api("POST", f"/edits/{candidate['id']}/apply", {"confirm": True, "originalDigest": candidate["originalDigest"]})
            self.assertEqual((500, "write-failed"), (status, envelope["error"]["code"]), failure)
            self.assertIn("restored", envelope["error"]["message"])
            self.assertEqual(self.original, (self.root / POLICY).read_bytes(), failure)
            self.assertEqual([], list((self.root / POLICY).parent.glob(".aak-studio-*")))


if __name__ == "__main__":
    unittest.main()
