# ADR-008: AAK Studio sets up a project by adding new files only, after an isolated preview

## Status

Accepted on 2026-12-17 by @valdtechsecurity, the `kit-maintainers` authority,
during the P8 implementation session of `docs/AAK_WASM_UI_IMPLEMENTATION_PLAN.md`.
It adds a second operation under
`architecture/decisions/ADR-007-studio-policy-edits.md`.

## Context

P8 guides a person through `aak init` (a new project) or `aak adopt` (an
existing repository) from AAK Studio. Both commands create several governance
files. The person must see every file before anything lands, existing work
must never be overwritten, and a failure halfway must not leave a partial
setup behind.

## Decision

- `POST /setup/preview` runs `aak init` or `aak adopt` with fixed, checked
  arguments in a temporary staging copy of the bound directory (a shared clone
  plus the worktree's changes for a Git repository, a plain copy otherwise). It
  returns every file the command created with its content, the planned files
  that already exist and are kept, the command's report and required actions,
  and a validation of the staged result. Preview is read-only and available in
  every session.
- `POST /setup/{id}/apply` exists only in sessions started with
  `aak studio --allow-edits` and requires explicit confirmation. It creates
  only files that do not exist, each with an atomic no-overwrite create (write
  a temporary file, then hard-link it to the target). A file that appeared
  meanwhile is kept unchanged and reported as preserved.
- Before writing, the bridge records the operation in a journal outside the
  repository. If any create fails, it removes every file and directory it
  created in that operation, provided their content is still what it wrote,
  and reports the failure. A journal left by an interrupted operation is
  reported by the next session.
- After applying, the bridge validates the project and reports the result. It
  never stages, commits or pushes; generated context and runtime evidence from
  the staging copy are not copied.

## Alternatives rejected

- Running `aak adopt` directly in the repository would write before the person
  has reviewed the files.
- Copying the staging tree over the repository could overwrite files created
  after the preview.
- A preview without an apply step would leave the plan's "review intended
  files before applying" to a separate manual command.

## Consequences

Each preview copies the directory and runs the CLI twice. Applying is limited to
the files the CLI creates; changing an existing file still goes through the
ADR-007 edit operation or a manual change.

## Review triggers

- Setup needs to change or delete an existing file.
- Apply becomes available without `--allow-edits`.
- The bridge starts staging, committing or pushing.
