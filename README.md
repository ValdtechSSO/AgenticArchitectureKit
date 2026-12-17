# Agentic Architecture Kit

[Español](docs/es/README.md) · [Language policy](docs/language-policy.md)

See [semantic code intelligence](docs/semantic-code-intelligence.md) for the
optional provider contract, explicit fallback, and Roslynk agent workflow.
See [durable long-running execution](docs/long-running-execution.md) for
content-bound checkpoints and mandatory plan-plus-state resumption.

> **Implementation status:** 0.5.0 preview. The published distribution is
> self-contained for agent bootstrap and evolution. The packaged decision core
> and rule references are normative; the manifesto is their human-facing map.
> The [capability matrix](docs/capabilities.md) distinguishes implemented,
> initial, and roadmap behavior.

An executable architecture standard for projects created and evolved by coding
agents.

This repository is not a fixed directory template. It provides the protocol and
tools an agent needs to discover the smallest justified architecture for a
project, materialize it from current knowledge, and protect it as the product
evolves.

## Primary objective

> An agent must be able to create, modify, and evolve a project autonomously
> within the boundaries decided by the team. The repository must provide enough
> context, policies, and validation for the agent to determine what it may do,
> where the change belongs, and how to prove the result conforms—without human
> intervention unless the request requires a product, risk, ownership, or
> authority decision that has not yet been defined. The repository must also
> organize and provide the minimum sufficient context for each task efficiently,
> progressively, and traceably, so the agent can quickly locate the relevant
> domain, ownership, contracts, decisions, dependencies, code, and tests without
> indiscriminate loading or conversational memory.

Autonomy is the default behavior. Human intervention is an exceptional
escalation when the repository does not contain enough authority for a material
decision; it is not a routine development step.

Context access is part of the architecture. The repository provides a small
entry point and lets the agent expand through ownership, dependencies, and
concrete evidence. More context is not necessarily better: relevant context
should arrive when the task requires it.

Long-running execution uses content-bound checkpoints so compaction, handoff,
or restart cannot silently discard the objective, invariants, decisions,
deviations, test evidence, risks, or next objective. Resumption reloads the
unchanged original plan together with the latest durable state.

## What is included

- [`MANIFESTO.md`](MANIFESTO.md): human-facing purpose, enforcement model, and
  map of the canonical sources.
- [`agent-core.md`](src/agentic_architecture_kit/data/norms/agent-core.md): the
  complete preventive context an implementation agent reads before deciding
  structure.
- [`portable-rules.md`](src/agentic_architecture_kit/data/norms/portable-rules.md):
  validator-owned norms loaded progressively through findings.
- [`docs/team-guide.md`](docs/team-guide.md): human guide for understanding,
  reviewing, and governing the artifacts created by the kit.
- [`docs/capabilities.md`](docs/capabilities.md): honest implementation and
  roadmap matrix for the reference tools.
- [`docs/github-governance.md`](docs/github-governance.md): required CODEOWNERS,
  review, and protected-branch controls that cannot be proven locally.
- [`docs/releasing.md`](docs/releasing.md): package release and PyPI trusted
  publishing procedure for kit maintainers.
- [`docs/create-project-from-zero.md`](docs/create-project-from-zero.md): the
  web rendition of the operational procedure bundled as `aak guide bootstrap`.
- [`docs/adapter-development.md`](docs/adapter-development.md): compact contract,
  packaging, and test guide bundled as `aak guide adapter-development`.
- [`docs/pipeline.md`](docs/pipeline.md): end-to-end CI integration from adapter
  execution and base comparison through retained evidence and merge protection,
  bundled as `aak guide pipeline`.
- [`docs/long-running-execution.md`](docs/long-running-execution.md): durable
  checkpoint, test-evidence, and resume protocol for work spanning contexts.
- [`src/agentic_architecture_kit/`](src/agentic_architecture_kit/): versioned
  Python distribution containing the CLI, operational guides, portable rules,
  schemas, templates, and built-in technology adapters.
- [`tests/`](tests/): conformance suite for the distributed package.
- [`examples/`](examples/): consumer repositories that exercise the installed
  rules without vendoring the implementation.

## Creating a project

1. Give the agent write access to the target project directory and access to the
   package registry, or provide an offline export of the pinned kit version.
2. Provide the product objective, known requirements, and constraints.
3. Require it to run `aak core` and `aak guide bootstrap` from that version and
   read both completely before initialization or the first modification.
4. The agent discovers current capabilities, hosts, and boundaries before
   creating structure.
5. It pins and executes a published kit version without copying its
   implementation into the project.
