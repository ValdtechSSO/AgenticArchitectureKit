"""`aak studio` bridge (ADR-005): loopback API, exact CLI results, bounded runs and safe assets."""

from __future__ import annotations

import contextlib
import http.client
import io
import json
import os
import shutil
import socket
import subprocess
import sys
import tempfile
import threading
import time
import unittest
from pathlib import Path

REPOSITORY_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(REPOSITORY_ROOT / "src"))

from agentic_architecture_kit import studio_cli  # noqa: E402
from agentic_architecture_kit.studio_cli import create_server  # noqa: E402
from agentic_architecture_kit.validate_cli import run as validate  # noqa: E402

TERMINAL = {"succeeded", "configuration-error", "failed", "cancelled", "timeout"}


def _git(root: Path, *arguments: str) -> str:
    return subprocess.run(["git", *arguments], cwd=root, check=True, capture_output=True, text=True).stdout.strip()


def _repository(base: Path, example: str | None) -> Path:
    root = base / "repository"
    if example:
        shutil.copytree(REPOSITORY_ROOT / "examples" / example, root)
    else:
        root.mkdir()
        (root / "README.md").write_text("not configured\n", encoding="utf-8")
    _git(root, "init", "-q")
    _git(root, "add", "-A")
    _git(root, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "base")
    return root


def _assets(base: Path) -> Path:
    assets = base / "assets"
    (assets / "browser").mkdir(parents=True)
    (assets / "index.html").write_text("<!doctype html><title>AAK Studio</title>", encoding="utf-8")
    (assets / "browser" / "app.wasm").write_bytes(b"\0asm\1\0\0\0")
    (base / "secret.txt").write_text("outside the assets", encoding="utf-8")
    with contextlib.suppress(OSError):
        os.symlink(base / "secret.txt", assets / "linked.txt")
    return assets


def _cli_report(root: Path, *arguments: str) -> tuple[int, dict]:
    output = io.StringIO()
    with contextlib.redirect_stdout(output):
        code = validate(["--root", str(root), "--format", "json", *arguments])
    return code, json.loads(output.getvalue())


class Bridge:
    def __init__(self, root: Path, assets: Path, timeout: float = 120, allow_edits: bool = False) -> None:
        self.server = create_server(root, assets, 0, timeout, allow_edits)
        self.port = self.server.server_address[1]
        self.session = self.server.session
        self.thread = threading.Thread(target=self.server.serve_forever, kwargs={"poll_interval": 0.05}, daemon=True)
        self.thread.start()

    def request(self, method: str, path: str, body: object = None, headers: dict[str, str] | None = None, token: bool = True,
                raw: bytes | None = None) -> tuple[int, dict[str, str], bytes]:
        connection = http.client.HTTPConnection("127.0.0.1", self.port, timeout=30)
        sent = {"Host": f"127.0.0.1:{self.port}"}
        if token:
            sent["Authorization"] = "Bearer " + self.session.secret
        payload = raw
        if body is not None:
            payload = json.dumps(body).encode("utf-8")
            sent["Content-Type"] = "application/json"
        sent.update(headers or {})
        connection.request(method, path, body=payload, headers=sent)
        response = connection.getresponse()
        data = response.read()
        connection.close()
        return response.status, {key.lower(): value for key, value in response.getheaders()}, data

    def api(self, method: str, path: str, body: object = None, **options: object) -> tuple[int, dict]:
        status, _, data = self.request(method, "/api/v1" + path, body, **options)
        return status, json.loads(data)

    def wait(self, run_id: str, deadline: float = 120) -> dict:
        end = time.monotonic() + deadline
        while time.monotonic() < end:
            status, envelope = self.api("GET", f"/validations/{run_id}")
            assert status == 200, envelope
            if envelope["data"]["state"] in TERMINAL:
                return envelope["data"]
            time.sleep(0.05)
        raise AssertionError("The validation did not finish.")

    def close(self) -> None:
        self.session.shutdown()
        self.server.shutdown()
        self.server.server_close()


