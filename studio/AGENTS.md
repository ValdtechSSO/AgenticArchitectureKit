# AAK Studio

The browser interface for Agentic Architecture Kit reports, in C# compiled to
WebAssembly with DnetNetWasmUI. It is a separate AAK validation scope with the
`dotnet` adapter; the repository's Python scope does not govern it.

## Start here

- Repository rules still apply: read `../AGENTS.md` and the repository decision
  `../architecture/decisions/ADR-004-aak-studio-browser-host.md`.
- This scope's decision: `architecture/decisions/ADR-001-studio-boundary.md`.
- Report behavior: `src/Modules/Reports/AGENTS.md`.
- Delivery plan: `../docs/AAK_WASM_UI_IMPLEMENTATION_PLAN.md`.

## Commands (from `studio/`)

- Architecture check: `python3 ../tools/aak.py validate --root . --fail-on-review`
- Unit tests: `dotnet test tests/AakStudio.Reports.Tests`
- Publish: `dotnet publish src/Hosts/Browser -c Release -o artifacts/browser`
- Browser tests (after publishing): `dotnet test tests/AakStudio.Browser.Tests`
- Connected mode: `python3 ../tools/aak.py studio --assets artifacts/browser --root ..`
- Package the assets (ADR-006): `python3 packaging/stage_assets.py artifacts/browser`;
  `packaging/` is a packaging unit that neither validation scope observes.

## Critical rules

- The host composes and adapts; report semantics stay in the `reports` module.
- Never re-evaluate AAK rules in C#; read the engine's JSON output.
- The bridge protocol (`Ui/BridgeClient.cs`) only adapts the `aak studio` API;
  the validation report inside it is read by the reports module.
- Use the `modern` theme only, customized through `--dnet-sys-*` tokens.
- Package versions are pinned in `Directory.Packages.props`; upgrade them
  deliberately, in their own change.
