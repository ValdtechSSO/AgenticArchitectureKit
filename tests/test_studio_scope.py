"""AAK Studio's separate .NET validation scope (ADR-004): the real projects are observed and an unauthorized edge fails."""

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

from agentic_architecture_kit.validate_cli import run  # noqa: E402

STUDIO_ROOT = REPOSITORY_ROOT / "studio"
MODULE_PROJECT = "src/Modules/Reports/AakStudio.Reports.csproj"
HOST_PROJECT = "src/Hosts/Browser/AakStudio.Browser.csproj"


def _validate(root: Path) -> tuple[int, dict]:
    output = io.StringIO()
    with contextlib.redirect_stdout(output):
        code = run(["--root", str(root), "--format", "json"])
    return code, json.loads(output.getvalue())


def _results(report: dict, rule: str) -> list[dict]:
    return [item for item in report["results"] if item["rule"] == rule]


def _copy_scope(target: Path) -> Path:
    destination = target / "studio"
    shutil.copytree(
        STUDIO_ROOT,
        destination,
        ignore=shutil.ignore_patterns("bin", "obj", "artifacts", "runtime", "generated"),
    )
    return destination


class StudioScopeTests(unittest.TestCase):
    def test_scope_observes_the_real_projects_and_authorized_edges(self) -> None:
        code, report = _validate(STUDIO_ROOT)

        self.assertEqual("dotnet", report["adapter"])
        self.assertEqual(0, report["summary"]["FAIL"], [r for r in report["results"] if r["status"] == "FAIL"])
        architecture = _results(report, "ARC001")[0]
        self.assertEqual("PASS", architecture["status"])
        self.assertEqual(
            {
                MODULE_PROJECT,
                HOST_PROJECT,
                "tests/AakStudio.Reports.Tests/AakStudio.Reports.Tests.csproj",
                "tests/AakStudio.Browser.Tests/AakStudio.Browser.Tests.csproj",
            },
            set(architecture["evidence"]["projects"]),
        )
        self.assertEqual("PASS", _results(report, "DEP003")[0]["status"])
        self.assertIn(code, (0, 1))

    def test_base_comparison_reads_the_policy_of_the_validated_scope(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            repository = Path(directory)
            shutil.copytree(REPOSITORY_ROOT / ".agentic/policies", repository / ".agentic/policies")
            scope = _copy_scope(repository)
            (scope / ".agentic/policies/architecture/reviews.json").write_text('{"version": 1, "reviews": []}', encoding="utf-8")
            for command in (["init", "-q"], ["add", "-A"], ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "base"]):
                subprocess.run(["git", *command], cwd=repository, check=True, capture_output=True)

            output = io.StringIO()
            with contextlib.redirect_stdout(output):
                run(["--root", str(scope), "--base-ref", "HEAD", "--format", "json"])
            report = json.loads(output.getvalue())

        growth = _results(report, "CHG001")
        self.assertTrue(growth)
        self.assertEqual({"PASS"}, {item["status"] for item in growth}, growth)

    def test_module_project_reference_to_the_host_fails(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            scope = _copy_scope(Path(directory))
            project = scope / MODULE_PROJECT
            project.write_text(
                project.read_text(encoding="utf-8").replace(
                    "</Project>",
                    '  <ItemGroup>\n    <ProjectReference Include="../../Hosts/Browser/AakStudio.Browser.csproj" />\n'
                    "  </ItemGroup>\n</Project>",
                ),
                encoding="utf-8",
            )

            code, report = _validate(scope)

        self.assertEqual(1, code)
        self.assertEqual("FAIL", _results(report, "DEP001")[0]["status"])
        self.assertIn("FAIL", {item["status"] for item in _results(report, "DEP003")})

    def test_module_source_importing_the_host_fails(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            scope = _copy_scope(Path(directory))
            source = scope / "src/Modules/Reports/Features/ReportBrowsing/FindingFilter.cs"
            source.write_text("using AakStudio.Browser.Ui;\n" + source.read_text(encoding="utf-8"), encoding="utf-8")

            code, report = _validate(scope)

        self.assertEqual(1, code)
        self.assertEqual("FAIL", _results(report, "DEP001")[0]["status"])


if __name__ == "__main__":
    unittest.main()
