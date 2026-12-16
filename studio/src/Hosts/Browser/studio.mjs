// AAK Studio's browser side, imported with [JSImport] (module "studio.browser"). It reads the files the user chooses and
// remembers the language; reports never leave the page and are never stored.
const LANGUAGE_KEY = "aak-studio.language";

export function readReport(inputId, done) {
  const input = document.getElementById(inputId);
  const file = input?.files?.[0];
  if (!file) return;
  file.text().then(
    text => { done(file.name, text, ""); input.value = ""; },
    error => { done(file.name, "", String(error)); input.value = ""; });
}

export function getLanguage() {
  let stored = null;
  try { stored = localStorage.getItem(LANGUAGE_KEY); } catch { }
  const language = stored ?? (navigator.language?.toLowerCase().startsWith("es") ? "es" : "en");
  document.documentElement.lang = language === "es" ? "es" : "en";
  return document.documentElement.lang;
}

export function setLanguage(language) {
  document.documentElement.lang = language;
  try { localStorage.setItem(LANGUAGE_KEY, language); } catch { }
}

export function now() {
  return performance.now();
}
