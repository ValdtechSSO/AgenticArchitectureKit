# ADR-004: AAK Studio runs as a separate browser host

## Status

Accepted on 2026-12-16 by @valdtechsecurity, the `kit-maintainers` authority,
during the P0 implementation session of `docs/AAK_WASM_UI_IMPLEMENTATION_PLAN.md`.
The pull request that introduces this record confirms it through repository
review.

The bridge-execution clause ("calls existing functions in process") is
superseded by `architecture/decisions/ADR-005-studio-bridge-runs-the-cli.md`.

## Context

The kit is a Python validator with thin command-line hosts (ADR-001). The
accepted product requirement adds AAK Studio, a browser interface written in C#
and compiled to WebAssembly with DnetNetWasmUI, to read validation reports and,
later, to run AAK on a local repository. That interface needs its own runtime,
language, toolchain, and build output. The Python adapter that validates the kit
cannot observe C# projects, so placing the interface inside the existing
validation scope would leave it unverified.

## Decision

AAK Studio is a new browser host and a new .NET build unit, kept in `studio/`.

- `studio/` is a separate AAK validation scope with its own project policy,
  using the `dotnet` adapter. It declares one `reports` module that owns
  report reading and browsing behavior, and one `browser` host that adapts that
  behavior to the page and composes the application. The module is a plain
  `net10.0` library so that its behavior is tested without the WebAssembly
  toolchain. The host targets `net10.0-netwasm`.
- A dedicated CI check runs `aak validate --root studio --fail-on-review` next
  to the existing root check. The root Python policy is unchanged and does not
  govern `studio/`.
- The Python engine keeps ownership of validation, evidence, Git access, and
  policy semantics. AAK Studio consumes the engine's structured JSON output and
  never reimplements a rule.
- The local bridge planned for a later delivery is an `aak studio` subcommand
  inside the existing `agentic_architecture_kit` package. It is a thin loopback
  adapter that calls existing functions in process. It adds no Python module,
  no Python build unit, and no dependency permission.
- The .NET SDK pin, NuGet sources, and package versions are local to
  `studio/`. The CLI, its tests, and the root CI check run without a .NET SDK.
- The interface uses the `modern` theme from `Dnet.NetWasm.Themes`.

## Alternatives rejected

- A single browser project that also owns report behavior would give the host
  application behavior and require the WebAssembly toolchain for every unit
  test.
- Declaring the C# projects in the root Python policy would claim coverage that
  the selected adapter cannot observe.
- A separate Python host for the bridge would add another boundary to maintain
  without a current consumer that needs it.
- A JavaScript or server-rendered interface was excluded by the product
  requirement for C# compiled to WebAssembly.

## Consequences

The repository now contains two languages and two validation scopes. Each pull
request must pass both architecture checks, and the .NET check needs the pinned
SDK and network access to NuGet. Preview releases of NetWasm and DnetNetWasmUI
may change; their versions are pinned and upgraded deliberately. Distribution
of the compiled interface is decided in a later delivery and is not authorized
by this record.

## Review triggers

- AAK Studio starts evaluating architecture rules itself instead of reading the
  engine's results.
- The bridge needs a new Python module, build unit, or dependency permission.
- A second browser consumer needs the report-browsing behavior.
- The compiled interface becomes part of the default Python distribution.
- The `studio/` validation scope stops running in CI.
