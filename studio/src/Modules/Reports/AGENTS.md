# Reports module

Read `module.contract.yml` and `domain/contexts/report-browsing.md`. Report
reading and finding selection belong here, under `Features/ReportBrowsing`;
comparing two reports belongs under `Features/ReportComparison`; mapping the
engine's architecture view belongs under `Features/ArchitectureMap`; reading
checkpoint evidence of long-running tasks belongs under `Features/TaskEvidence`;
showing review and waiver records belongs under `Features/GovernanceRecords`.
Keep this library free of browser, UI, and network dependencies; it must not
reference the browser host. Never re-evaluate an AAK rule: read the engine's
structured output as it is.

Test with `dotnet test tests/AakStudio.Reports.Tests` from `studio/`.
