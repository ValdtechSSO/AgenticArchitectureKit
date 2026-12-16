"""`aak context architecture`: declared and observed architecture for one snapshot, matching `aak validate` inputs."""

from __future__ import annotations

import contextlib
import io
import json
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

REPOSITORY_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(REPOSITORY_ROOT / "src"))

from agentic_architecture_kit.context_cli import run as context  # noqa: E402
from agentic_architecture_kit.validate_cli import run as validate  # noqa: E402


def _run(function, *arguments: str) -> tuple[int, dict]:
    output = io.StringIO()
    with contextlib.redirect_stdout(output):
        code = function(list(arguments))
    return code, json.loads(output.getvalue())


def _repository(base: Path, example: str) -> Path:
    root = base / "repository"
    shutil.copytree(REPOSITORY_ROOT / "examples" / example, root)
    for command in (["init", "-q"], ["add", "-A"], ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "base"]):
        subprocess.run(["git", *command], cwd=root, check=True, capture_output=True)
    return root


class ArchitectureViewTests(unittest.TestCase):
    def setUp(self) -> None:
        self.directory = tempfile.TemporaryDirectory()
        self.base = Path(self.directory.name)

    def tearDown(self) -> None:
        self.directory.cleanup()

    def test_view_inputs_equal_the_validation_report_inputs_and_nothing_is_written(self) -> None:
        root = _repository(self.base, "dotnet-invalid")
        code, view = _run(context, "--root", str(root), "architecture")
        _, report = _run(validate, "--root", str(root), "--format", "json")

        self.assertEqual(0, code)
        self.assertEqual(report["policyDigest"], view["inputs"]["policyDigest"])
        self.assertEqual(report["observedDigest"], view["inputs"]["observedDigest"])
        self.assertEqual(report["repositoryRevision"], view["inputs"]["repositoryRevision"])
        status = subprocess.run(["git", "status", "--porcelain", "--untracked-files=all"], cwd=root, capture_output=True, text=True).stdout
        self.assertEqual("", status)

    def test_invalid_dependency_is_an_observed_edge_between_declared_owners(self) -> None:
        root = _repository(self.base, "dotnet-invalid")
        _, view = _run(context, "--root", str(root), "architecture")

        edge = next(item for item in view["observed"]["edges"] if item["to"] == "Example.Cli")
        self.assertEqual(("source", "module:orders", "host:cli", True), (edge["level"], edge["fromOwner"], edge["toOwner"], edge["resolved"]))
        self.assertEqual("src/Modules/Orders/Features/OrderLifecycle/CreateOrder.cs", edge["sourcePath"])
        self.assertEqual(("syntactic", "exact", "dotnet-adapter"), (edge["resolution"], edge["confidence"], edge["provider"]))
        self.assertEqual([], view["declared"]["allowedProjectDependencies"])
        self.assertNotIn("allowed", json.dumps(view["observed"]["edges"]))

    def test_partial_observation_stays_visible(self) -> None:
        root = _repository(self.base, "dotnet-valid")
        stray = root / "tools" / "Stray.cs"
        stray.parent.mkdir()
        stray.write_text("namespace Somewhere.Else;\nusing Example.Orders;\nusing Vendor.Library;\npublic class Stray {}\n", encoding="utf-8")
        policy_path = root / ".agentic/policies/architecture/project-policy.json"
        policy = json.loads(policy_path.read_text(encoding="utf-8"))
        policy["projectSearchRoots"].append("tools")
        policy_path.write_text(json.dumps(policy), encoding="utf-8")

        _, view = _run(context, "--root", str(root), "architecture")

        edges = [item for item in view["observed"]["edges"] if item.get("sourcePath") == "tools/Stray.cs"]
        self.assertTrue(edges)
        self.assertTrue(all(item["fromProject"] is None and item["fromOwner"] is None for item in edges))
        vendor = next(item for item in edges if item["to"] == "Vendor.Library")
        self.assertEqual((None, False, []), (vendor["toOwner"], vendor["resolved"], vendor["toOwnerCandidates"]))
        self.assertIn("coverage", view["observed"]["semantic"])


if __name__ == "__main__":
    unittest.main()
