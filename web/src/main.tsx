import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { initUserManager, silentCallbackPath } from "./auth/userManager";
import { loadConfig } from "./config";
import { setDocsBaseUrl } from "./help/helpTopics";
import { loadLanguage } from "./i18n/i18n";
import { preferredLanguage, readLanguage } from "./i18n/languages";
import "./index.css";

async function start(root: HTMLElement): Promise<void> {
  const config = await loadConfig();
  setDocsBaseUrl(config.docsBaseUrl);
  const userManager = initUserManager(config);

  if (window.location.pathname === silentCallbackPath) {
    // Hidden iframe used to renew the session; it hands the result to the main window and renders nothing.
    await userManager.signinSilentCallback();
    return;
  }

  // Without its language file the app still works, in English.
  await loadLanguage(readLanguage() ?? preferredLanguage()).catch(() => undefined);
  // After the language, so text made when a module loads is translated too. Nothing above may import the app's pages.
  const { App } = await import("./App");
  createRoot(root).render(
    <StrictMode>
      <App />
    </StrictMode>,
  );
}

const root = document.getElementById("root");
if (root === null) throw new Error("index.html is missing #root.");
start(root).catch((error: unknown) => {
  // textContent, never innerHTML: the message may echo server or URL content.
  root.textContent = `Noetrum couldn't start: ${error instanceof Error ? error.message : String(error)}`;
});
