# AAK Studio P0 baseline

Outcome of P0 in `docs/AAK_WASM_UI_IMPLEMENTATION_PLAN.md`, recorded on
2026-12-16 at kit revision `ff6d66b` plus the P0 branch. Measurements are local
(macOS, Apple silicon, loopback server without HTTP compression) and repeat on
every run of `tests/AakStudio.Browser.Tests`, which writes them to
`artifacts/measurements/<browser>.json`. CI uploads the Linux values.

## Pinned stack

| Part | Version | Note |
| --- | --- | --- |
| .NET SDK | 11.0.100 (`rollForward: latestPatch`) | `studio/global.json` |
| NetWasm.Sdk | 0.16.1 | `studio/global.json` |
| Target | `net10.0-netwasm`, `JsModule`, host `page` | browser host only |
| NwUi.Browser | **0.19.0** | the plan said 0.21.0; see deviation 1 |
| Dnet.NetWasm, Dnet.NetWasm.Themes | 0.1.0-preview.1 | NuGet, no sibling checkout |
| JSON | `System.Text.Json` `JsonDocument` | works in the published AOT build; no reflection |
| Theme | `modern` only | linked by hand after `dnet-styles.css` |

## Measurements

Large report: 10,000 results generated from the `examples/dotnet-invalid`
report, 4.29 MB of JSON.

| Measure | Chromium 149 | WebKit 26.5 | Firefox |
| --- | ---: | ---: | --- |
| Cold load to ready (`performance.now()`) | 53–106 ms | 76–140 ms | not measured locally |
| Open large report (file chosen → grid shows 10,000 rows) | 74–94 ms | 71–97 ms | not measured locally |
| Parse in C# (`JsonDocument`) | 35 ms | 31–32 ms | not measured locally |
| Filter 10,000 findings in C# | 2.3–2.6 ms | 2–3 ms | not measured locally |
| Filter keystroke → grid updated | 15–24 ms | 25–31 ms | not measured locally |

Payload: the page requests 29 files, 2.73 MB uncompressed and 0.54 MB with
Brotli at the smallest size; the WebAssembly module alone is 1.9 MB
uncompressed. All six Dnet themes are published (2.82 MB in total), but the page
requests only `modern.css`.

Firefox could not start in this environment: the macOS sandbox refused
Firefox's content-process sandbox extension, even outside the command sandbox.
The `studio-build` CI job runs all three engines on Linux.

## Performance budgets

Accepted on 2026-12-16 by @valdtechsecurity (`kit-maintainers`). Derived from
the numbers above, with room for slower machines and CI runners. Later
deliveries must stay within them or change them through the maintainers.
The browser tests enforce the payload budget; timings are recorded on every
run and compared against the budgets in review.

| Budget | Limit |
| --- | --- |
| Cold load to ready, local, Chromium and WebKit | ≤ 500 ms |
| Requested payload with Brotli | ≤ 1 MB |
| Open a 10,000-result report | ≤ 500 ms |
| Filter keystroke → grid updated, 10,000 results | ≤ 100 ms |

## Preview defects and observations

1. **Published package range.** `Dnet.NetWasm 0.1.0-preview.1` on NuGet
   requires `NwUi [0.19.0, 0.20.0)`. The library repository builds from source
   with NwUi 0.21.0, which the plan copied. With warnings as errors, 0.21.0
   fails restore (`NU1608`). AAK Studio pins 0.19.0 until a Dnet.NetWasm release
   accepts 0.21.
2. **Sorting is a silent no-op without a cell type.** With the default
   `CellDataType.None`, clicking a sortable header changes `aria-sort` but does
   not reorder rows. Setting `CellDataType = CellDataType.Text` fixes it. The
   grid should either default to text or reject the combination.
3. **NwUi 0.19 API surface.** `DynamicComponent`, `For(...)` (label `for`) and
   `Dl`/`Dt`/`Dd` helpers shown in the library's current guides do not exist in
   0.19; AAK Studio uses `Each`, `Attr("for", …)` and `El("dl", …)`.
4. **Dialog focus in Chromium.** Opening a finding dialog moves focus inside
   the dialog in WebKit but not in Chromium. Escape closes it in both.
5. **Keyboard.** Tab reaches the status filters and one grid cell (roving
   `tabindex`), and Enter on a cell opens the finding. WebKit needs Option+Tab
   for buttons, as Safari does by default.

## Exit checks covered

- The three baseline reports open with the CLI's counts in Chromium and WebKit.
- A non-report and a truncated report are rejected with an actionable message.
- A message containing markup renders as text and runs no script.
- Status counts and text filter the grid; the Rule column sorts both ways.
- The `studio/` scope discovers all four projects, and an unauthorized module
  reference to the host fails DEP001 (`tests/test_studio_scope.py`).
