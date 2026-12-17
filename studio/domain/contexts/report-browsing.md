# Report browsing

Report browsing reads a validation report that AAK already produced and helps
a person find and inspect its findings. It never decides whether a rule passes.

## Vocabulary

- **Report**: the JSON written by `aak validate --format json`.
- **Finding**: one entry of the report's `results`.
- **Unresolved finding**: a finding whose status is `FAIL` or `REVIEW_REQUIRED`.
- **Comparison**: an earlier and a later report and every change between their
  findings: appeared, disappeared, status changed, unchanged, or uncertain.
- **Pairing**: deciding that a finding in each report is the same one, by an
  identical review fingerprint or by being the only finding with that rule and
  scope (or the only one with identical content).
- **Architecture snapshot**: the declared owners, projects and permissions and
  the observed dependencies with their provenance, as `aak context architecture`
  prints them, with the inputs (revision, policy digest, observation digest)
  they were taken from.
- **Unattributed dependency**: an observed dependency that the engine could not
  attribute to a single declared module or host.
- **Task timeline**: the checkpoints of one long-running task, as
  `aak checkpoint history` prints them, with the task's verification against
  the original plan its chain records.
- **Governance record**: a semantic review or waiver declared in the
  repository, shown with the state the engine gave it in a fresh validation:
  applied, stale, needing justification, invalid, or applying to nothing.
- **Draft**: a review template or waiver record prepared for the authority to
  complete. A draft is never an approval.

## Invariants

### Counts match the CLI

The counts shown for a report are the report's own `summary`, and a report is
opened only when that summary agrees with the statuses of its results. A report
that disagrees is rejected as modified or truncated.

### Imported content is shown as text

Rule identifiers, scopes, messages, references, and evidence are shown exactly
as AAK wrote them and are never interpreted as markup or instructions.

### Reports stay in the browser

A report opened from disk is read only in the page. It is not uploaded, stored,
or sent to any service.

### Comparison never invents a match

Two findings are paired only by an identical review fingerprint that is unique
on both sides, or by being the single candidate of their rule and scope (or the
single one with identical message and evidence) on both sides. Anything else is
shown as uncertain with every candidate, and no change is claimed for it.

### The architecture map never judges a dependency

The map shows what policy declares and what the adapter observed, each with its
provenance. Whether a dependency is allowed comes only from findings of
`aak validate`; unattributed dependencies stay visible apart.

### Findings link to dependencies only from identical inputs

A finding is linked to a dependency only when its report has the snapshot's
policy and observation digests and its own evidence names that dependency. A
report from other inputs, or a snapshot older than the repository, links
nothing until the view is refreshed.

### Task evidence is shown as recorded

A task timeline shows only recorded checkpoint evidence. A missing or changed
plan, changes without a resume, tests that did not pass, invariants not known to
hold and open risks are always shown. Reading a task never writes a resume
receipt, and nothing claims that an agent is working now.

### Drafts never approve

Review and waiver states come only from the engine: a stale review keeps its
subject pending and a waived finding stays `WAIVED`. AAK Studio prepares drafts
to copy and never writes, approves or merges a review or waiver; a waiver draft
cites a decision that does not exist until the authority replaces it.
