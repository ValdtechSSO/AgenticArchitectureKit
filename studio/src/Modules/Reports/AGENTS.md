# Reports module

Read `module.contract.yml` and `domain/contexts/report-browsing.md`. Report
reading and finding selection belong here, under `Features/ReportBrowsing`;
comparing two reports belongs under `Features/ReportComparison`.
Keep this library free of browser, UI, and network dependencies; it must not
reference the browser host. Never re-evaluate an AAK rule: read the engine's
structured output as it is.

Test with `dotnet test tests/AakStudio.Reports.Tests` from `studio/`.
