# ADR-001: AAK Studio has one report module and one browser host

## Status

Accepted on 2026-12-16 by @valdtechsecurity under the repository decision
`architecture/decisions/ADR-004-aak-studio-browser-host.md` (path from the
repository root). This record applies it inside the `studio/` validation scope.

## Decision

- The `reports` module owns reading AAK validation reports and selecting their
  findings. It is a plain `net10.0` library with no browser or UI dependency,
  so its tests run on desktop .NET.
- The `browser` host targets `net10.0-netwasm`. `Program.cs` composes the
  application; `Ui/` adapts the module to the page with DnetNetWasmUI and the
  `modern` theme. The host owns no report semantics.
- The only production edge is host to module. Each test project verifies the
  boundary it is owned by.
- Validation rules, evidence, and policy semantics stay in the Python engine.
  The module reads its structured output and never re-evaluates a rule.

## Alternatives rejected

- One browser project for everything would give the host application behavior
  and need the WebAssembly toolchain for every unit test.
- Separate projects per screen or per technical layer have no current consumer
  or boundary to enforce.

## Consequences

Report behavior can be tested quickly and reused by a later local bridge view
without the browser. The scope has two production build units to keep in step.

## Review triggers

- The host starts parsing, counting, or filtering reports itself.
- The module needs a browser, UI, or network dependency.
- A second host needs report behavior.
