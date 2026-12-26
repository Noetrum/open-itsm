import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { RouterProvider } from "@tanstack/react-router";
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { ApiError } from "./api/client";
import { AuthProvider } from "./auth/AuthProvider";
import { initUserManager, silentCallbackPath } from "./auth/userManager";
import { loadConfig } from "./config";
import { setDocsBaseUrl } from "./help/helpTopics";
import "./index.css";
import { router } from "./routes/router";

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      // Client errors (403, 404, ...) won't fix themselves; only retry transient failures.
      retry: (failures, error) => failures < 2 && !(error instanceof ApiError && error.status < 500),
    },
  },
});

async function start(root: HTMLElement): Promise<void> {
  const config = await loadConfig();
  setDocsBaseUrl(config.docsBaseUrl);
  const userManager = initUserManager(config);

  if (window.location.pathname === silentCallbackPath) {
    // Hidden iframe used to renew the session; it hands the result to the main window and renders nothing.
    await userManager.signinSilentCallback();
    return;
  }

  createRoot(root).render(
    <StrictMode>
      <AuthProvider>
        <QueryClientProvider client={queryClient}>
          <RouterProvider router={router} />
        </QueryClientProvider>
      </AuthProvider>
    </StrictMode>,
  );
}

const root = document.getElementById("root");
if (root === null) throw new Error("index.html is missing #root.");
start(root).catch((error: unknown) => {
  // textContent, never innerHTML: the message may echo server or URL content.
  root.textContent = `Noetrum couldn't start: ${error instanceof Error ? error.message : String(error)}`;
});
