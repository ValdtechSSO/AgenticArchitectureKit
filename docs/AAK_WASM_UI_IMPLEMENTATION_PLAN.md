# AAK Studio implementation plan

[Español](es/AAK_WASM_UI_IMPLEMENTATION_PLAN.md) · Proposal · 2026-12-16

## 1. First release

From a trusted checkout, run `aak studio`, open the local URL and click **Validate**. See the exact CLI result, filter unresolved findings, open one rule and inspect the affected dependency on the map when evidence identifies it. After fixing the code outside the UI, validate again and see what changed. No repository configuration is edited in this release.

**Confirmed requirement.** AAK Studio runs in the browser as C# compiled to WebAssembly using [DnetNetWasmUI](https://github.com/ValdtechSSO/DnetNetWasmUI). The local bridge, distribution model and delivery order below are proposals. This plan grants no new architecture permissions.

| Mode | Available actions | Limits |
| --- | --- | --- |
| Browser only | Open a local validation JSON file, filter results, inspect evidence and compare two reports. | Treat data as a historical snapshot. No upload, CLI execution or edits. A report alone cannot reconstruct the full dependency graph. |
| Connected through `aak studio` | Serve the same WASM bundle and a local API from one origin. Run AAK on one selected repository. Later, preview and apply specific edits. | Python and the project's pinned toolchain run locally. No remote service or database server. |

## 2. Technical baseline and boundaries

Inspected AAK `0.5.0` at `c81cf5c` and DnetNetWasmUI at `3c77831`. Start with the library's [Minimal sample](https://github.com/ValdtechSSO/DnetNetWasmUI/tree/3c778315eec469b4c77f3cce6de68f5c38994464/samples/Dnet.NetWasm.Minimal) for package consumption and [TraceViewer](https://github.com/ValdtechSSO/DnetNetWasmUI/tree/3c778315eec469b4c77f3cce6de68f5c38994464/samples/Dnet.NetWasm.TraceViewer) for file input and browser interop. Pin and test this initial combination before building screens.

