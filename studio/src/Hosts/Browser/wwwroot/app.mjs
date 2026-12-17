import { open } from "./browser/AakStudio.Browser.mjs";

try {
  const app = await open();
  app.start();
  document.documentElement.dataset.studioReady = "true";
} catch (error) {
  // NetWasm needs Chromium 137, Firefox 131 or Safari 18.4 (WebAssembly exnref and SIMD).
  document.getElementById("app").textContent = "This browser cannot run AAK Studio: " + error;
  document.documentElement.dataset.studioReady = "error";
  throw error;
}
