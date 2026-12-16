# Report browsing

Report browsing reads a validation report that AAK already produced and helps
a person find and inspect its findings. It never decides whether a rule passes.

## Vocabulary

- **Report**: the JSON written by `aak validate --format json`.
- **Finding**: one entry of the report's `results`.
- **Unresolved finding**: a finding whose status is `FAIL` or `REVIEW_REQUIRED`.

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
