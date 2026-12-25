import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { RouterProvider } from "@tanstack/react-router";
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { ApiError } from "./api/client";
import { AuthProvider } from "./auth/AuthProvider";
import { silentCallbackPath, userManager } from "./auth/userManager";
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

if (window.location.pathname === silentCallbackPath) {
  // Hidden iframe used to renew the session; it hands the result to the main window and renders nothing.
  void userManager.signinSilentCallback();
} else {
  const root = document.getElementById("root");
  if (root === null) throw new Error("index.html is missing #root.");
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
