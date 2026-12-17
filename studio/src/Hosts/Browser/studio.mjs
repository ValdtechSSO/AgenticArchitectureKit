// AAK Studio's browser side, imported with [JSImport] (module "studio.browser"). It reads the files the user chooses,
// remembers the language, and talks to the `aak studio` bridge that served the page. Reports opened from disk never leave
// the page, and nothing is stored but the language.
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

// The bridge puts its per-session secret in the address fragment, which the browser never sends anywhere. It stays in this
// module's memory only.
const sessionToken = new URLSearchParams(location.hash.slice(1)).get("session") ?? "";

export function hasBridge() {
  return sessionToken.length > 0;
}

/** Calls the bridge API on the page's own origin. done(status, text, failure): failure is "", "network" or "timeout". */
export function api(method, path, body, done) {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), 15000);
  const options = { method, headers: { Authorization: `Bearer ${sessionToken}` }, signal: controller.signal, cache: "no-store" };
  if (body) {
    options.headers["Content-Type"] = "application/json";
    options.body = body;
  }
  fetch(new URL(`api/v1${path}`, document.baseURI), options).then(
    response => response.text().then(text => { clearTimeout(timer); done(response.status, text, ""); }),
    error => { clearTimeout(timer); done(0, "", error?.name === "AbortError" ? "timeout" : "network"); });
}

export function after(milliseconds, callback) {
  setTimeout(callback, milliseconds);
}

export function copyText(text) {
  navigator.clipboard?.writeText(text).catch(() => { });
}
