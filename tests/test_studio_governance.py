"""P7: reviews and waivers as the engine applies them, and drafts that never approve anything."""

from __future__ import annotations

import json
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

REPOSITORY_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(REPOSITORY_ROOT / "src"))
sys.path.insert(0, str(REPOSITORY_ROOT / "tests"))

from test_studio_bridge import Bridge, _assets  # noqa: E402

POLICIES = ".agentic/policies/architecture"
DECISION = "architecture/decisions/ADR-001-compact-boundary.md"


def _git(root: Path, *arguments: str) -> str:
    return subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@example.invalid", *arguments],
                          cwd=root, check=True, capture_output=True, text=True).stdout.strip()


class StudioGovernanceTests(unittest.TestCase):
    def setUp(self) -> None:
        self.directory = tempfile.TemporaryDirectory()
        self.base = Path(self.directory.name)
        self.root = self.base / "repository"
        shutil.copytree(REPOSITORY_ROOT / "examples/dotnet-invalid", self.root)
        _git(self.root, "init", "-q")
        _git(self.root, "add", "-A")
        _git(self.root, "commit", "-qm", "base")
        self.bridge = Bridge(self.root, _assets(self.base))
        self.addCleanup(self.bridge.close)

    def tearDown(self) -> None:
        self.directory.cleanup()

    def _governance(self) -> dict:
        status, envelope = self.bridge.api("GET", "/governance")
        self.assertEqual(200, status, envelope)
        return envelope["data"]

    def _results(self, data: dict, rule: str) -> list[dict]:
        return [item for item in data["report"]["results"] if item["rule"] == rule]

    def _write(self, name: str, key: str, records: list[dict]) -> None:
        (self.root / POLICIES / name).write_text(json.dumps({"version": 1, key: records}), encoding="utf-8")

    def test_pending_reviews_carry_exact_fingerprints_and_templates_approve_nothing(self) -> None:
        self.assertEqual(409, self.bridge.api("POST", "/governance/review-template", {"fingerprints": ["x"]})[0])
        data = self._governance()
        self.assertEqual(([], []), (data["reviews"], data["waivers"]))
        pending = [item for item in data["report"]["results"] if item["status"] == "REVIEW_REQUIRED" and item.get("reviewFingerprint")]
        self.assertTrue(pending)

        status, envelope = self.bridge.api("POST", "/governance/review-template", {"fingerprints": [pending[0]["reviewFingerprint"]]})
        self.assertEqual(200, status, envelope)
        entry = envelope["data"]["reviews"][0]
        self.assertEqual((pending[0]["rule"], pending[0]["scope"], pending[0]["reviewFingerprint"]), (entry["rule"], entry["scope"], entry["subjectFingerprint"]))
        self.assertTrue(entry["decision"].startswith("Replace with"))
        self.assertIn("replace-with", entry["approvalEvidence"])
        self.assertEqual(400, self.bridge.api("POST", "/governance/review-template", {"fingerprints": ["0" * 64]})[0])
        self.assertEqual("", _git(self.root, "status", "--porcelain"))

    def test_a_stale_review_stays_pending(self) -> None:
        feature = next(item for item in self._results(self._governance(), "FEAT001") if item["status"] == "REVIEW_REQUIRED")
        self._write("reviews.json", "reviews", [{
            "id": "STALE-REVIEW", "rule": "FEAT001", "ruleDigest": feature["ruleDigest"], "scope": feature["scope"],
            "subjectFingerprint": "f" * 64, "decision": "Accepted for an older subject.", "authorityId": "example-maintainers",
            "reviewedBy": ["@example-maintainer"], "approvalEvidence": "github-pr-review:1",
            "authorizedBy": [DECISION], "reviewedAtRevision": _git(self.root, "rev-parse", "HEAD"),
            "reviewWhen": ["The subject changes"],
        }])

        data = self._governance()
        stale = [item for item in self._results(data, "REV001") if item["status"] == "REVIEW_REQUIRED"]
        self.assertEqual("STALE-REVIEW", stale[0]["evidence"]["review"])
        self.assertEqual("REVIEW_REQUIRED", next(item for item in self._results(data, "FEAT001") if item["scope"] == feature["scope"])["status"])
        self.assertEqual("STALE-REVIEW", data["reviews"][0]["id"])

    def test_a_pasted_waiver_draft_fails_closed_and_an_authorized_waiver_stays_waived(self) -> None:
        dependency = next(item for item in self._results(self._governance(), "DEP001") if item["status"] == "FAIL")
        self.assertEqual(400, self.bridge.api("POST", "/governance/waiver-draft", {"rule": "FEAT001", "scope": "src/Modules/Orders/Features"})[0])
        status, envelope = self.bridge.api("POST", "/governance/waiver-draft", {"rule": "DEP001", "scope": dependency["scope"]})
        self.assertEqual(200, status, envelope)
        draft = envelope["data"]["waiver"]
        self.assertEqual(["architecture/decisions/REPLACE-WITH-ACCEPTED-DECISION.md"], draft["authorizedBy"])
        self.assertEqual("", _git(self.root, "status", "--porcelain"))

        self._write("waivers.json", "waivers", [draft])
        data = self._governance()
        self.assertIn("FAIL", {item["status"] for item in self._results(data, "WVR001")})
        self.assertEqual("FAIL", next(item for item in self._results(data, "DEP001") if item["scope"] == dependency["scope"])["status"])

        authorized = {**draft, "decision": "Temporary CLI import.", "reason": "Migration in progress.", "risk": "Host coupling.",
                      "authorizedBy": [DECISION], "reviewWhen": ["The CLI import is removed."]}
        self._write("waivers.json", "waivers", [authorized])
        data = self._governance()
        waived = next(item for item in self._results(data, "DEP001") if item["scope"] == dependency["scope"])
        self.assertEqual(("WAIVED", draft["id"]), (waived["status"], waived["waiver"]))


if __name__ == "__main__":
    unittest.main()
