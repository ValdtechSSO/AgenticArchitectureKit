// AAK Studio's browser side, imported with [JSImport] (module "studio.browser"). It only reads the file the user chose;
// the report never leaves the page.
export function readReport(inputId, done) {
  const input = document.getElementById(inputId);
  const file = input?.files?.[0];
  if (!file) return;
  file.text().then(
    text => { done(file.name, text, ""); input.value = ""; },
    error => { done(file.name, "", String(error)); input.value = ""; });
}

export function now() {
  return performance.now();
}
