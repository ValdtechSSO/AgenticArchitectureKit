"""Opt-in policy edits for `aak studio --allow-edits` (ADR-007).

A candidate changes only the bytes of one value in `project-policy.json`, is validated by the CLI in a temporary
snapshot of the worktree, and is written atomically after the person confirms it. Nothing is staged or committed.
"""

from __future__ import annotations

import difflib
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path
from typing import Any, Callable

POLICY = ".agentic/policies/architecture/project-policy.json"
_AREA = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$")
MAX_AREAS = 64


class EditError(Exception):
    def __init__(self, code: str, message: str) -> None:
        super().__init__(message)
        self.code = code
        self.message = message


def digest(content: bytes) -> str:
    return "sha256:" + hashlib.sha256(content).hexdigest()


# ------------------------------------------------------------------ JSON value spans


class _Scanner:
    """Finds the byte span of every JSON value by path, so one value can be replaced without touching the rest."""

    def __init__(self, text: str) -> None:
        self.text = text
        self.index = 0
        self.spans: dict[tuple[Any, ...], tuple[int, int]] = {}

    def scan(self) -> dict[tuple[Any, ...], tuple[int, int]]:
        self._value(())
        self._space()
        if self.index != len(self.text):
            raise ValueError("Unexpected content after the JSON document")
        return self.spans

    def _space(self) -> None:
        while self.index < len(self.text) and self.text[self.index] in " \t\r\n":
            self.index += 1

    def _value(self, path: tuple[Any, ...]) -> None:
        self._space()
        start = self.index
        character = self.text[self.index]
        if character == "{":
            self._object(path)
        elif character == "[":
            self._array(path)
        elif character == '"':
            self._string()
        else:
            match = re.compile(r"-?(0|[1-9]\d*)(\.\d+)?([eE][+-]?\d+)?|true|false|null").match(self.text, self.index)
            if not match:
                raise ValueError(f"Invalid JSON value at {self.index}")
            self.index = match.end()
        self.spans[path] = (start, self.index)

    def _string(self) -> str:
        start = self.index
        self.index += 1
        while self.text[self.index] != '"':
            self.index += 2 if self.text[self.index] == "\\" else 1
        self.index += 1
        return json.loads(self.text[start:self.index])

    def _object(self, path: tuple[Any, ...]) -> None:
        self.index += 1
        self._space()
        if self.text[self.index] == "}":
            self.index += 1
            return
        while True:
            self._space()
            key = self._string()
            self._space()
            self.index += 1  # ':'
            self._value(path + (key,))
            self._space()
            if self.text[self.index] == ",":
                self.index += 1
                continue
            self.index += 1  # '}'
            return

    def _array(self, path: tuple[Any, ...]) -> None:
        self.index += 1
        self._space()
        if self.text[self.index] == "]":
            self.index += 1
            return
        position = 0
        while True:
            self._value(path + (position,))
            position += 1
            self._space()
            if self.text[self.index] == ",":
                self.index += 1
                continue
            self.index += 1  # ']'
            return


def replace_feature_areas(text: str, module_id: str, areas: list[str]) -> str:
    """The policy text with one module's `featureAreas` replaced; every other byte is kept."""
    document = json.loads(text)
    spans = _Scanner(text).scan()
    modules = document.get("modules", [])
    position = next((index for index, item in enumerate(modules) if isinstance(item, dict) and item.get("id") == module_id), None)
    if position is None:
        raise EditError("unknown-module", f"Policy declares no module `{module_id}`.")
    module = modules[position]
    if "featureRoot" not in module:
        raise EditError("no-feature-root", f"Module `{module_id}` declares no featureRoot, so it has no feature areas to edit.")
    value = json.dumps(areas, ensure_ascii=False).replace('","', '", "')
    if "featureAreas" in module:
        start, end = spans[("modules", position, "featureAreas")]
        return text[:start] + value + text[end:]
    _, end = spans[("modules", position, "featureRoot")]
    return text[:end] + f', "featureAreas": {value}' + text[end:]


def validate_areas(areas: Any) -> list[str]:
    if not isinstance(areas, list) or len(areas) > MAX_AREAS or not all(isinstance(item, str) for item in areas):
        raise EditError("invalid-request", f"Send `featureAreas` as a list of at most {MAX_AREAS} names.")
    if len(set(areas)) != len(areas):
        raise EditError("invalid-request", "Feature area names must be unique.")
    for area in areas:
        if not _AREA.fullmatch(area):
            raise EditError("invalid-request", f"`{area}` is not a valid feature area name.")
    return list(areas)


# ------------------------------------------------------------------ isolated validation


def _git(root: Path, *arguments: str, check: bool = True) -> subprocess.CompletedProcess[bytes]:
    return subprocess.run(["git", *arguments], cwd=root, capture_output=True, check=check, timeout=300)


def snapshot(root: Path, target: Path) -> None:
    """A copy of the worktree as it is now: a shared clone at HEAD plus changed and untracked files, minus deletions."""
    head = _git(root, "rev-parse", "HEAD").stdout.decode().strip()
    _git(target.parent, "clone", "--quiet", "--shared", "--no-checkout", str(root), str(target))
    _git(target, "checkout", "--quiet", "--detach", head)
    changed = _git(root, "ls-files", "-z", "--modified", "--others", "--exclude-standard").stdout.decode().split("\0")
    deleted = set(_git(root, "ls-files", "-z", "--deleted").stdout.decode().split("\0"))
    for relative in filter(None, changed):
        source, destination = root / relative, target / relative
        if relative in deleted or not source.exists():
            if destination.exists() or destination.is_symlink():
                destination.unlink()
            continue
        destination.parent.mkdir(parents=True, exist_ok=True)
        if source.is_symlink():
            if destination.exists() or destination.is_symlink():
                destination.unlink()
            os.symlink(os.readlink(source), destination)
        else:
            shutil.copy2(source, destination)


