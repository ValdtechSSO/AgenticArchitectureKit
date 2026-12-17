"""Loopback bridge between AAK Studio in the browser and the installed CLI (ADR-004, ADR-005).

The bridge serves the prebuilt AAK Studio assets and a small versioned API for one repository bound at start-up. Every
validation runs the CLI as a fixed subprocess; the report it prints is returned unchanged. Nothing here evaluates a rule.
"""

from __future__ import annotations

import hmac
import json
import os
import re
import secrets
import subprocess
import sys
import tempfile
import threading
import time
from collections import OrderedDict
from dataclasses import dataclass, field
from http import HTTPStatus
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any
from urllib.parse import urlsplit

from . import __version__, governance, studio_edits, studio_setup
from .resources import read_json as read_bundled_json

API_VERSION = 1
API_PREFIX = "/api/v1"
MAX_REQUEST_BYTES = 4 * 1024
MAX_OUTPUT_BYTES = 64 * 1024 * 1024
MAX_ERROR_BYTES = 8 * 1024
DEFAULT_TIMEOUT_SECONDS = 300.0
EXPLAIN_TIMEOUT_SECONDS = 120.0
RETAINED_RUNS = 2
_BASE_REF = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._/@{}^~-]{0,199}$")
_RUN_ID = re.compile(r"^run-[0-9a-f]{16}$")
_RULE_ID = re.compile(r"^[A-Z]{3}[0-9]{3}$")
_TASK_ID = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$")

MIME_TYPES = {
    ".html": "text/html; charset=utf-8",
    ".mjs": "text/javascript; charset=utf-8",
    ".js": "text/javascript; charset=utf-8",
    ".mts": "text/plain; charset=utf-8",
    ".css": "text/css; charset=utf-8",
    ".wasm": "application/wasm",
    ".json": "application/json",
    ".svg": "image/svg+xml",
    ".png": "image/png",
    ".ico": "image/x-icon",
    ".txt": "text/plain; charset=utf-8",
}

# WebAssembly compilation needs 'wasm-unsafe-eval'; NetWasm loads parts of its runtime from same-origin blob URLs, and the
# Dnet components set inline style attributes.
CONTENT_SECURITY_POLICY = (
    "default-src 'self'; script-src 'self' 'wasm-unsafe-eval' blob:; style-src 'self' 'unsafe-inline'; "
    "img-src 'self' data: blob:; font-src 'self' data:; connect-src 'self' blob: data:; worker-src 'self' blob:; "
    "object-src 'none'; base-uri 'self'; form-action 'none'; frame-ancestors 'none'"
)

TERMINAL_STATES = frozenset({"succeeded", "configuration-error", "failed", "cancelled", "timeout"})


class StudioError(Exception):
    """A request the bridge refuses, with its HTTP status and a stable code for the page."""

    def __init__(self, status: HTTPStatus, code: str, message: str) -> None:
        super().__init__(message)
        self.status = status
        self.code = code
        self.message = message


def _utc_now() -> str:
    return time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())


def _package_parent() -> Path:
    return Path(__file__).resolve().parent.parent


def _bounded_text(data: bytes, limit: int = MAX_ERROR_BYTES) -> str:
    text = data.decode("utf-8", errors="replace").strip()
    return text if len(text) <= limit else "…" + text[-limit:]


def _git(root: Path, *arguments: str) -> str | None:
    try:
        completed = subprocess.run(
            ["git", *arguments], cwd=root, capture_output=True, text=True, timeout=30, check=False,
        )
    except (OSError, subprocess.TimeoutExpired):
        return None
    return completed.stdout.strip() if completed.returncode == 0 else None


@dataclass
class ValidationRun:
    id: str
    strict: bool
    base_ref: str | None
    base_revision: str | None
    started_at: str
    state: str = "running"
    completed_at: str | None = None
    exit_code: int | None = None
    report: Any = None
    error: str | None = None
    process: subprocess.Popen | None = field(default=None, repr=False)
    cancel_requested: bool = False

    def describe(self) -> dict[str, Any]:
        return {
            "id": self.id,
            "state": self.state,
            "strict": self.strict,
            "baseRef": self.base_ref,
            "baseRevision": self.base_revision,
            "startedAt": self.started_at,
            "completedAt": self.completed_at,
            "exitCode": self.exit_code,
            "report": self.report,
            "error": self.error,
        }


