import "./styles/app.css";
import { App } from "./app";
import { createHostClient } from "./api/host";
import { createRemoteClient } from "./api/remote";

const embedded = window.__NYANDESK_HOST__ !== undefined;
const app = new App(embedded ? createHostClient() : createRemoteClient());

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