def _validate(root: Path, base: str | None, run: Callable[[list[str]], subprocess.CompletedProcess[bytes]]) -> tuple[int, dict[str, Any] | None, str]:
    arguments = ["validate", "--root", str(root), "--format", "json"]
    if base:
        arguments += ["--base-ref", base]
    completed = run(arguments)
    if completed.returncode in (0, 1):
        return completed.returncode, json.loads(completed.stdout.decode("utf-8")), ""
    return completed.returncode, None, completed.stderr.decode("utf-8", errors="replace").strip()[-4000:]


def _key(result: dict[str, Any]) -> tuple[str, str, str]:
    return result["rule"], result["scope"], result["message"]


def compare(current: dict[str, Any] | None, candidate: dict[str, Any] | None) -> list[dict[str, Any]]:
    before = {_key(item): item["status"] for item in (current or {}).get("results", [])}
    after = {_key(item): item for item in (candidate or {}).get("results", [])}
    changes = []
    for key, item in after.items():
        if before.get(key) != item["status"]:
            changes.append({"rule": item["rule"], "scope": item["scope"], "message": item["message"], "before": before.get(key), "after": item["status"]})
    for key, status in before.items():
        if key not in after:
            changes.append({"rule": key[0], "scope": key[1], "message": key[2], "before": status, "after": None})
    return sorted(changes, key=lambda change: (change["rule"], change["scope"]))


def prepare(root: Path, module_id: str, areas: list[str], base: str | None,
            run: Callable[[list[str]], subprocess.CompletedProcess[bytes]]) -> dict[str, Any]:
    policy = root / POLICY
    original = policy.read_bytes()
    text = original.decode("utf-8")
    candidate = replace_feature_areas(text, module_id, areas)
    if candidate == text:
        raise EditError("no-change", "The feature areas are already exactly these.")
    diff = "".join(difflib.unified_diff(text.splitlines(True), candidate.splitlines(True), f"a/{POLICY}", f"b/{POLICY}"))
    with tempfile.TemporaryDirectory(prefix="aak-studio-edit-") as directory:
        copy = Path(directory) / "snapshot"
        snapshot(root, copy)
        current_code, current, current_error = _validate(copy, base, run)
        (copy / POLICY).write_text(candidate, encoding="utf-8")
        candidate_code, report, candidate_error = _validate(copy, base, run)
    changes = compare(current, report)
    new_failures = [change for change in changes if change["after"] == "FAIL"]
    decisions = [change for change in changes if change["after"] == "REVIEW_REQUIRED"]
    rejection = None
    if report is None:
        rejection = "The candidate policy is not a valid configuration: " + candidate_error
    elif new_failures:
        rejection = "The candidate adds failing findings: " + "; ".join(f"{c['rule']} {c['scope']}: {c['message']}" for c in new_failures)
    return {
        "module": module_id,
        "featureAreas": areas,
        "policy": POLICY,
        "originalDigest": digest(original),
        "candidateDigest": digest(candidate.encode("utf-8")),
        "base": base,
        "diff": diff,
        "currentExitCode": current_code,
        "currentError": current_error or None,
        "candidateExitCode": candidate_code,
        "changedFindings": changes,
        "requiredDecisions": decisions,
        "valid": rejection is None,
        "rejection": rejection,
        "_candidate": candidate,
    }


# ------------------------------------------------------------------ verified write


def _replace(source: Path, destination: Path) -> None:
    os.replace(source, destination)


def write_verified(path: Path, original: bytes, candidate: bytes) -> None:
    """Atomically replace `path` with `candidate` and read it back. On any failure the original bytes are restored."""
    directory = path.parent
    handle, temporary = tempfile.mkstemp(prefix=".aak-studio-", dir=directory)
    try:
        with os.fdopen(handle, "wb") as stream:
            stream.write(candidate)
            stream.flush()
            os.fsync(stream.fileno())
        os.chmod(temporary, path.stat().st_mode & 0o777)
        _replace(Path(temporary), path)
        if path.read_bytes() != candidate:
            raise EditError("write-failed", "The written policy does not match the candidate.")
    except Exception as failure:
        _restore(path, original)
        if isinstance(failure, EditError):
            raise EditError("write-failed", failure.message + " The original policy was restored.") from None
        raise EditError("write-failed", f"The policy could not be written ({failure}). The original policy was restored.") from None
    finally:
        if os.path.exists(temporary):
            os.unlink(temporary)


def _restore(path: Path, original: bytes) -> None:
    if path.exists() and path.read_bytes() == original:
        return
    handle, temporary = tempfile.mkstemp(prefix=".aak-studio-restore-", dir=path.parent)
    with os.fdopen(handle, "wb") as stream:
        stream.write(original)
        stream.flush()
        os.fsync(stream.fileno())
    os.replace(temporary, path)


def cli_runner(timeout: float) -> Callable[[list[str]], subprocess.CompletedProcess[bytes]]:
    from .studio_server import _child_environment, _package_parent

    def run(arguments: list[str]) -> subprocess.CompletedProcess[bytes]:
        return subprocess.run(
            [sys.executable, "-m", "agentic_architecture_kit.cli", *arguments],
            cwd=_package_parent(), stdin=subprocess.DEVNULL, capture_output=True, timeout=timeout, check=False,
            env=_child_environment(),
        )

    return run