class StudioSession:
    """One repository, one secret, at most one active validation, and the last completed results."""

    def __init__(self, root: Path, assets: Path, timeout: float = DEFAULT_TIMEOUT_SECONDS, allow_edits: bool = False) -> None:
        self.root = root.resolve()
        self.allow_edits = allow_edits
        self._candidates: "OrderedDict[str, dict[str, Any]]" = OrderedDict()
        self.assets = assets.resolve()
        self.timeout = timeout
        self.secret = secrets.token_urlsafe(32)
        self._lock = threading.Lock()
        self._runs: "OrderedDict[str, ValidationRun]" = OrderedDict()
        self._active: ValidationRun | None = None
        self._rule_ids = frozenset(item["id"] for item in read_bundled_json("data/rules.json")["rules"])
        self._view_paths: frozenset[str] = frozenset()
        self._tasks: dict[str, str] = {}
        self._governance: dict[str, Any] | None = None

    # ------------------------------------------------------------------ session

    def describe(self) -> dict[str, Any]:
        policy = self.root / ".agentic/policies/architecture/project-policy.json"
        project = None
        try:
            project = json.loads(policy.read_text(encoding="utf-8")).get("project")
        except (OSError, ValueError, AttributeError):
            project = None
        revision = _git(self.root, "rev-parse", "HEAD")
        status = _git(self.root, "status", "--porcelain", "--untracked-files=normal")
        with self._lock:
            last = next((run for run in reversed(self._runs.values()) if run.state == "succeeded"), None)
            active = self._active.id if self._active else None
        observation = last.report.get("observation") if last and isinstance(last.report, dict) else None
        policy_digest = None
        try:
            from .validate_cli import _canonical_digest

            policy_digest = _canonical_digest(json.loads(policy.read_text(encoding="utf-8")))
        except (OSError, ValueError):
            policy_digest = None
        return {
            "project": project,
            "configured": policy.is_file(),
            "editsEnabled": self.allow_edits,
            "setupRecommendation": "adopt" if (self.root / ".git").exists() else "init",
            "incompleteSetup": studio_setup.incomplete(self.root),
            "policyAuthorities": self._authorities() if self.allow_edits else [],
            "inputs": {
                "repositoryRevision": (revision + "+dirty" if status else revision) if revision else None,
                "policyDigest": policy_digest,
            },
            "repositoryName": self.root.name,
            "repositoryRevision": revision,
            "worktreeDirty": bool(status) if status is not None else None,
            "kitVersion": __version__,
            "operations": [
                "GET /session", "POST /validations", "GET /validations/{id}", "DELETE /validations/{id}", "GET /rules/{rule}",
                "GET /architecture", "POST /impact", "GET /tasks", "GET /tasks/{id}",
                "GET /governance", "POST /governance/review-template", "POST /governance/waiver-draft", "POST /setup/preview",
            ] + (["POST /edits/feature-areas", "POST /edits/{id}/apply", "POST /setup/{id}/apply"] if self.allow_edits else []),
            "observation": observation,
            "activeValidation": active,
        }

    # -------------------------------------------------------------- validations

    def start_validation(self, strict: bool, base_ref: str | None) -> ValidationRun:
        base_revision = self._resolve_base(base_ref) if base_ref else None
        with self._lock:
            if self._active is not None:
                raise StudioError(HTTPStatus.CONFLICT, "validation-active", "A validation is already running in this session.")
            run = ValidationRun(
                id="run-" + secrets.token_hex(8),
                strict=strict,
                base_ref=base_ref,
                base_revision=base_revision,
                started_at=_utc_now(),
            )
            self._active = run
            self._runs[run.id] = run
        threading.Thread(target=self._execute, args=(run,), name=run.id, daemon=True).start()
        return run

    def get(self, run_id: str) -> ValidationRun:
        if not _RUN_ID.fullmatch(run_id):
            raise StudioError(HTTPStatus.NOT_FOUND, "unknown-validation", "No validation with this id exists in this session.")
        with self._lock:
            run = self._runs.get(run_id)
        if run is None:
            raise StudioError(HTTPStatus.NOT_FOUND, "unknown-validation", "No validation with this id exists in this session.")
        return run

    def cancel(self, run_id: str) -> ValidationRun:
        run = self.get(run_id)
        with self._lock:
            if run.state != "running":
                return run
            run.cancel_requested = True
            process = run.process
        if process is not None:
            _stop(process)
        return run

    def shutdown(self) -> None:
        with self._lock:
            active = self._active
        if active is not None:
            self.cancel(active.id)

    def _resolve_base(self, base_ref: str) -> str:
        if not _BASE_REF.fullmatch(base_ref) or ".." in base_ref:
            raise StudioError(HTTPStatus.BAD_REQUEST, "invalid-base-ref", "The Git base is not a valid revision name.")
        revision = _git(self.root, "rev-parse", "--verify", "--quiet", "--end-of-options", base_ref + "^{commit}")
        if not revision or not re.fullmatch(r"[0-9a-f]{40}([0-9a-f]{24})?", revision):
            raise StudioError(HTTPStatus.BAD_REQUEST, "unknown-base-ref", "The Git base does not name a commit in this repository.")
        return revision

    def _command(self, run: ValidationRun) -> list[str]:
        command = [sys.executable, "-m", "agentic_architecture_kit.cli", "validate", "--root", str(self.root), "--format", "json"]
        if run.strict:
            command.append("--fail-on-review")
        if run.base_revision:
            command.extend(["--base-ref", run.base_revision])
        return command

    def _execute(self, run: ValidationRun) -> None:
        state, exit_code, report, error = "failed", None, None, None
        try:
            with tempfile.TemporaryFile() as stdout, tempfile.TemporaryFile() as stderr:
                process = subprocess.Popen(
                    self._command(run), cwd=_package_parent(), stdin=subprocess.DEVNULL, stdout=stdout, stderr=stderr,
                    env=_child_environment(),
                )
                with self._lock:
                    run.process = process
                    cancelled_early = run.cancel_requested
                if cancelled_early:
                    _stop(process)
                try:
                    exit_code = process.wait(timeout=self.timeout)
                except subprocess.TimeoutExpired:
                    _stop(process)
                    exit_code = None
                    state, error = "timeout", f"The validation did not finish within {int(self.timeout)} seconds."
                if run.cancel_requested:
                    state, exit_code, error = "cancelled", None, None
                elif exit_code is not None:
                    stdout.seek(0, os.SEEK_END)
                    size = stdout.tell()
                    stdout.seek(0)
                    stderr.seek(0)
                    if exit_code in (0, 1):
                        if size > MAX_OUTPUT_BYTES:
                            error = "The validation report exceeds the bridge's output limit."
                        else:
                            try:
                                report = json.loads(stdout.read().decode("utf-8"))
                                state = "succeeded"
                            except (UnicodeDecodeError, ValueError):
                                error = "The CLI did not print a JSON report."
                    elif exit_code == 2:
                        state, error = "configuration-error", _bounded_text(stderr.read()) or "The repository configuration is invalid."
                    else:
                        error = f"The CLI exited with code {exit_code}: " + _bounded_text(stderr.read())
        except OSError as failure:
            error = f"The CLI could not be started: {failure}"
        with self._lock:
            run.state = state
            run.exit_code = exit_code if state in ("succeeded", "configuration-error", "failed") else None
            run.report = report
            run.error = error
            run.completed_at = _utc_now()
            run.process = None
            if self._active is run:
                self._active = None
            completed = [key for key, value in self._runs.items() if value.state in TERMINAL_STATES]
            for key in completed[:-RETAINED_RUNS]:
                del self._runs[key]

    # -------------------------------------------------------------------- rules

    def explain(self, rule: str) -> Any:
        if not _RULE_ID.fullmatch(rule) or rule not in self._rule_ids:
            raise StudioError(HTTPStatus.NOT_FOUND, "unknown-rule", "This rule is not in the installed AAK catalog.")
        return self._run_cli(["explain", rule, "--root", str(self.root), "--format", "json"], "rule explanation")

    def architecture(self) -> Any:
        view = self._run_cli(["context", "--root", str(self.root), "architecture"], "architecture view")
        paths: set[str] = set()
        if isinstance(view, dict):
            declared = view.get("declared", {})
            observed = view.get("observed", {})
            paths.update(item.get("root", "") for item in declared.get("modules", []) + declared.get("hosts", []))
            paths.update(item.get("path", "") for item in declared.get("projects", []) + observed.get("projects", []))
            paths.update(item.get("sourcePath") or "" for item in observed.get("edges", []))
        with self._lock:
            self._view_paths = frozenset(path for path in paths if isinstance(path, str) and path)
        return view

    def impact(self, path: str) -> Any:
        with self._lock:
            allowed = path in self._view_paths
        if not allowed:
            raise StudioError(HTTPStatus.BAD_REQUEST, "path-not-in-view", "Ask for the impact of a path shown in the current architecture view.")
        return self._run_cli(["context", "--root", str(self.root), "impact", "--", path], "impact")

    # -------------------------------------------------------------- edits (ADR-007)

    def _authorities(self) -> list[str]:
        path = self.root / ".agentic/policies/architecture/authorities.json"
        try:
            document = json.loads(path.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            return []
        principals: list[str] = []
        for authority in document.get("authorities", []) if isinstance(document, dict) else []:
            for principal in authority.get("principals", []) if isinstance(authority, dict) else []:
                if isinstance(principal, str) and principal not in principals:
                    principals.append(principal)
        return principals

    def _require_edits(self) -> None:
        if not self.allow_edits:
            raise StudioError(HTTPStatus.NOT_FOUND, "edits-disabled", "Editing is off. Start `aak studio --allow-edits` to enable it for a session.")

    def prepare_feature_areas(self, module_id: str, areas: Any, base_ref: str | None) -> dict[str, Any]:
        self._require_edits()
        try:
            names = studio_edits.validate_areas(areas)
            base = self._resolve_base(base_ref) if base_ref else _git(self.root, "rev-parse", "HEAD")
            prepared = studio_edits.prepare(self.root, module_id, names, base, studio_edits.cli_runner(self.timeout))
        except studio_edits.EditError as error:
            raise StudioError(HTTPStatus.BAD_REQUEST, error.code, error.message) from None
        except (OSError, ValueError, subprocess.SubprocessError) as error:
            raise StudioError(HTTPStatus.UNPROCESSABLE_ENTITY, "prepare-failed", f"The candidate could not be prepared: {error}") from None
        candidate_id = "edit-" + secrets.token_hex(8)
        with self._lock:
            self._candidates[candidate_id] = prepared
            while len(self._candidates) > 4:
                self._candidates.popitem(last=False)
        return {"id": candidate_id, **{key: value for key, value in prepared.items() if not key.startswith("_")}}

    def apply(self, candidate_id: str, confirmed: Any, original_digest: Any) -> dict[str, Any]:
        self._require_edits()
        with self._lock:
            prepared = self._candidates.get(candidate_id)
        if prepared is None or not candidate_id.startswith("edit-"):
            raise StudioError(HTTPStatus.NOT_FOUND, "unknown-candidate", "No prepared change with this id exists in this session.")
        if confirmed is not True:
            raise StudioError(HTTPStatus.BAD_REQUEST, "confirmation-required", "Confirm the change explicitly before it is written.")
        if not prepared["valid"]:
            raise StudioError(HTTPStatus.CONFLICT, "candidate-rejected", "This change was rejected and cannot be written: " + (prepared["rejection"] or ""))
        if original_digest != prepared["originalDigest"]:
            raise StudioError(HTTPStatus.BAD_REQUEST, "digest-mismatch", "The confirmation does not match the prepared change.")
        path = self.root / studio_edits.POLICY
        with self._lock:
            current = path.read_bytes()
            if studio_edits.digest(current) != prepared["originalDigest"]:
                self._candidates.pop(candidate_id, None)
                raise StudioError(HTTPStatus.CONFLICT, "concurrent-edit", "The policy changed after this change was prepared. Prepare it again from the current policy.")
            try:
                studio_edits.write_verified(path, current, prepared["_candidate"].encode("utf-8"))
            except studio_edits.EditError as error:
                raise StudioError(HTTPStatus.INTERNAL_SERVER_ERROR, error.code, error.message) from None
            self._candidates.pop(candidate_id, None)
        code, report, error = studio_edits._validate(self.root, prepared["base"], studio_edits.cli_runner(self.timeout))
        return {
            "written": True,
            "policy": studio_edits.POLICY,
            "writtenDigest": prepared["candidateDigest"],
            "revalidation": {"exitCode": code, "summary": report.get("summary") if report else None, "error": error or None},
            "committed": False,
        }

    # ------------------------------------------------------------ setup (P8)

    def setup_preview(self, body: dict[str, Any]) -> dict[str, Any]:
        try:
            values = studio_setup.options(body)
            prepared = studio_setup.preview(self.root, values, studio_edits.cli_runner(self.timeout))
        except studio_edits.EditError as error:
            raise StudioError(HTTPStatus.BAD_REQUEST, error.code, error.message) from None
        except (OSError, ValueError, subprocess.SubprocessError) as error:
            raise StudioError(HTTPStatus.UNPROCESSABLE_ENTITY, "preview-failed", f"The setup could not be previewed: {error}") from None
        setup_id = "setup-" + secrets.token_hex(8)
        with self._lock:
            self._candidates[setup_id] = prepared
            while len(self._candidates) > 4:
                self._candidates.popitem(last=False)
        return {"id": setup_id, "editsEnabled": self.allow_edits, **prepared}

    def setup_apply(self, setup_id: str, confirmed: Any) -> dict[str, Any]:
        self._require_edits()
        with self._lock:
            prepared = self._candidates.get(setup_id)
        if prepared is None or not setup_id.startswith("setup-"):
            raise StudioError(HTTPStatus.NOT_FOUND, "unknown-candidate", "No prepared setup with this id exists in this session.")
        if confirmed is not True:
            raise StudioError(HTTPStatus.BAD_REQUEST, "confirmation-required", "Confirm the files explicitly before they are created.")
        if not prepared["valid"]:
            raise StudioError(HTTPStatus.CONFLICT, "candidate-rejected", "This setup preview failed and cannot be applied.")
        with self._lock:
            try:
                result = studio_setup.apply(self.root, prepared["files"])
            except studio_edits.EditError as error:
                raise StudioError(HTTPStatus.INTERNAL_SERVER_ERROR, error.code, error.message) from None
            self._candidates.pop(setup_id, None)
        code, report, error = studio_edits._validate(self.root, None, studio_edits.cli_runner(self.timeout))
        return {**result, "validation": {"exitCode": code, "summary": report.get("summary") if report else None, "error": error or None}, "committed": False}

    # -------------------------------------------------------- governance (P7)

    def _records(self, name: str, key: str) -> list[Any]:
        path = self.root / ".agentic/policies/architecture" / name
        try:
            document = json.loads(path.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            return []
        value = document.get(key, []) if isinstance(document, dict) else []
        return value if isinstance(value, list) else []

    def governance(self) -> dict[str, Any]:
        """Reviews, waivers and authorities as declared, with a fresh validation that states how the engine applies them."""
        report = self._run_cli(["validate", "--root", str(self.root), "--format", "json"], "validation", accept=(0, 1))
        try:
            authorities = json.loads((self.root / ".agentic/policies/architecture/authorities.json").read_text(encoding="utf-8"))
        except (OSError, ValueError):
            authorities = None
        snapshot = {
            "report": report,
            "reviews": self._records("reviews.json", "reviews"),
            "waivers": self._records("waivers.json", "waivers"),
            "authorities": authorities,
            "files": {
                "reviews": ".agentic/policies/architecture/reviews.json",
                "waivers": ".agentic/policies/architecture/waivers.json",
            },
        }
        with self._lock:
            self._governance = snapshot
        return snapshot

    def _current_governance(self) -> dict[str, Any]:
        with self._lock:
            snapshot = self._governance
        if snapshot is None:
            raise StudioError(HTTPStatus.CONFLICT, "governance-not-loaded", "Load the governance view before preparing a draft.")
        return snapshot

    def review_template(self, fingerprints: Any) -> dict[str, Any]:
        if not isinstance(fingerprints, list) or not fingerprints or not all(isinstance(item, str) for item in fingerprints):
            raise StudioError(HTTPStatus.BAD_REQUEST, "invalid-request", "Send the `fingerprints` of the pending findings to review.")
        snapshot = self._current_governance()
        report = snapshot["report"]
        if not isinstance(snapshot["authorities"], dict) or "enforcement" not in snapshot["authorities"]:
            raise StudioError(HTTPStatus.UNPROCESSABLE_ENTITY, "no-authority", "The repository declares no review authority.")
        selected = [item for item in report.get("results", []) if item.get("reviewFingerprint") in set(fingerprints)]
        missing = set(fingerprints) - {item.get("reviewFingerprint") for item in selected}
        if missing:
            raise StudioError(HTTPStatus.BAD_REQUEST, "unknown-fingerprint", "A fingerprint does not match a pending finding of the loaded validation.")
        entries = governance.review_template(selected, snapshot["authorities"], report.get("repositoryRevision", ""))
        return {"file": snapshot["files"]["reviews"], "reviews": entries}

    def waiver_draft(self, rule: Any, scope: Any) -> dict[str, Any]:
        if not isinstance(rule, str) or not isinstance(scope, str):
            raise StudioError(HTTPStatus.BAD_REQUEST, "invalid-request", "Send the `rule` and `scope` of a failing finding.")
        snapshot = self._current_governance()
        finding = next((item for item in snapshot["report"].get("results", [])
                        if item.get("rule") == rule and item.get("scope") == scope and item.get("status") == "FAIL"), None)
        if finding is None:
            raise StudioError(HTTPStatus.BAD_REQUEST, "not-waivable", "No failing finding with this rule and scope exists in the loaded validation.")
        try:
            draft = governance.waiver_draft(finding, (item.get("id", "") for item in snapshot["waivers"] if isinstance(item, dict)))
        except ValueError as error:
            raise StudioError(HTTPStatus.BAD_REQUEST, "not-waivable", str(error)) from None
        return {"file": snapshot["files"]["waivers"], "waiver": draft, "placeholder": governance.WAIVER_DECISION_PLACEHOLDER}

    def tasks(self) -> Any:
        listing = self._run_cli(["checkpoint", "list", "--root", str(self.root)], "task list")
        known: dict[str, str] = {}
        for item in listing.get("tasks", []) if isinstance(listing, dict) else []:
            if isinstance(item, dict) and isinstance(item.get("taskId"), str):
                plan = item.get("plan") or {}
                known[item["taskId"]] = plan.get("path", "") if isinstance(plan, dict) else ""
        with self._lock:
            self._tasks = known
        return listing

    def task(self, task_id: str) -> Any:
        """History, verification and status of a listed task. Reading never runs `resume`, so no receipt is written."""
        with self._lock:
            known = dict(self._tasks)
        if task_id not in known:
            known = self._known_tasks()
        if task_id not in known:
            raise StudioError(HTTPStatus.NOT_FOUND, "unknown-task", "No task with this id has checkpoints in this repository.")
        history = self._run_cli(["checkpoint", "history", "--root", str(self.root), "--task-id", task_id], "task history")
        plan = history.get("plan") if isinstance(history, dict) else None
        plan_path = plan.get("path") if isinstance(plan, dict) else None
        verification = None
        plan_error = None
        if isinstance(plan_path, str) and plan_path:
            try:
                verification = self._run_cli(
                    ["checkpoint", "verify", "--root", str(self.root), "--task-id", task_id, "--plan", plan_path, "--format", "json"],
                    "task verification", accept=(0, 1),
                )
            except StudioError as error:
                if error.code != "configuration-error":
                    raise
                plan_error = error.message
        return {"taskId": task_id, "history": history, "verification": verification, "planError": plan_error}

    def _known_tasks(self) -> dict[str, str]:
        self.tasks()
        with self._lock:
            return dict(self._tasks)

    def _run_cli(self, arguments: list[str], what: str, accept: tuple[int, ...] = (0,)) -> Any:
        try:
            completed = subprocess.run(
                [sys.executable, "-m", "agentic_architecture_kit.cli", *arguments],
                cwd=_package_parent(), stdin=subprocess.DEVNULL, capture_output=True, timeout=EXPLAIN_TIMEOUT_SECONDS,
                check=False, env=_child_environment(),
            )
        except subprocess.TimeoutExpired:
            raise StudioError(HTTPStatus.GATEWAY_TIMEOUT, "timeout", f"The {what} did not finish in time.") from None
        if completed.returncode == 2:
            raise StudioError(HTTPStatus.UNPROCESSABLE_ENTITY, "configuration-error", _bounded_text(completed.stderr) or "The repository configuration is invalid.")
        if completed.returncode not in accept:
            raise StudioError(HTTPStatus.BAD_GATEWAY, "cli-failed", f"The {what} failed: " + _bounded_text(completed.stderr))
        if len(completed.stdout) > MAX_OUTPUT_BYTES:
            raise StudioError(HTTPStatus.BAD_GATEWAY, "output-too-large", f"The {what} exceeds the bridge's output limit.")
        try:
            return json.loads(completed.stdout.decode("utf-8"))
        except (UnicodeDecodeError, ValueError):
            raise StudioError(HTTPStatus.BAD_GATEWAY, "invalid-output", f"The CLI did not print a JSON {what}.") from None


def _child_environment() -> dict[str, str]:
    environment = dict(os.environ)
    package_parent = str(_package_parent())
    existing = environment.get("PYTHONPATH")
    environment["PYTHONPATH"] = package_parent if not existing else package_parent + os.pathsep + existing
    return environment


def _stop(process: subprocess.Popen) -> None:
    if process.poll() is not None:
        return
    process.terminate()
    try:
        process.wait(timeout=5)
    except subprocess.TimeoutExpired:
        process.kill()


class StudioServer(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = False

    def __init__(self, address: tuple[str, int], session: StudioSession) -> None:
        super().__init__(address, StudioRequestHandler)
        self.session = session
        port = self.server_address[1]
        self.hosts = frozenset({f"127.0.0.1:{port}", f"localhost:{port}"})
        self.origins = frozenset({f"http://127.0.0.1:{port}", f"http://localhost:{port}"})

    @property
    def url(self) -> str:
        return f"http://127.0.0.1:{self.server_address[1]}/"


class StudioRequestHandler(BaseHTTPRequestHandler):
    server: StudioServer
    server_version = "aak-studio"
    sys_version = ""
    protocol_version = "HTTP/1.1"

    # Requests are not logged: paths are harmless, but nothing the browser sends is echoed to the terminal.
    def log_message(self, format: str, *args: Any) -> None:  # noqa: A002
        return

    def do_GET(self) -> None:  # noqa: N802
        self._dispatch("GET")

    def do_HEAD(self) -> None:  # noqa: N802
        self._dispatch("HEAD")

    def do_POST(self) -> None:  # noqa: N802
        self._dispatch("POST")

    def do_DELETE(self) -> None:  # noqa: N802
        self._dispatch("DELETE")

    def do_PUT(self) -> None:  # noqa: N802
        self._dispatch("PUT")

    def do_PATCH(self) -> None:  # noqa: N802
        self._dispatch("PATCH")

    def do_OPTIONS(self) -> None:  # noqa: N802
        self._dispatch("OPTIONS")

    def _dispatch(self, method: str) -> None:
        try:
            self._check_host_and_origin()
            path = urlsplit(self.path).path
            if path == API_PREFIX or path.startswith(API_PREFIX + "/"):
                self._api(method, path[len(API_PREFIX):] or "/")
            elif method in ("GET", "HEAD"):
                self._static(path, head=method == "HEAD")
            else:
                raise StudioError(HTTPStatus.METHOD_NOT_ALLOWED, "method-not-allowed", "Only GET is allowed for assets.")
        except StudioError as error:
            self._json(error.status, {"apiVersion": API_VERSION, "error": {"code": error.code, "message": error.message}})
        except Exception:  # noqa: BLE001 - a bridge failure must not echo internals to the page.
            self._json(HTTPStatus.INTERNAL_SERVER_ERROR, {"apiVersion": API_VERSION, "error": {"code": "internal-error", "message": "The bridge failed to handle the request."}})

    def _check_host_and_origin(self) -> None:
        if self.headers.get("Host") not in self.server.hosts:
            raise StudioError(HTTPStatus.MISDIRECTED_REQUEST, "invalid-host", "This server answers only on its loopback address.")
        origin = self.headers.get("Origin")
        if origin is not None and origin not in self.server.origins:
            raise StudioError(HTTPStatus.FORBIDDEN, "cross-origin", "Cross-origin requests are refused.")
        fetch_site = self.headers.get("Sec-Fetch-Site")
        if fetch_site is not None and fetch_site not in ("same-origin", "none"):
            raise StudioError(HTTPStatus.FORBIDDEN, "cross-origin", "Cross-origin requests are refused.")

    # ---------------------------------------------------------------------- API

    def _api(self, method: str, path: str) -> None:
        authorization = self.headers.get("Authorization", "")
        expected = "Bearer " + self.server.session.secret
        if not hmac.compare_digest(authorization.encode("utf-8"), expected.encode("utf-8")):
            raise StudioError(HTTPStatus.UNAUTHORIZED, "unauthorized", "Open AAK Studio from the address `aak studio` printed.")
        session = self.server.session
        parts = [part for part in path.split("/") if part]
        if parts == ["session"] and method == "GET":
            self._data(HTTPStatus.OK, session.describe())
        elif parts == ["validations"] and method == "POST":
            body = self._body()
            strict = body.get("strict", True)
            base_ref = body.get("baseRef")
            if not isinstance(strict, bool) or (base_ref is not None and not isinstance(base_ref, str)) or set(body) - {"strict", "baseRef"}:
                raise StudioError(HTTPStatus.BAD_REQUEST, "invalid-request", "Send only `strict` (boolean) and an optional `baseRef` (string).")
            run = session.start_validation(strict, base_ref.strip() or None if isinstance(base_ref, str) else None)
            self._data(HTTPStatus.ACCEPTED, run.describe())
        elif len(parts) == 2 and parts[0] == "validations" and method == "GET":
            self._data(HTTPStatus.OK, session.get(parts[1]).describe())
        elif len(parts) == 2 and parts[0] == "validations" and method == "DELETE":
            self._data(HTTPStatus.OK, session.cancel(parts[1]).describe())
        elif len(parts) == 2 and parts[0] == "rules" and method == "GET":
            self._data(HTTPStatus.OK, session.explain(parts[1]))
        elif parts == ["setup", "preview"] and method == "POST":
            self._data(HTTPStatus.OK, session.setup_preview(self._body()))
        elif len(parts) == 3 and parts[0] == "setup" and parts[2] == "apply" and method == "POST":
            session._require_edits()
            body = self._body()
            if set(body) - {"confirm"}:
                raise StudioError(HTTPStatus.BAD_REQUEST, "invalid-request", "Send only `confirm`.")
            self._data(HTTPStatus.OK, session.setup_apply(parts[1], body.get("confirm")))
        elif parts == ["governance"] and method == "GET":
            self._data(HTTPStatus.OK, session.governance())
        elif parts == ["governance", "review-template"] and method == "POST":
            body = self._body()
            if set(body) - {"fingerprints"}:
                raise StudioError(HTTPStatus.BAD_REQUEST, "invalid-request", "Send only `fingerprints`.")
            self._data(HTTPStatus.OK, session.review_template(body.get("fingerprints")))
        elif parts == ["governance", "waiver-draft"] and method == "POST":
            body = self._body()
            if set(body) - {"rule", "scope"}:
                raise StudioError(HTTPStatus.BAD_REQUEST, "invalid-request", "Send only `rule` and `scope`.")
            self._data(HTTPStatus.OK, session.waiver_draft(body.get("rule"), body.get("scope")))
        elif parts == ["tasks"] and method == "GET":
            self._data(HTTPStatus.OK, session.tasks())
        elif len(parts) == 2 and parts[0] == "tasks" and method == "GET":
            if not _TASK_ID.fullmatch(parts[1]):
                raise StudioError(HTTPStatus.NOT_FOUND, "unknown-task", "No task with this id has checkpoints in this repository.")
            self._data(HTTPStatus.OK, session.task(parts[1]))
        elif parts == ["edits", "feature-areas"] and method == "POST":
            session._require_edits()
            body = self._body()
            module = body.get("module")
            base_ref = body.get("baseRef")
            if not isinstance(module, str) or not module or set(body) - {"module", "featureAreas", "baseRef"} \
                    or (base_ref is not None and not isinstance(base_ref, str)):
                raise StudioError(HTTPStatus.BAD_REQUEST, "invalid-request", "Send `module`, `featureAreas` and an optional `baseRef`.")
            self._data(HTTPStatus.OK, session.prepare_feature_areas(module, body.get("featureAreas"), (base_ref or "").strip() or None))
        elif len(parts) == 3 and parts[0] == "edits" and parts[2] == "apply" and method == "POST":
            session._require_edits()
            body = self._body()
            if set(body) - {"confirm", "originalDigest"}:
                raise StudioError(HTTPStatus.BAD_REQUEST, "invalid-request", "Send only `confirm` and `originalDigest`.")
            self._data(HTTPStatus.OK, session.apply(parts[1], body.get("confirm"), body.get("originalDigest")))
        elif parts == ["architecture"] and method == "GET":
            self._data(HTTPStatus.OK, session.architecture())
        elif parts == ["impact"] and method == "POST":
            body = self._body()
            path = body.get("path")
            if not isinstance(path, str) or set(body) - {"path"} or not path or len(path) > 1024 or path.startswith(("/", "-")) or "\\" in path \
                    or any(part in ("", ".", "..") for part in path.split("/")):
                raise StudioError(HTTPStatus.BAD_REQUEST, "invalid-request", "Send only `path`, a repository-relative path from the current view.")
            self._data(HTTPStatus.OK, session.impact(path))
        else:
            raise StudioError(HTTPStatus.NOT_FOUND, "unknown-operation", "This operation is not part of the AAK Studio API v1.")

    def _body(self) -> dict[str, Any]:
        if self.headers.get("Content-Type", "").split(";")[0].strip() != "application/json":
            raise StudioError(HTTPStatus.UNSUPPORTED_MEDIA_TYPE, "invalid-request", "Send the request body as application/json.")
        try:
            length = int(self.headers.get("Content-Length", "0"))
        except ValueError:
            length = -1
        if length < 0 or length > MAX_REQUEST_BYTES:
            raise StudioError(HTTPStatus.REQUEST_ENTITY_TOO_LARGE, "request-too-large", "The request body is too large.")
        try:
            value = json.loads(self.rfile.read(length).decode("utf-8") or "{}")
        except (UnicodeDecodeError, ValueError):
            raise StudioError(HTTPStatus.BAD_REQUEST, "invalid-request", "The request body is not valid JSON.") from None
        if not isinstance(value, dict):
            raise StudioError(HTTPStatus.BAD_REQUEST, "invalid-request", "The request body must be a JSON object.")
        return value

    def _data(self, status: HTTPStatus, data: Any) -> None:
        self._json(status, {"apiVersion": API_VERSION, "data": data})

    def _json(self, status: HTTPStatus, value: Any) -> None:
        payload = json.dumps(value, ensure_ascii=False).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(payload)))
        self.send_header("Cache-Control", "no-store")
        self._security_headers()
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(payload)

    # ------------------------------------------------------------------- assets

    def _static(self, path: str, head: bool) -> None:
        relative = path.lstrip("/") or "index.html"
        assets = self.server.session.assets
        candidate = assets / relative
        not_found = StudioError(HTTPStatus.NOT_FOUND, "not-found", "No such asset.")
        if "\\" in relative or any(part in ("", ".", "..") for part in relative.split("/")):
            raise not_found
        current = assets
        for part in relative.split("/"):
            current = current / part
            if current.is_symlink():
                raise not_found
        resolved = candidate.resolve()
        if resolved != assets and assets not in resolved.parents or not resolved.is_file():
            raise not_found
        content = resolved.read_bytes()
        self.send_response(HTTPStatus.OK)
        self.send_header("Content-Type", MIME_TYPES.get(resolved.suffix.lower(), "application/octet-stream"))
        self.send_header("Content-Length", str(len(content)))
        self.send_header("Cache-Control", "no-cache")
        self._security_headers()
        self.end_headers()
        if not head:
            self.wfile.write(content)

    def _security_headers(self) -> None:
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Referrer-Policy", "no-referrer")
        self.send_header("Cross-Origin-Opener-Policy", "same-origin")
        self.send_header("Cross-Origin-Resource-Policy", "same-origin")
        self.send_header("Content-Security-Policy", CONTENT_SECURITY_POLICY)
