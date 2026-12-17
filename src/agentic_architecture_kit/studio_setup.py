"""Project setup from AAK Studio (ADR-008): preview `aak init` or `aak adopt` in a staging copy, then add new files only."""

from __future__ import annotations

import hashlib
import json
import os
import re
import shutil
import subprocess
import tempfile
from pathlib import Path
from typing import Any, Callable

from .studio_edits import EditError, digest, snapshot

MAX_FILE_BYTES = 512 * 1024
_CODEOWNER = re.compile(r"^@[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})(?:/[A-Za-z0-9._-]{1,100})?$")
_IDENTIFIER = re.compile(r"^[a-z0-9][a-z0-9-]{0,63}$")
_BRANCH = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._/-]{0,99}$")
_SKIPPED = (".git/", ".agentic/generated/", ".agentic/runtime/")
_IGNORED_COPY = shutil.ignore_patterns(".git", "node_modules", "bin", "obj", "__pycache__", ".venv", "venv")


def options(body: dict[str, Any]) -> dict[str, str]:
    """The checked arguments of a setup preview; nothing from the browser reaches the CLI unchecked."""
    allowed = {"mode", "codeowner", "authorityId", "authorityMode", "protectedBranch", "adapter", "ci"}
    if set(body) - allowed:
        raise EditError("invalid-request", "Send only mode, codeowner, authorityId, authorityMode, protectedBranch, adapter and ci.")
    values = {
        "mode": body.get("mode"),
        "codeowner": body.get("codeowner"),
        "authorityId": body.get("authorityId", "architecture-maintainers"),
        "authorityMode": body.get("authorityMode", "team"),
        "protectedBranch": body.get("protectedBranch", "main"),
        "adapter": body.get("adapter", "auto"),
        "ci": body.get("ci", "none"),
    }
    checks = {
        "mode": lambda v: v in ("init", "adopt"),
        "codeowner": lambda v: isinstance(v, str) and bool(_CODEOWNER.fullmatch(v)),
        "authorityId": lambda v: isinstance(v, str) and bool(_IDENTIFIER.fullmatch(v)),
        "authorityMode": lambda v: v in ("team", "solo-maintainer"),
        "protectedBranch": lambda v: isinstance(v, str) and bool(_BRANCH.fullmatch(v)) and ".." not in v,
        "adapter": lambda v: v in ("auto", "dotnet", "python"),
        "ci": lambda v: v in ("none", "github"),
    }
    for name, check in checks.items():
        if not check(values[name]):
            raise EditError("invalid-request", f"`{name}` is not valid.")
    if values["mode"] == "init" and values["ci"] != "none":
        raise EditError("invalid-request", "CI setup is part of adoption; choose `adopt` or no CI.")
    return values


def _git_head(root: Path) -> bool:
    return subprocess.run(["git", "rev-parse", "--verify", "--quiet", "HEAD"], cwd=root, capture_output=True, check=False).returncode == 0


def _stage(root: Path, target: Path) -> None:
    if (root / ".git").exists() and _git_head(root):
        snapshot(root, target)
    else:
        shutil.copytree(root, target, symlinks=True, ignore=_IGNORED_COPY)


def _files(root: Path) -> dict[str, bytes]:
    found: dict[str, bytes] = {}
    for path in root.rglob("*"):
        if path.is_file() and not path.is_symlink():
            relative = path.relative_to(root).as_posix()
            if not relative.startswith(_SKIPPED) and "/.git/" not in f"/{relative}":
                found[relative] = path.read_bytes()
    return found