class StudioBridgeTests(unittest.TestCase):
    def setUp(self) -> None:
        self.directory = tempfile.TemporaryDirectory()
        self.base = Path(self.directory.name)
        self.assets = _assets(self.base)

    def tearDown(self) -> None:
        self.directory.cleanup()

    def _bridge(self, example: str | None = "dotnet-invalid", timeout: float = 120) -> Bridge:
        bridge = Bridge(_repository(self.base, example), self.assets, timeout)
        self.addCleanup(bridge.close)
        return bridge

    def _slow(self, bridge: Bridge) -> None:
        bridge.session._command = lambda run: [sys.executable, "-c", "import time; time.sleep(30)"]  # noqa: SLF001

    # ----------------------------------------------------------------- access

    def test_api_requires_the_session_secret_loopback_host_and_same_origin(self) -> None:
        bridge = self._bridge()
        self.assertEqual(401, bridge.api("GET", "/session", token=False)[0])
        self.assertEqual(401, bridge.api("GET", "/session", headers={"Authorization": "Bearer wrong"})[0])
        self.assertEqual(421, bridge.api("GET", "/session", headers={"Host": f"evil.example:{bridge.port}"})[0])
        self.assertEqual(403, bridge.api("GET", "/session", headers={"Origin": "https://evil.example"})[0])
        self.assertEqual(403, bridge.api("POST", "/validations", {}, headers={"Sec-Fetch-Site": "cross-site"})[0])
        status, headers, _ = bridge.request("GET", "/api/v1/session")
        self.assertEqual(200, status)
        self.assertNotIn("access-control-allow-origin", headers)
        self.assertEqual("no-store", headers["cache-control"])

    def test_session_describes_the_bound_repository_without_secrets(self) -> None:
        bridge = self._bridge()
        status, envelope = bridge.api("GET", "/session")
        self.assertEqual((200, 1), (status, envelope["apiVersion"]))
        data = envelope["data"]
        self.assertEqual("dotnet-invalid-example", data["project"])
        self.assertEqual(_git(bridge.session.root, "rev-parse", "HEAD"), data["repositoryRevision"])
        self.assertFalse(data["worktreeDirty"])
        self.assertIn("POST /validations", data["operations"])
        self.assertNotIn(bridge.session.secret, json.dumps(envelope))

    # ------------------------------------------------------------ validations

    def test_strict_validation_returns_the_cli_report_unchanged(self) -> None:
        bridge = self._bridge()
        status, envelope = bridge.api("POST", "/validations", {})
        self.assertEqual(202, status)
        run = bridge.wait(envelope["data"]["id"])
        code, expected = _cli_report(bridge.session.root, "--fail-on-review")

        self.assertEqual(("succeeded", code), (run["state"], run["exitCode"]))
        report = run["report"]
        for key in [key for key in expected if key.endswith("Digest")] + ["repositoryRevision", "summary", "results", "project", "toolVersion"]:
            self.assertEqual(expected[key], report[key], key)
        self.assertEqual({key for key in expected}, {key for key in report})
        self.assertEqual("", _git(bridge.session.root, "status", "--porcelain", "--untracked-files=all"))

    def test_non_strict_validation_keeps_the_pending_review_visible(self) -> None:
        bridge = self._bridge("dotnet-valid")
        strict = bridge.wait(bridge.api("POST", "/validations", {"strict": True})[1]["data"]["id"])
        relaxed = bridge.wait(bridge.api("POST", "/validations", {"strict": False})[1]["data"]["id"])
        self.assertEqual((1, 0), (strict["exitCode"], relaxed["exitCode"]))
        self.assertEqual(1, relaxed["report"]["summary"]["REVIEW_REQUIRED"])

    def test_configuration_errors_are_a_separate_state(self) -> None:
        bridge = self._bridge(None)
        run = bridge.wait(bridge.api("POST", "/validations", {})[1]["data"]["id"])
        self.assertEqual(("configuration-error", 2, None), (run["state"], run["exitCode"], run["report"]))
        self.assertTrue(run["error"])

    def test_one_active_validation_that_can_be_cancelled(self) -> None:
        bridge = self._bridge()
        self._slow(bridge)
        run_id = bridge.api("POST", "/validations", {})[1]["data"]["id"]
        self.assertEqual(409, bridge.api("POST", "/validations", {})[0])
        status, envelope = bridge.api("DELETE", f"/validations/{run_id}")
        self.assertEqual(200, status)
        run = bridge.wait(run_id, deadline=20)
        self.assertEqual(("cancelled", None, None), (run["state"], run["exitCode"], run["report"]))
        self.assertEqual(202, bridge.api("POST", "/validations", {})[0])

    def test_an_overdue_validation_is_stopped(self) -> None:
        bridge = self._bridge(timeout=0.5)
        self._slow(bridge)
        run = bridge.wait(bridge.api("POST", "/validations", {})[1]["data"]["id"], deadline=20)
        self.assertEqual(("timeout", None), (run["state"], run["report"]))

    def test_the_git_base_is_resolved_before_it_reaches_the_cli(self) -> None:
        bridge = self._bridge()
        for value in ("--upload-pack=touch /tmp/x", "HEAD..main", "a b", "x" * 300):
            status, envelope = bridge.api("POST", "/validations", {"baseRef": value})
            self.assertEqual((400, "invalid-base-ref"), (status, envelope["error"]["code"]), value)
        status, envelope = bridge.api("POST", "/validations", {"baseRef": "does-not-exist"})
        self.assertEqual((400, "unknown-base-ref"), (status, envelope["error"]["code"]))

        run = bridge.wait(bridge.api("POST", "/validations", {"baseRef": "HEAD"})[1]["data"]["id"])
        self.assertEqual(_git(bridge.session.root, "rev-parse", "HEAD"), run["baseRevision"])
        self.assertEqual(run["baseRevision"], run["report"]["baseRevision"])

    def test_requests_are_bounded_and_shaped(self) -> None:
        bridge = self._bridge()
        self.assertEqual(413, bridge.api("POST", "/validations", raw=b"{" + b" " * 5000 + b"}", headers={"Content-Type": "application/json"})[0])
        self.assertEqual(415, bridge.api("POST", "/validations", raw=b"{}", headers={"Content-Type": "text/plain"})[0])
        self.assertEqual(400, bridge.api("POST", "/validations", {"strict": "yes"})[0])
        self.assertEqual(400, bridge.api("POST", "/validations", {"command": "rm -rf /"})[0])
        self.assertEqual(404, bridge.api("GET", "/validations/../../etc/passwd")[0])
        self.assertEqual(404, bridge.api("GET", "/validations/run-0000000000000000")[0])
        self.assertEqual(404, bridge.api("PUT", "/session")[0])

    def test_only_the_last_two_completed_results_are_retained(self) -> None:
        bridge = self._bridge()
        ids = [bridge.wait(bridge.api("POST", "/validations", {"strict": False})[1]["data"]["id"])["id"] for _ in range(3)]
        self.assertEqual(404, bridge.api("GET", f"/validations/{ids[0]}")[0])
        self.assertEqual(200, bridge.api("GET", f"/validations/{ids[2]}")[0])

    def test_rule_explanations_come_from_the_catalog_only(self) -> None:
        bridge = self._bridge()
        status, envelope = bridge.api("GET", "/rules/DEP001")
        self.assertEqual(200, status)
        self.assertEqual("DEP001", envelope["data"]["rule"]["id"] if "rule" in envelope["data"] else envelope["data"]["id"])
        for rule in ("XYZ999", "dep001", "DEP001;ls", "..%2f"):
            self.assertEqual(404, bridge.api("GET", f"/rules/{rule}")[0], rule)

    # ------------------------------------------------------- architecture

    def test_architecture_view_and_impact_of_a_path_from_it(self) -> None:
        bridge = self._bridge()
        self.assertEqual((400, "path-not-in-view"), self._impact(bridge, "src/Example.csproj"))

        status, envelope = bridge.api("GET", "/architecture")
        self.assertEqual(200, status)
        view = envelope["data"]
        session = bridge.api("GET", "/session")[1]["data"]
        self.assertEqual(session["inputs"]["policyDigest"], view["inputs"]["policyDigest"])
        self.assertTrue(any(edge["toOwner"] == "host:cli" for edge in view["observed"]["edges"]))

        status, envelope = bridge.api("POST", "/impact", {"path": "src/Example.csproj"})
        self.assertEqual(200, status)
        self.assertEqual("src/Example.csproj", envelope["data"]["path"])
        self.assertEqual(["src/Example.csproj"], [owner["path"] for owner in envelope["data"]["owners"]])
        for value in ("../secret", "/etc/passwd", "--help", "src//Example.csproj", "src/./Example.csproj", "README.md"):
            self.assertEqual(400, self._impact(bridge, value)[0], value)
        self.assertEqual(400, bridge.api("POST", "/impact", {"path": "src/Example.csproj", "extra": 1})[0])

    def _impact(self, bridge: Bridge, path: str) -> tuple[int, str]:
        status, envelope = bridge.api("POST", "/impact", {"path": path})
        return status, envelope.get("error", {}).get("code", "")

    # ----------------------------------------------------------------- assets

    def test_only_published_assets_are_served(self) -> None:
        bridge = self._bridge()
        status, headers, body = bridge.request("GET", "/", token=False)
        self.assertEqual(200, status)
        self.assertIn(b"AAK Studio", body)
        self.assertEqual("nosniff", headers["x-content-type-options"])
        self.assertIn("'wasm-unsafe-eval'", headers["content-security-policy"])
        self.assertIn("frame-ancestors 'none'", headers["content-security-policy"])
        status, headers, _ = bridge.request("GET", "/browser/app.wasm", token=False)
        self.assertEqual((200, "application/wasm"), (status, headers["content-type"]))
        for path in ("/../secret.txt", "/%2e%2e/secret.txt", "/browser/../../secret.txt", "/linked.txt", "/browser//app.wasm", "/missing"):
            self.assertEqual(404, bridge.request("GET", path, token=False)[0], path)
        self.assertEqual(405, bridge.request("POST", "/index.html", {}, token=False)[0])

    # -------------------------------------------------------------------- CLI

    def test_a_busy_stable_port_is_refused_with_the_temporary_alternative(self) -> None:
        holder = socket.socket()
        holder.bind(("127.0.0.1", 0))
        holder.listen()
        self.addCleanup(holder.close)
        port = holder.getsockname()[1]
        errors = io.StringIO()
        with contextlib.redirect_stderr(errors):
            code = studio_cli.run(["--root", str(REPOSITORY_ROOT), "--assets", str(self.assets), "--port", str(port)])
        self.assertEqual(2, code)
        self.assertIn("--temporary", errors.getvalue())

    def test_missing_assets_are_reported(self) -> None:
        errors = io.StringIO()
        with contextlib.redirect_stderr(errors):
            code = studio_cli.run(["--root", str(REPOSITORY_ROOT), "--assets", str(self.base / "nothing")])
        self.assertEqual(2, code)
        self.assertIn("index.html is missing", errors.getvalue())


if __name__ == "__main__":
    unittest.main()
