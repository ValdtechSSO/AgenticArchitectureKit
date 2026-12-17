# Agentic Architecture Kit module

## Purpose

Own the installable portable distribution: rule evaluation, repository
observation adapters, bundled schemas/catalog/templates, bootstrap, deterministic
results, and progressive context retrieval. `tools/aak.py` is the repository's
thin dogfooding host; installed users invoke the `aak` console entrypoint.

## Start here

- Read `module.contract.yml`.
- Read `data/rules.json` before adding or changing an evaluator.
- Keep technology-specific discovery under `adapters/`.
- Keep optional compiler-semantic observation under `semantic_observers/` and
  provider implementations in separately distributed entry points.
- Read `data/guides/long-running-execution.md` before changing checkpoint,
  resume-receipt, workspace-fingerprint, or retained test-evidence behavior.
- Read `architecture/decisions/ADR-005-studio-bridge-runs-the-cli.md` before
  changing `studio_cli.py` or `studio_server.py`: the bridge runs the CLI as a
  fixed subprocess and returns its report unchanged. Read
  `architecture/decisions/ADR-007-studio-policy-edits.md` before changing
  `studio_edits.py`: writes exist only with `--allow-edits`, replace one value's
  bytes, are validated in a snapshot, and are never committed. Read
  `architecture/decisions/ADR-008-studio-project-setup.md` before changing
  `studio_setup.py`: setup previews in staging and only creates new files.

## Local rules

- Portable evaluators must not contain product-specific module names or paths.
- Observed facts include their source and confidence when exact proof is not possible.
- A waiver produces `WAIVED`, never `PASS`.
- Semantic acceptance is bound to the finding fingerprint and produces `REVIEWED`.
- Execution checkpoints are runtime evidence and never architecture authority.
- `governance.py` builds review templates and waiver drafts; a draft is never an
  approval and a waiver draft cites a decision that does not resolve.
- The `aak studio` bridge never evaluates a rule, never passes a browser value to
  the CLI verbatim, and serves only the published assets on loopback.