def preview(root: Path, values: dict[str, str], run: Callable[[list[str]], subprocess.CompletedProcess[bytes]]) -> dict[str, Any]:
    with tempfile.TemporaryDirectory(prefix="aak-studio-setup-") as directory:
        staging = Path(directory) / "staging"
        _stage(root, staging)
        before = _files(staging)
        common = [
            "--root", str(staging), "--codeowner", values["codeowner"], "--authority-id", values["authorityId"],
            "--authority-mode", values["authorityMode"], "--protected-branch", values["protectedBranch"], "--adapter", values["adapter"],
        ]
        planned_run = run(["adopt", *common, "--ci", values["ci"], "--dry-run"])
        try:
            plan = json.loads(planned_run.stdout.decode("utf-8"))
        except (UnicodeDecodeError, ValueError):
            plan = {}
        arguments = [
            values["mode"], "--root", str(staging), "--codeowner", values["codeowner"], "--authority-id", values["authorityId"],
            "--authority-mode", values["authorityMode"], "--protected-branch", values["protectedBranch"], "--adapter", values["adapter"],
        ]
        if values["mode"] == "adopt":
            arguments += ["--ci", values["ci"], "--allow-dirty"]
        completed = run(arguments)
        try:
            report = json.loads(completed.stdout.decode("utf-8"))
        except (UnicodeDecodeError, ValueError):
            report = None
        error = completed.stderr.decode("utf-8", errors="replace").strip()[-4000:] or None
        after = _files(staging)
        created = sorted(path for path in after if path not in before)
        changed = sorted(path for path in before if path in after and before[path] != after[path])
        files = []
        for path in created:
            content = after[path]
            if len(content) > MAX_FILE_BYTES:
                raise EditError("file-too-large", f"`{path}` is larger than the preview limit.")
            files.append({"path": path, "size": len(content), "digest": digest(content), "content": content.decode("utf-8", errors="replace")})
        validation = None
        if completed.returncode != 2:
            checked = run(["validate", "--root", str(staging), "--format", "json"])
            if checked.returncode in (0, 1):
                result = json.loads(checked.stdout.decode("utf-8"))
                validation = {"exitCode": checked.returncode, "summary": result.get("summary")}
            else:
                validation = {"exitCode": checked.returncode, "summary": None, "error": checked.stderr.decode("utf-8", errors="replace").strip()[-4000:]}
    initialization = (report or {}).get("initialization", report or {})
    existing = sorted(set(plan.get("initialization", {}).get("existing", [])))
    actions = plan.get("requiredActions") or (report or {}).get("requiredActions") or (report or {}).get("next", [])
    return {
        "mode": values["mode"],
        "options": values,
        "exitCode": completed.returncode,
        "error": error if completed.returncode == 2 else None,
        "files": files,
        "preserved": [path for path in existing if path not in created],
        "changedExisting": changed,
        "requiredActions": actions,
        "policyProposal": initialization.get("policyProposal"),
        "validation": validation,
        "valid": completed.returncode != 2 and not changed and bool(files),
    }


# ------------------------------------------------------------------ apply


def journal_path(root: Path) -> Path:
    key = hashlib.sha256(str(root.resolve()).encode("utf-8")).hexdigest()[:16]
    return Path(tempfile.gettempdir()) / f"aak-studio-setup-{key}.json"


def incomplete(root: Path) -> list[str] | None:
    path = journal_path(root)
    try:
        return json.loads(path.read_text(encoding="utf-8")).get("created", [])
    except (OSError, ValueError):
        return None


def _create(source: Path, target: Path) -> None:
    os.link(source, target)


def _safe(root: Path, relative: str) -> Path:
    if relative.startswith(("/", "\\")) or any(part in ("", ".", "..", ".git") for part in relative.split("/")) or "\\" in relative:
        raise EditError("invalid-candidate", f"`{relative}` is not a safe repository path.")
    target = (root / relative).resolve() if (root / relative).exists() else (root / relative)
    if root.resolve() not in target.resolve().parents and target.resolve() != root.resolve():
        raise EditError("invalid-candidate", f"`{relative}` escapes the repository.")
    return root / relative


def apply(root: Path, files: list[dict[str, Any]]) -> dict[str, Any]:
    """Create each file that does not exist; keep any that does. On failure remove what this operation created."""
    root = root.resolve()
    journal = journal_path(root)
    created: list[str] = []
    directories: list[Path] = []
    preserved: list[str] = []

    def record() -> None:
        journal.write_text(json.dumps({"root": str(root), "created": created}), encoding="utf-8")

    record()
    try:
        for item in files:
            relative = item["path"]
            target = _safe(root, relative)
            content = item["content"].encode("utf-8")
            if target.exists() or target.is_symlink():
                preserved.append(relative)
                continue
            missing = []
            parent = target.parent
            while not parent.exists():
                missing.append(parent)
                parent = parent.parent
            for directory in reversed(missing):
                directory.mkdir()
                directories.append(directory)
            handle, temporary = tempfile.mkstemp(prefix=".aak-studio-setup-", dir=target.parent)
            try:
                with os.fdopen(handle, "wb") as stream:
                    stream.write(content)
                    stream.flush()
                    os.fsync(stream.fileno())
                try:
                    _create(Path(temporary), target)
                except FileExistsError:
                    preserved.append(relative)
                    continue
                created.append(relative)
                record()
            finally:
                if os.path.exists(temporary):
                    os.unlink(temporary)
    except Exception as failure:
        _rollback(root, files, created, directories)
        journal.unlink(missing_ok=True)
        message = failure.message if isinstance(failure, EditError) else str(failure)
        raise EditError("setup-failed", f"The setup could not be applied ({message}). Every file it created was removed.") from None
    journal.unlink(missing_ok=True)
    return {"created": created, "preserved": preserved}


def _rollback(root: Path, files: list[dict[str, Any]], created: list[str], directories: list[Path]) -> None:
    contents = {item["path"]: item["content"].encode("utf-8") for item in files}
    for relative in reversed(created):
        path = root / relative
        if path.is_file() and path.read_bytes() == contents.get(relative):
            path.unlink()
    for directory in reversed(directories):
        try:
            directory.rmdir()
        except OSError:
            pass
