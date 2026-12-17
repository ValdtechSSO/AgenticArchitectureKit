# AAK Studio

[Español](es/studio.md)

AAK Studio is the optional browser interface of the kit. It opens validation
reports, compares two of them, and, when started with `aak studio`, validates
one repository and maps its architecture. It runs in the browser as C# compiled
to WebAssembly; the installed Python engine still owns every rule and every
result.

## Install

```bash
pip install "agentic-architecture-kit[ui]==0.5.0"
```

The `ui` extra adds `agentic-architecture-kit-studio`, which contains only the
published browser assets, at exactly the kit's version. A plain
`pip install agentic-architecture-kit` stays CLI-only and never needs .NET.

## Start

From the repository you want to inspect:

```bash
aak studio
```

`aak studio` prints an address such as
`http://127.0.0.1:8735/#session=…`. Open that exact address: the part after `#`
is a secret for this session that the browser never sends to a server. Press
Ctrl+C to stop.

| Option | Meaning |
| --- | --- |
| `--root PATH` | Repository to validate instead of the current directory. |
| `--port N` | Stable loopback port (default 8735). The same port keeps the page's browser storage for that repository. |
| `--temporary` | Let the system choose a free port. Data the page keeps in the browser does not carry over. |
| `--assets DIR` | Serve published assets from a directory instead of the installed package (also `AAK_STUDIO_ASSETS`). |
| `--timeout S` | Stop a validation that runs longer than S seconds (default 300). |
| `--allow-edits` | Let this session change a module's feature areas in project policy (see **Policy**) and create setup files (see **Setup**). Without it, nothing can be written. |

## What you can do

- **Report:** open a JSON report written by `aak validate --format json`, or
  press **Validate** when connected. Strict mode (`--fail-on-review`) is on by
  default; an optional Git base enables comparative findings. Counts always
  equal the CLI's; a configuration error (exit 2) is shown separately.
- **Compare:** choose an earlier and a later report to see what appeared,
  disappeared or changed status. Findings pair only by an identical review
  fingerprint or a single candidate; anything else is marked uncertain.
- **Architecture** (connected only): declared owners and observed dependencies
  with provenance, dependencies without a declared owner, declared permissions,
  and the direct consumers of a path. A finding is linked to a dependency only
  when the open report comes from exactly the same inputs; a changed repository
  marks the view stale until you refresh it.
- **Tasks** (connected only): long-running tasks recorded with `aak checkpoint`.
  Pick a task to see its status against the original plan its chain records,
  what needs attention (a missing or changed plan, changes without a resume,
  tests that did not pass, invariants at risk, open risks), and every checkpoint
  on a timeline with its tests and next objective. Reading a task never writes a
  resume receipt, and AAK Studio never claims that an agent is working now.
- **Policy** (connected only): a module's feature areas. With `--allow-edits`
  you can add or remove areas and press **Preview**: the change is validated in
  a temporary copy of the repository and you see the diff, the findings that
  change, and the decisions it requires. A change with an invalid configuration
  or a new failure is rejected. After you confirm, the policy file is written
  atomically; if it changed meanwhile, the write is refused, and if the write
  fails the original is restored. Nothing is staged or committed: review the
  change and record its decisions in a pull request.
- **Governance** (connected only): pending reviews with their exact
  fingerprints, review and waiver records with the state the engine gives them
  (a stale review keeps its subject pending; a waived finding stays `WAIVED`),
  and the declared authority. Select pending findings to prepare a review
  template, or draft a waiver for a failing finding, and copy it. AAK Studio
  never writes, approves or merges a review or waiver: the authority completes
  the draft and records it through a reviewed pull request.
- **Setup** (connected only): a stepper to adopt AAK in the repository
  `aak studio` was started on, or to initialize a new project there. Answer the
  governance questions (CODEOWNER, authority, protected branch, adapter, GitHub
  CI) and press **Preview**: `aak adopt` or `aak init` runs in an isolated
  staging copy and you see every file it would create with its content, the
  existing files it keeps, the required actions, and a validation of the
  result. With `--allow-edits` you can then create the files: only files that do
  not exist are created, existing work is never overwritten, a failed create
  removes everything the operation created, and nothing is committed.
- Labels are available in English and Spanish. Rule identifiers, scopes,
  messages and evidence are never translated.

## Offline use

AAK Studio needs no network once installed: the assets are served from the
installed package on a loopback address and reports never leave the browser.
To install on a disconnected machine, download both wheels on a connected one
and install them together:

```bash
pip download "agentic-architecture-kit[ui]==0.5.0" --no-deps -d wheels
pip download agentic-architecture-kit-studio==0.5.0 --no-deps -d wheels
pip install --no-index --find-links wheels "agentic-architecture-kit[ui]==0.5.0"
```

Opening a saved report needs only the browser; without `aak studio` the
Architecture view explains that it is unavailable.

## Troubleshooting

| Message or symptom | What to do |
| --- | --- |
| `the AAK Studio assets are not installed` | Install the `ui` extra at the kit's version, or pass `--assets`. |
| `agentic-architecture-kit-studio X is installed, but this is AAK Y` | Install matching versions: `pip install "agentic-architecture-kit[ui]==Y"`. |
| `port 8735 is not available` | Stop the other program, choose `--port`, or start a `--temporary` session. |
| The page says the browser cannot run AAK Studio | Use Chromium 137, Firefox 131, Safari 18.4 or later (WebAssembly exception handling and SIMD). |
| `Unauthorized` or no **Connected repository** panel | Open the full address `aak studio` printed, including `#session=…`. |
| **Disconnected: showing the last report** | `aak studio` stopped or the machine slept. Start it again and open the new address. |
| The Architecture view says it is stale | The revision or policy changed. Press **Refresh** before relating it to a report. |

## Security

`aak studio` answers only on `127.0.0.1`, checks the Host and Origin of every
request, requires the session secret for its API, allows no cross-origin
access, and serves only the installed assets. It writes nothing unless started
with `--allow-edits`, and even then never stages, commits or pushes. Each validation runs the CLI as a
subprocess with a fixed argument vector; a Git base is resolved to a commit
before use. See ADR-004 to ADR-008 under `architecture/decisions/`.
