# ADR-005: The AAK Studio bridge runs the CLI as a fixed subprocess

## Status

Accepted on 2026-12-16 by @valdtechsecurity, the `kit-maintainers` authority,
during the P2 implementation session of `docs/AAK_WASM_UI_IMPLEMENTATION_PLAN.md`.
It supersedes only the bridge-execution clause of
`architecture/decisions/ADR-004-aak-studio-browser-host.md` ("calls existing
functions in process"); the rest of ADR-004 stands.

## Context

P2 adds `aak studio`, a loopback server that serves the AAK Studio assets and
runs AAK on one repository. The plan requires one active validation per
session, a timeout, cancellation, and a result identical to the CLI's. The
validator writes its report to the process-wide `sys.stdout`, and a Python
thread cannot be stopped from outside, so running it in process could neither
capture its output safely nor end a cancelled or overdue run.

## Decision

- `aak studio` stays a subcommand of the existing `agentic_architecture_kit`
  package and adds no module, build unit, or dependency permission.
- Each validation runs `sys.executable -m agentic_architecture_kit.cli validate`
  with a fixed argument vector built by the bridge: the bound repository root,
  `--format json`, `--fail-on-review` unless the user turns strict mode off,
  and an optional `--base-ref` that the bridge first resolves to a full commit
  SHA with Git. No shell is used and no argument comes from the browser
  verbatim.
- The subprocess starts in the installed package's parent directory, so the
  validated repository cannot shadow the package. Its output, runtime, and the
  bridge's request bodies are bounded; an overdue or cancelled run is killed.
- Rule explanations use `aak explain RULE --format json` the same way, for a
  rule identifier from the bundled catalog only.
- The bridge returns the CLI's JSON report unchanged inside a versioned API
  envelope. Exit codes 0 and 1 carry a report; exit code 2 is a configuration
  error; anything else is a failure.

## Alternatives rejected

- Running the validator in a thread would leave cancelled and overdue runs
  consuming the session and would require redirecting the global standard
  output.
- Extracting a new in-process API from the validator would change module code
  for a host concern and still not make runs stoppable.

## Consequences

Every validation starts a Python process, which adds start-up time but isolates
failures and keeps the bridge's result identical to the CLI's. The bridge
depends on the CLI's argument and output contract, which its tests pin.

## Review triggers

- The bridge needs an argument the user can supply verbatim.
- The CLI's JSON output or exit codes change.
- Start-up cost of the subprocess breaks the accepted performance budgets.
