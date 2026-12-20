import "./styles/app.css";
import { App } from "./app";
import { createTransport } from "./api/transport";
import { ensureWebKernel } from "./kernel/webKernel";

const embedded = window.__NYANDESK_HOST__ !== undefined;
const transport = createTransport();
const app = new App(transport);

function startApp(): void {
  window.addEventListener("hashchange", () => {
    app.handleHashChange();
  });

  // External links must never replace the embedded app; hand them to the host browser.
  document.addEventListener("click", (event) => {
    const target = event.target;
    if (!(target instanceof Element)) {
      return;
    }
    const anchor = target.closest("a[href^='http']");
    if (!(anchor instanceof HTMLAnchorElement)) {
      return;
    }
    event.preventDefault();
    void app.openUrl(anchor.href);
  });

  document.documentElement.dataset.mode = embedded ? "host" : "remote";

  void app.bootstrap();
}

if (transport.requiresWebKernel) {
  void ensureWebKernel()
    .then((result) => {
      if (result === "ready") {
        startApp();
      }
    })
    .catch(() => {
      // The gate has already rendered the error and retry screen.
    });
} else {
  startApp();
}