6. It adapts the templates to declare the project's actual architecture.
7. It runs the project's build and tests and validates the resulting
   architecture.

## Copy-paste prompts for coding agents

The agent does not need this source repository. Give it write access to the
target directory and package-registry access, replace the bracketed values, and
send the appropriate prompt.

### Create a new project

```text
Project directory: <PROJECT_DIRECTORY>
Product objective: <PRODUCT_OBJECTIVE>
Known requirements and constraints: <KNOWN_CONSTRAINTS>
Repository CODEOWNER: <CODEOWNER>

Use Agentic Architecture Kit 0.5.0 to create and govern this project.

Before creating or modifying files:

1. Run these commands and read both outputs completely:

   uvx --from agentic-architecture-kit==0.5.0 aak core
   uvx --from agentic-architecture-kit==0.5.0 aak guide bootstrap

2. Treat that version-matched guidance as authoritative for architecture
   decisions. Do not rely on a remembered or copied repository structure.

3. Classify available information as KNOWN, ASSUMED, or UNKNOWN. Propose the
   smallest architecture justified by current evidence. Do not create modules,
   projects, abstractions, directories, or dependencies for hypothetical needs.

4. Before materializing architecture, ask me only for unresolved decisions that
   would materially affect product behavior, risk, ownership, runtime,
   persistence, deployment, or granted authority.

5. Once those decisions are resolved, use `aak init` from the pinned
   distribution with the appropriate adapter, CODEOWNER, and authority mode.
   Create only applicable project-owned contracts and context; do not copy the
   AAK implementation or an example structure into this project.

6. Run `aak validate --fail-on-review` immediately after declaring the minimum
   architecture and before creating product implementation. Follow a finding's
   packaged normative reference when needed. An unresolved reference is a
   failure, not permission to infer the rule.

7. Implement in small verified steps. Run the project's build and tests and the
   architecture gate again before declaring completion. Persist enough project
   context that another agent can continue without this conversation.

While working, explain the current AAK step, discovered facts, decisions,
planned files, validation results, and any unresolved material question.
```

### Adopt AAK in an existing project

```text
Repository directory: <PROJECT_DIRECTORY>
Change objective: <CHANGE_OBJECTIVE>
Known requirements and constraints: <KNOWN_CONSTRAINTS>
Repository CODEOWNER: <CODEOWNER>

Use Agentic Architecture Kit 0.5.0 before making the first project change.

1. Run and read completely:

   uvx --from agentic-architecture-kit==0.5.0 aak core
   uvx --from agentic-architecture-kit==0.5.0 aak guide bootstrap

2. Preview adoption without writing files:

   uvx --from agentic-architecture-kit==0.5.0 aak adopt \
     --root "<PROJECT_DIRECTORY>" \
     --codeowner <CODEOWNER> \
     --ci github \
     --dry-run

3. Explain the observed architecture, proposed policy, planned files, and every
   `requiredActions` item. Do not treat observed structure as automatic
   architectural approval.

4. Ask me only for unresolved material product, risk, ownership, runtime,
   persistence, deployment, or authority decisions. Then apply the same
   `aak adopt` command without `--dry-run`.

5. Preserve existing files and workflows. Never invent module contracts,
   waivers, or semantic approvals. Complete semantic artifacts only from actual
   project evidence and authorized decisions.

6. Run the project's build and tests and `aak validate --fail-on-review` before
   completion. Explain nonzero adoption or validation results as actionable
   findings rather than hiding them or weakening policy.
```

## Distribution and project-owned payload

Portable code, operational agent guides, schemas, the rule catalog, and neutral
templates are published together as `agentic-architecture-kit`. A consumer pins
the exact version in `.agentic/toolchain.json` and runs it with `uvx` or `pipx`:

```bash
uvx --from agentic-architecture-kit==0.5.0 aak core
uvx --from agentic-architecture-kit==0.5.0 aak guide bootstrap
uvx --from agentic-architecture-kit==0.5.0 aak validate --fail-on-review
```

The agent does not need access to this source checkout. The pinned distribution
contains the preventive core, operational guides, rules, schemas, templates,
adapters, and validation engine required for bootstrap and later evolution.

Only project-owned decisions and context live in the consumer repository:

```text
AGENTS.md
architecture/system-overview.md
architecture/decisions/
domain/global-invariants.md
.agentic/toolchain.json
.agentic/policies/architecture/project-policy.json
.agentic/policies/architecture/waivers.json
.agentic/policies/architecture/authorities.json
.agentic/policies/architecture/reviews.json
.github/CODEOWNERS
{actual-module-root}/AGENTS.md
{actual-module-root}/module.contract.yml
```

