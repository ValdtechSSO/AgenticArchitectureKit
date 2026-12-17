# ADR-007: AAK Studio edits policy only through an opt-in, verified write protocol

## Status

Accepted on 2026-12-17 by @valdtechsecurity, the `kit-maintainers` authority,
during the P6 implementation session of `docs/AAK_WASM_UI_IMPLEMENTATION_PLAN.md`.
It lifts, for the operations it names, the read-only rule of the MVP in
`architecture/decisions/ADR-004-aak-studio-browser-host.md`.

## Context

P6 lets a person change a module's feature areas from AAK Studio instead of
editing `project-policy.json` by hand. A browser must not be able to rewrite
repository policy by accident, a change must be judged by the engine before it
lands, a concurrent edit must not be overwritten, and a failed write must not
leave a half-written policy.

## Decision

- Writing is possible only when the session starts with
  `aak studio --allow-edits`. Without the flag the write operations do not
  exist; nothing in the browser can turn them on.
- The first and only operation of P6 replaces the `featureAreas` value of one
  module that declares a `featureRoot`. The bridge changes those bytes only, so
  unknown fields, other modules and formatting stay exactly as they were.
- `POST /edits/feature-areas` prepares a candidate bound to the SHA-256 digest
  of the original policy file. It validates the current and the candidate
  policy with the CLI in a temporary snapshot of the worktree (a shared clone at
  `HEAD` plus the worktree's changed and untracked files), against the
  session's Git base or `HEAD`, and returns the diff, the findings that change,
  and the decisions the candidate requires. A candidate with an invalid
  configuration or a new `FAIL` is rejected and cannot be applied.
- `POST /edits/{id}/apply` requires explicit confirmation and the original
  digest. The bridge rereads the file and refuses a concurrent edit, writes the
  candidate atomically (temporary file, `fsync`, replace), reads it back, and
  restores the original if what it reads differs or the write fails. It then
  validates the repository again and reports the result.
- The bridge never stages, commits or pushes. The change stays in the worktree;
  the policy authority approves it in review before it merges, and any
  `CHG001` or `FEAT001` decision it requires is recorded the usual way.
- Portable rules, waivers and semantic reviews are not editable through this
  protocol.

## Alternatives rejected

- A switch in the page would let anyone holding the session address enable
  writes that nobody decided on when starting the session.
- Re-serializing the whole policy would reformat it and risk dropping fields
  the editor does not know.
- Validating the candidate in the real worktree would change tracked files
  before the person confirmed the change.

## Consequences

Each preview clones and validates the repository twice, which costs seconds on
large repositories. Further operations (projects, dependency permissions) need
their own decision under this protocol.

## Review triggers

- A new editable field or file is added.
- Writes become possible without `--allow-edits`.
- The bridge starts staging, committing or pushing.
