"""P5: task timelines from durable checkpoints. Reading never writes a receipt; failures, drift and a missing plan stay explicit."""

from __future__ import annotations

import contextlib
import io
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

REPOSITORY_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(REPOSITORY_ROOT / "src"))
sys.path.insert(0, str(REPOSITORY_ROOT / "tests"))

from agentic_architecture_kit.checkpoint_cli import run as checkpoint  # noqa: E402
from test_studio_bridge import Bridge, _assets  # noqa: E402

TASK = "long-task"
STATE = f".agentic/runtime/checkpoints/{TASK}/draft-state.json"


def _git(root: Path, *arguments: str) -> None:
    subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@example.invalid", *arguments], cwd=root, check=True, capture_output=True)


class StudioTaskTests(unittest.TestCase):
    def setUp(self) -> None:
        self.directory = tempfile.TemporaryDirectory()
        self.base = Path(self.directory.name)
        self.root = self.base / "repository"
        (self.root / "docs").mkdir(parents=True)
        (self.root / "docs/plan.md").write_text("# Plan\n\nDeliver the outcome.\n", encoding="utf-8")
        (self.root / "work.txt").write_text("baseline\n", encoding="utf-8")
        _git(self.root, "init", "-q")
        _git(self.root, "add", ".")
        _git(self.root, "commit", "-qm", "baseline")
        self._state("Write the first segment.")
        self.assertEqual(0, self._cli("create", "--task-id", TASK, "--plan", "docs/plan.md", "--state", STATE, "--no-tests-reason", "Planning only.")[0])
        self.assertEqual(0, self._cli("resume", "--task-id", TASK, "--plan", "docs/plan.md")[0])
        (self.root / "work.txt").write_text("segment two\n", encoding="utf-8")
        code, _ = self._cli("run-test", "--task-id", TASK, "--", sys.executable, "-c", "raise SystemExit(3)")
        self.assertEqual(3, code)
        self._state("Fix the failing test.", risk=True)
        self.assertEqual(0, self._cli("create", "--task-id", TASK, "--plan", "docs/plan.md", "--state", STATE)[0])

    def tearDown(self) -> None:
        self.directory.cleanup()

    def _state(self, objective: str, risk: bool = False) -> None:
        state = {
            "version": 1,
            "globalObjective": "Deliver the outcome.",
            "activeInvariants": [{"id": "INV-001", "statement": "Behavior stays compatible.", "status": "holds", "evidence": ["docs/plan.md"]}],
            "decisions": [],
            "planDeviations": [],
            "openRisks": [{"id": "RISK-001", "description": "The test fails.", "severity": "high", "mitigation": "Fix it.", "owner": "@team", "trigger": "Next run"}] if risk else [],
            "resolvedRisks": [],
            "nextObjective": objective,
        }
        path = self.root / STATE
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(state), encoding="utf-8")

    def _cli(self, command: str, *arguments: str) -> tuple[int, str]:
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(io.StringIO()):
            if command == "run-test":
                code = checkpoint(["run-test", "--root", str(self.root), *arguments])
            else:
                code = checkpoint([command, "--root", str(self.root), *arguments])
        return code, output.getvalue()

    def _receipts(self) -> list[str]:
        return sorted(path.name for path in (self.root / ".agentic/runtime/checkpoints" / TASK / "receipts").glob("*.json"))

    def test_history_lists_every_checkpoint_with_failed_tests_explicit(self) -> None:
        code, listing = self._cli("list")
        task = json.loads(listing)["tasks"][0]
        self.assertEqual((0, TASK, True, 2, "docs/plan.md"), (code, task["taskId"], task["valid"], task["checkpointCount"], task["plan"]["path"]))

        history = json.loads(self._cli("history", "--task-id", TASK)[1])
        self.assertEqual([1, 2], [item["sequence"] for item in history["checkpoints"]])
        latest = history["checkpoints"][-1]
        self.assertEqual("failed", latest["testAssessment"]["status"])
        self.assertEqual(("failed", 3), (latest["tests"][0]["outcome"], latest["tests"][0]["exitCode"]))
        self.assertEqual(["RISK-001"], [risk["id"] for risk in latest["openRisks"]])
        self.assertEqual("Fix the failing test.", latest["nextObjective"])

    def test_bridge_reading_never_writes_a_receipt_and_shows_drift(self) -> None:
        bridge = Bridge(self.root, _assets(self.base))
        self.addCleanup(bridge.close)
        before = self._receipts()

        status, envelope = bridge.api("GET", "/tasks")
        self.assertEqual((200, TASK), (status, envelope["data"]["tasks"][0]["taskId"]))
        status, envelope = bridge.api("GET", f"/tasks/{TASK}")
        self.assertEqual(200, status)
        data = envelope["data"]
        self.assertEqual("RESUME_REQUIRED", data["verification"]["checkpoint"]["status"])
        self.assertIsNone(data["planError"])

        (self.root / "work.txt").write_text("unplanned change\n", encoding="utf-8")
        data = bridge.api("GET", f"/tasks/{TASK}")[1]["data"]
        self.assertEqual("UNRESUMED_WORKSPACE_DRIFT", data["verification"]["checkpoint"]["status"])
        self.assertIn(("CPK004", "FAIL"), [(item["rule"], item["status"]) for item in data["verification"]["findings"]])
        self.assertEqual(before, self._receipts())

    def test_a_missing_plan_is_explicit_and_the_history_stays_visible(self) -> None:
        bridge = Bridge(self.root, _assets(self.base))
        self.addCleanup(bridge.close)
        (self.root / "docs/plan.md").unlink()

        status, envelope = bridge.api("GET", f"/tasks/{TASK}")
        self.assertEqual(200, status)
        data = envelope["data"]
        self.assertIsNone(data["verification"])
        self.assertIn("plan", data["planError"].lower())
        self.assertEqual(2, len(data["history"]["checkpoints"]))

    def test_a_tampered_chain_is_listed_as_invalid_and_unknown_tasks_are_refused(self) -> None:
        latest = sorted((self.root / ".agentic/runtime/checkpoints" / TASK).glob("checkpoint-*.json"))[-1]
        value = json.loads(latest.read_text(encoding="utf-8"))
        value["state"]["nextObjective"] = "Rewritten."
        latest.write_text(json.dumps(value), encoding="utf-8")

        task = json.loads(self._cli("list")[1])["tasks"][0]
        self.assertEqual((TASK, False), (task["taskId"], task["valid"]))
        self.assertIn("digest", task["error"].lower())

        bridge = Bridge(self.root, _assets(self.base))
        self.addCleanup(bridge.close)
        self.assertEqual(404, bridge.api("GET", "/tasks/other-task")[0])
        self.assertEqual(404, bridge.api("GET", "/tasks/..%2f..")[0])


if __name__ == "__main__":
    unittest.main()