Only applicable artifacts are created. Empty directories, speculative
abstractions, technical modules, and assemblies without a current enforceable
boundary are prohibited.

The optional browser interface, AAK Studio, installs with the `ui` extra at the
same version and starts with `aak studio`; a plain installation stays CLI-only.
See [`docs/studio.md`](docs/studio.md):

```bash
pip install "agentic-architecture-kit[ui]==0.5.0"
aak studio
```

For disconnected environments, `aak export-offline --output <directory>`
creates an explicit versioned snapshot containing the same code, guides,
schemas, rules, and templates with a SHA-256 manifest. That export is an
operational exception, not the default adoption model.

## Adopting AAK in an existing project

Run the adoption preview from the existing repository root before modifying the
project. It observes the current Python or SDK-style .NET structure and reports
every file it would add, the proposed policy, CI integration, validation result,
and semantic work that still requires a real decision:

```bash
uvx --from agentic-architecture-kit==0.5.0 aak adopt \
  --root . \
  --codeowner @your-org/architecture \
  --ci github \
  --dry-run
```

Review the JSON plan, then apply the same command without `--dry-run`:

```bash
uvx --from agentic-architecture-kit==0.5.0 aak adopt \
  --root . \
  --codeowner @your-org/architecture \
  --ci github
```

For a single-owner repository, add `--authority-mode solo-maintainer` and use
that maintainer as `--codeowner`. `aak adopt` refuses a dirty worktree unless
`--allow-dirty` is explicit. It preserves existing files and workflows, so
re-running it is safe; an existing workflow without the AAK gate is reported
for integration instead of being overwritten.

The command automates the mechanical bootstrap: governance records, observed
policy proposal, optional GitHub Actions gate, strict validation, and the
context index. It exits nonzero when conformance or semantic work remains and
lists that work under `requiredActions`. It never fabricates module contracts,
local `AGENTS.md` content, waivers, or semantic approvals. Complete those items
from actual project knowledge. Route implementation through
`aak guide implement-change` and create contracts through
`aak guide module-contract-authoring-prompt`. Create or reconcile policy through
`aak guide project-policy-authoring-prompt`, and create or maintain ADRs,
invariants, overviews, and routers through
`aak guide architecture-context-authoring-prompt`; the user supplies product
meaning and architectural intent, not artifact syntax. Run the project build and tests, and rerun
`aak validate --fail-on-review` before merging.

## Verifying the kit

Python 3.9 or later is required. The kit has no third-party runtime dependency.

```bash
python3 -m pip install --no-deps -e .
python3 -m unittest discover -s tests -v
aak --help
aak validate --fail-on-review
aak core
aak guide
aak guide architecture-context-authoring-prompt
aak guide bootstrap
aak guide github-governance
aak guide implement-change
aak guide long-running-execution
aak guide module-contract-authoring-prompt
aak guide pipeline
aak guide project-policy-authoring-prompt
aak guide project-rule-authoring-prompt
aak guide semantic-code-intelligence
aak checkpoint status --task-id TASK-123 --plan docs/original-plan.md
aak guide waiver-authoring-prompt
aak template
aak template AGENTS.md
aak adopt --help
aak explain DEP001
aak context index
aak context status
aak context locate "architecture validation"
aak validate --root examples/dotnet-valid
```

For lower-level or new-project initialization, `aak init` creates governance
files and writes an observed `project-policy.json` proposal without running the
complete adoption workflow:

```bash
uvx --from agentic-architecture-kit==0.5.0 aak init --root . --codeowner @your-org/architecture
```

For a repository maintained by one person, declare that constraint honestly
instead of configuring an impossible self-review requirement:

```bash
uvx --from agentic-architecture-kit==0.5.0 aak init --root . \
  --codeowner @your-user --authority-mode solo-maintainer
```

Solo-maintainer reviews use a durable GitHub maintainer-attestation URL. They do
not claim that approving one's own pull request is independent review.

For an empty repository, select the known technology explicitly with
`--adapter dotnet` or `--adapter python`. The observed proposal is a starting
point, not approval of every discovered boundary: review it and remove accidental
or unjustified structure before implementation.

The reference implementation supports SDK-style .NET and Python projects. See
[`examples/dotnet-valid/`](examples/dotnet-valid/) for a conforming repository
and [`examples/dotnet-invalid/`](examples/dotnet-invalid/) for an intentional
source-level architecture failure inside a single assembly.

## License

Agentic Architecture Kit is licensed under the
[Apache License 2.0](LICENSE) (`Apache-2.0`).
