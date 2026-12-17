# ADR-006: AAK Studio assets ship as a separate, version-matched distribution

## Status

Accepted on 2026-12-17 by @valdtechsecurity, the `kit-maintainers` authority,
during the P4 implementation session of `docs/AAK_WASM_UI_IMPLEMENTATION_PLAN.md`.
It completes the distribution question that
`architecture/decisions/ADR-004-aak-studio-browser-host.md` left open.

## Context

`aak studio` (ADR-005) serves the published AAK Studio assets: about 2.8 MB of
WebAssembly, JavaScript and CSS produced by `dotnet publish`. Building them
needs the pinned .NET SDK. The CLI must stay installable, buildable and usable
without .NET, and a launcher must never serve assets built for another kit
version.

## Decision

- The assets ship in a second Python distribution,
  `agentic-architecture-kit-studio`, whose only code is a version constant and
  a function returning the assets directory. Its version always equals the
  kit's version.
- The kit declares the extra `ui = ["agentic-architecture-kit-studio==<kit
  version>"]`. `pip install agentic-architecture-kit` stays CLI-only;
  `pip install "agentic-architecture-kit[ui]"` adds the assets.
- The distribution is built from `studio/packaging/`. CI publishes the browser
  host, stages its output into the package with
  `studio/packaging/stage_assets.py`, which also writes an `aak-studio.json`
  manifest with the version, and builds the wheel. A release publishes both
  distributions from the same workflow run.
- `aak studio` takes assets from `--assets`, then `AAK_STUDIO_ASSETS`, then the
  installed distribution. It refuses assets whose manifest or distribution
  version differs from the running kit, with the command that fixes it.
- `studio/packaging/` holds a packaging unit, not product code. Neither the root
  Python scope nor the `studio/` .NET scope observes it; its contract (version
  equality, asset presence, refusal of a mismatch) is pinned by
  `tests/test_studio_packaging.py` and by the clean-install check in CI.

## Alternatives rejected

- Assets inside the kit's wheel would make every CLI-only installation carry
  the interface and make building the kit require the .NET SDK.
- Downloading assets at run time would break offline use and add a network
  path the bridge does not otherwise need.

## Consequences

Releases publish two distributions, and PyPI needs a trusted publisher for the
second project, configured once by a maintainer. Every version bump must update
the kit, the packaging project and the extra together; a test fails when they
diverge.

## Review triggers

- The assets distribution needs code beyond locating its files.
- The kit and assets versions are allowed to differ.
- A scope starts observing `studio/packaging/`, or the packaging unit grows into
  something that should be governed by one.
