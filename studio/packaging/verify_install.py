#!/usr/bin/env python3
"""Verify the AAK distributions as a user installs them, outside the checkout and without a .NET SDK (P4, ADR-006).

Usage: python3 studio/packaging/verify_install.py WHEEL_DIRECTORY

The directory holds the kit wheel and the agentic-architecture-kit-studio wheel. The script checks, in fresh virtual
environments whose PATH contains only Python, git and the environment itself:

1. CLI only: `aak validate` works and `aak studio` explains how to install the assets.
2. Kit and assets at the same version: `aak studio` serves the page, WebAssembly with its MIME type, and a validation
   whose summary equals the installed CLI's.
3. Assets of another version: `aak studio` refuses them.
"""

from __future__ import annotations

import json
import os
import re
import shutil
import signal
import subprocess
import sys
import tempfile
import time
import urllib.request
import zipfile
from pathlib import Path

REPOSITORY = Path(__file__).resolve().parents[2]


def _check(condition: bool, message: str) -> None:
    if not condition:
        raise SystemExit(f"verify_install: FAILED: {message}")
    print(f"verify_install: ok: {message}", flush=True)


def _wheel(directory: Path, prefix: str) -> Path:
    matches = sorted(directory.glob(f"{prefix}-*-py3-none-any.whl"))
    if len(matches) != 1:
        raise SystemExit(f"verify_install: expected one {prefix} wheel in {directory}, found {len(matches)}")
    return matches[0]


class Environment:
    def __init__(self, base: Path, name: str, wheels: list[Path]) -> None:
        self.path = base / name
        subprocess.run([sys.executable, "-m", "venv", str(self.path)], check=True)
        self.bin = self.path / ("Scripts" if os.name == "nt" else "bin")
        tools = base / f"{name}-tools"
        tools.mkdir()
        git = shutil.which("git")
        if git is None:
            raise SystemExit("verify_install: git is required")
        (tools / "git").symlink_to(git)
        # Only the environment and git: no dotnet, no user tools.
        self.env = {"PATH": f"{self.bin}{os.pathsep}{tools}", "HOME": str(base), "LANG": "C.UTF-8"}
        subprocess.run([str(self.bin / "python"), "-m", "pip", "install", "--quiet", "--no-deps", "--no-index", *map(str, wheels)], check=True, env=self.env)

    def run(self, *arguments: str, cwd: Path) -> subprocess.CompletedProcess[str]:
        return subprocess.run([str(self.bin / "aak"), *arguments], cwd=cwd, env=self.env, capture_output=True, text=True, timeout=300)

    def start_studio(self, root: Path) -> tuple[subprocess.Popen[str], str]:
        process = subprocess.Popen(
            [str(self.bin / "aak"), "studio", "--root", str(root), "--temporary"],
            cwd=root, env=self.env, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True,
        )
        deadline = time.monotonic() + 60
        assert process.stdout is not None
        while time.monotonic() < deadline:
            line = process.stdout.readline()
            if not line:
                break
            match = re.match(r"^Open (http://127\.0\.0\.1:\d+/)#session=([A-Za-z0-9_-]+)$", line.strip())
            if match:
                return process, match.group(1) + "|" + match.group(2)
        process.kill()
        raise SystemExit("verify_install: aak studio printed no address: " + (process.stderr.read() if process.stderr else ""))


def _request(url: str, token: str | None = None, body: object | None = None) -> tuple[int, str, bytes]:
    data = json.dumps(body).encode("utf-8") if body is not None else None
    request = urllib.request.Request(url, data=data, method="POST" if data is not None else "GET")
    if token:
        request.add_header("Authorization", "Bearer " + token)
    if data is not None:
        request.add_header("Content-Type", "application/json")
    with urllib.request.urlopen(request, timeout=30) as response:
        return response.status, response.headers.get("Content-Type", ""), response.read()


def _repository(base: Path, name: str) -> Path:
    root = base / name
    shutil.copytree(REPOSITORY / "examples" / "dotnet-invalid", root)
    git = ["git", "-c", "user.name=t", "-c", "user.email=t@example.invalid"]
    for command in (["init", "-q"], ["add", "-A"], ["commit", "-q", "-m", "base"]):
        subprocess.run([*git, *command], cwd=root, check=True, capture_output=True)
    return root


def _wrong_version_wheel(studio_wheel: Path, base: Path) -> Path:
    """The same assets wheel with its package version changed, to prove a mismatch is refused."""
    version = studio_wheel.name.split("-")[1]
    target = base / studio_wheel.name.replace(f"-{version}-", "-0.0.1-")
    with zipfile.ZipFile(studio_wheel) as source, zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as copy:
        for item in source.infolist():
            content = source.read(item.filename)
            if item.filename.endswith("agentic_architecture_kit_studio/__init__.py"):
                content = re.sub(rb'__version__ = "[^"]+"', b'__version__ = "0.0.1"', content)
            elif item.filename.endswith("assets/aak-studio.json"):
                content = json.dumps({"name": "AAK Studio", "version": "0.0.1"}).encode("utf-8")
            copy.writestr(item, content)
    return target


def main() -> int:
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    wheels = Path(sys.argv[1]).resolve()
    kit = _wheel(wheels, "agentic_architecture_kit")
    studio = _wheel(wheels, "agentic_architecture_kit_studio")

    with tempfile.TemporaryDirectory(prefix="aak-install-") as directory:
        base = Path(directory)

        cli = Environment(base, "cli", [kit])
        root = _repository(base, "cli-repository")
        validated = cli.run("validate", "--root", str(root), "--format", "json", cwd=base)
        _check(validated.returncode == 1 and json.loads(validated.stdout)["summary"]["FAIL"] == 2, "CLI-only install validates without .NET")
        refused = cli.run("studio", "--root", str(root), cwd=base)
        _check(refused.returncode == 2 and 'agentic-architecture-kit[ui]' in refused.stderr, "CLI-only install explains how to add the assets")

        ui = Environment(base, "ui", [kit, studio])
        root = _repository(base, "ui-repository")
        expected = json.loads(ui.run("validate", "--root", str(root), "--format", "json", "--fail-on-review", cwd=base).stdout)
        process, address = ui.start_studio(root)
        url, token = address.split("|")
        try:
            status, content_type, body = _request(url)
            _check(status == 200 and content_type.startswith("text/html") and b"AAK Studio" in body, "the page is served from the installed assets")
            status, content_type, _ = _request(url + "browser/AakStudio.Browser.wasm")
            _check(status == 200 and content_type == "application/wasm", "WebAssembly is served as application/wasm")
            status, _, body = _request(url + "api/v1/validations", token, {})
            run_id = json.loads(body)["data"]["id"]
            for _ in range(600):
                _, _, body = _request(url + f"api/v1/validations/{run_id}", token)
                run = json.loads(body)["data"]
                if run["state"] != "running":
                    break
                time.sleep(0.1)
            _check(run["state"] == "succeeded" and run["report"]["summary"] == expected["summary"] and run["exitCode"] == 1,
                   "a validation through the installed bridge equals the installed CLI")
        finally:
            process.send_signal(signal.SIGTERM)
            output, _ = process.communicate(timeout=30)
        _check(process.returncode == 0 and "AAK Studio stopped." in output, "aak studio stops cleanly")

        mismatched = Environment(base, "mismatch", [kit, _wrong_version_wheel(studio, base)])
        refused = mismatched.run("studio", "--root", str(root), cwd=base)
        _check(refused.returncode == 2 and "0.0.1" in refused.stderr, "assets of another version are refused")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