- .NET SDK `11.0.100` from the library's `global.json`, `NetWasm.Sdk 0.16.1`, target `net10.0-netwasm`, `JsModule`, host `page`, `NwUi.Browser 0.21.0`, `Dnet.NetWasm 0.1.0-preview.1`. Keep the SDK pin local to the UI build. Consume NuGet packages without a sibling checkout.
- Use the library's `modern` theme: reference `Dnet.NetWasm.Themes 0.1.0-preview.1` and set `data-dnet-theme="modern"` on the document element in `index.html`. Like [TraceViewer](https://github.com/ValdtechSSO/DnetNetWasmUI/tree/3c778315eec469b4c77f3cce6de68f5c38994464/samples/Dnet.NetWasm.TraceViewer), set `NetWasmUIInjectAssets` to `false` and link `dnet-styles.css`, then only `_content/Dnet.NetWasm.Themes/styles/theme/modern.css`, then the app's own sheet. The [Showcase](https://github.com/ValdtechSSO/DnetNetWasmUI/tree/3c778315eec469b4c77f3cce6de68f5c38994464/samples/Dnet.NetWasm.Showcase) shows it next to the other themes. The theme only redefines `--dnet-sys-*` tokens and has no dark variant, so ship one theme without a switcher. Customize with design tokens, never by overriding component classes. Use `DnetThemeScope` only if a region must differ, so its overlays keep the theme.
- Start with `BrowserApp.Start`, `AddDnet`, reactive signals and one root `DnetOverlay`. Load the Dnet stylesheet and `dnet.mjs` once. Use `DesktopLayout` for navigation, `BlgGrid` for results, `DnetTree` for ownership and dialogs for changes. Keep JavaScript limited to browser interop. Verify JSON parsing in the published AOT build before choosing a serializer.
- Keep filtering, selection, comparison and rendering in WASM. The installed Python engine owns validation, evidence, Git access and policy semantics. Reuse its structured results. Keep the CLI and CI usable without the UI or a .NET SDK. Use the repository files as the source of truth.
- Organize user interactions by feature inside a single browser project. Keep the HTTP boundary thin. Add a worker only if measured parsing or graph layout blocks interaction. Keep the graph specific to AAK until there is another real consumer.

### Optional browser persistence

If AAK Studio needs to retain its own data across sessions, use [DnetSQLite.NetWasm](https://github.com/ValdtechSSO/DnetVisionLab/tree/082c9ce6a503981420c22d938a6969869191ba0e/src/DnetSQLite.NetWasm) from DnetVisionLab with SQLite WASM 3.55.0 (`@sqlite.org/sqlite-wasm@3.55.0-build1`). Follow the [AOT sample](https://github.com/ValdtechSSO/DnetVisionLab/tree/082c9ce6a503981420c22d938a6969869191ba0e/tools/e2e/sqlite) to run SQLite in a dedicated worker and persist data in OPFS through `SqliteDatabase.OpenAsync`. Keep transient session data in memory.

OPFS isolates data by origin. With persistence enabled, keep the same scheme, host and port across launches and use a stable database name per repository. If the port is busy or OPFS is unavailable, warn the user before offering a temporary session. Test recovery after restarting Studio and isolation between repositories. Clearing the local database must leave AAK files and evidence intact.

## 3. Delivery sequence

Effort ranges are planning estimates in developer-days for one person, including tests. Re-estimate after P0. They assume the preview packages work as inspected and exclude upstream library changes and external review time.

### P0 · Prove the browser build and agree on ownership · 1–2 days

1. Treat the browser as a proposed `NEW_HOST` and `NEW_BUILD_UNIT`. Resolve the Python bridge boundary before adding it. Follow the project policy and architecture context guides, record the accepted decision and update affected policy, contracts, routing and checks with the implementation. Keep the validator's responsibility unchanged.
2. The current self-check uses the Python adapter. Propose a separate .NET validation scope for the UI with its own policy and a dedicated CI check alongside the root check. Prove discovery of the actual project and a negative fixture for an unauthorized reference. If that cannot be observed, resolve coverage before merging the host. A passing Python check alone leaves C# unverified.
3. Publish one page that reads a real report and renders a sortable grid. Measure cold load, compressed payload and filtering with a large fixture. Test keyboard navigation and a dialog in Chromium, Firefox and WebKit. Confirm that the grid, tree, dialogs and overlays use the `modern` tokens and that status colors and focus meet WCAG AA contrast. Record preview defects and agree on performance budgets from the measurements.

### P1 · Browse a report · 2–3 days

Build the standalone viewer first. Show project, revision, generation time, version and observation coverage above the six status counts. Selecting a count filters the grid. Selecting a row opens scope, message, evidence, reference and related review or waiver. Support Spanish and English labels while preserving rule IDs and original evidence. Compare reports by rule and scope, using exact fingerprints when present. Mark ambiguous matches as uncertain.

**Exit test.** Open all three baseline reports from section 6 without a connection to AAK. Match the CLI counts exactly. Reject malformed or incompatible files with an actionable message. Imported text renders as text. No report leaves the browser.

### P2 · Validate the selected repository · 3–4 days

Implement `aak studio` to launch AAK Studio in the current directory. Support `aak studio --root PATH` to select another repository. Bind to loopback using a stable port for persistent sessions or an ephemeral port for temporary sessions. Print the URL and provide a clean shutdown. Serve prebuilt assets and the versioned operations below. Use the existing CLI with fixed arguments and structured output, or extract a shared function if needed for in-memory data. Keep one active validation per session. Report progress, timeout, cancellation and retry. Prevent a late response from replacing a newer selection.

**Exit test.** On the same checkout and inputs, match the CLI exit code, findings, digests and revision. Show configuration errors separately. A stopped service leaves the last report visible with a disconnected label. No tracked changes or implicit index writes.

### P3 · Explore architecture and direct impact · 3–5 days

Use the existing `build_index` in memory. Start with a project graph in SVG and an accessible dependency table. Group by declared owner, distinguish declared permissions from observed references and show provider, resolution and confidence. Keep unresolved source edges visible separately. Expand one node at a time for large graphs. Selecting a path shows direct consumers via `context impact`. Link a violation only when supported by the engine's evidence.

**Exit test.** Compare nodes, edges and direct consumers with the same AAK snapshot. Reproduce an invalid dependency and a partial observation. If a revision or inputs change, mark results stale and require a refresh before correlating them. Missing evidence must remain visible.

### P4 · Ship the read-only MVP · 2–3 days

Publish the WASM bundle in CI and ship it as an optional version-matched asset package available through a proposed `agentic-architecture-kit[ui]` extra. Keep the `aak studio` launcher in the kit. Test an installed wheel outside the checkout with no SDK, missing assets and incompatible versions. Serve WASM with the correct MIME type. Document startup, troubleshooting and offline use in both languages. Verify that a CLI-only installation stays independent.

**MVP estimate: 11–17 developer-days for P0–P4.** Release after the end-to-end flow in section 1 works with a packaged installation and the checks in section 6 pass.

## 4. Proposed local API v1

| Operation under `/api/v1` | Owner and behavior |
| --- | --- |
| `GET /session` | Return project, revision, kit version, supported operations and observation status. Never return credentials. |
| `POST /validations` | Start strict validation by default. Allow an optional validated Git base. Return a session-scoped run ID. |
| `GET /validations/{id}` · `DELETE /validations/{id}` | Poll for state and original report, or cancel the active operation. Retain the last two completed results in memory. |
| `GET /rules/{rule}` | Use `aak explain RULE --format json` for a known catalog ID. Label it current if the imported snapshot differs. |
| `GET /architecture` | Return declared ownership and policy alongside observed projects, dependencies and provenance. Include revision and input identity. |
| `POST /impact` | Accept only a repository-relative path from the current view. Return direct impact with provenance. |

Keep `summary`, `results`, `repositoryRevision`, `generatedAt`, `toolVersion`, observation metadata and digests intact. Version the API envelope separately. Exit codes 0 and 1 carry valid reports. Exit 2 indicates a configuration error. Transport failure, timeout, invalid JSON and cancellation are separate states. Never infer success from an empty response.

Bind the repository root at startup. Restrict HTTP access to loopback, check Host and origin, require a per-session secret on API calls and reject cross-origin requests. Keep secrets out of logs and persistent storage. Serve only packaged assets. Reject escaping paths and symlinks, arbitrary commands and raw CLI arguments. Bound request size, output and runtime. Never start a provider from imported data.

## 5. Administration after the MVP

| Delivery | User outcome | Acceptance test | Estimate |
| --- | --- | --- | --- |
| P5 · Tasks and evidence | Select a known task and its original plan. Display `checkpoint status`, `verify`, next objective, risks and retained tests on a timeline. | Missing plan, stale state and failed tests remain explicit. Reading never creates a resume receipt. No claim of live agent activity. | 2–3 days |
| P6 · Policy editor | Start with one form for a module's feature areas. Expand to declared projects and dependency permissions only after the first edit is safe. | Preview a valid change, reject an invalid one, preserve unknown fields, detect a concurrent edit and restore the original after a failed write. | 4–6 days |
| P7 · Reviews and waivers | Show pending reviews, exact fingerprints, expiry and authority. Prepare a review template or draft waiver. | A stale review stays pending. A waiver stays `WAIVED`. No self-approval or automatic merge. | 2–4 days |
| P8 · Project setup | Guide initialization or adoption using a stepper. Start the session on the target directory. Preview `adopt --dry-run` or run `init` in an isolated staging directory for a new project. | Review intended files before applying. Preserve existing work on conflict. Validate the final project. | 3–5 days |

**Write protocol for P6–P8.** Enable edits explicitly for the session. Prepare a candidate against a digest of the original files. Validate the schema and architecture against a base revision in isolation. Show the diff, changed findings and required decisions. Require explicit confirmation and applicable authority. Recheck file identity immediately before writing. Use atomic replacement for one file and a recoverable staged operation for several. Revalidate and report any failure. Never commit or push automatically. Keep portable rules, project policy, waivers and semantic reviews separate.

After P8, consider a portfolio view that compares explicitly selected report files across projects. Keep writes scoped to one repository per session. A remote control service and a port of the validator to WASM are outside this estimate.

## 6. Verification and handoff

Generate fixtures from the checked-out kit. Record both output and exit code. The values below were observed at the inspected revision. For future revisions compare against the pinned CLI at test time.

```bash
python3 tools/aak.py validate --root . --format json --fail-on-review
python3 tools/aak.py validate --root examples/dotnet-valid --format json --fail-on-review
python3 tools/aak.py validate --root examples/dotnet-invalid --format json --fail-on-review
```

| Root | FAIL | REVIEW_REQUIRED | Strict exit |
| --- | ---: | ---: | ---: |
| `.` | 0 | 0 | 0 |
| `examples/dotnet-valid` | 0 | 1 | 1 |
| `examples/dotnet-invalid` | 2 | 1 | 1 |

- Add fixtures for `WAIVED`, `REVIEWED`, `NOT_APPLICABLE`, invalid configuration, dirty worktrees and truncated observations. Repeat the valid example without strict mode. The pending review must remain visible even if the exit code changes.
- Test the Python bridge with contract and isolation tests. Test filters, comparisons and graph projections in C#. Use Playwright on published assets for the full flow, accessibility, disconnection, stale data and edit conflicts. Compare load, payload and filtering with P0 budgets.
- In CI retain the Python suite, syntax check and strict architecture gate with the PR base. Add the separate .NET architecture check, release publish, browser tests and clean installation test. Failure of an optional UI installation must leave the CLI operational.
- For multi-session implementation follow `python3 tools/aak.py guide long-running-execution`. Use task ID `AAK-WASM-UI` and immutable plan `docs/AAK_WASM_UI_IMPLEMENTATION_PLAN.md`. Record test evidence and decisions at each handoff. Resume the original plan and latest checkpoint before continuing.
