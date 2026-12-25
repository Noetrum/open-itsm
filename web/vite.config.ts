/// <reference types="vitest/config" />
import tailwindcss from "@tailwindcss/vite";
import react from "@vitejs/plugin-react";
import { fileURLToPath } from "node:url";
import { defineConfig } from "vite";

const apiUrl = process.env.NOETRUM_API_URL ?? "http://localhost:5080";

// In development the API (and /app-config.json) is proxied, so the browser only ever talks to one origin and the API
// needs no CORS policy. Keycloak must match the noetrum-web client's redirect URIs (port 5173).
export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: { "@": fileURLToPath(new URL("./src", import.meta.url)) },
  },
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      "/api": { target: apiUrl, changeOrigin: false },
      "/app-config.json": { target: apiUrl, changeOrigin: false },
    },
  },
  build: {
    sourcemap: true,
  },
  test: {
    projects: [
      {
        extends: true,
        test: {
          name: "web",
          environment: "jsdom",
          include: ["src/**/*.test.{ts,tsx}"],
          setupFiles: ["src/test/setup.ts"],
          restoreMocks: true,
        },
      },
      "packages/*",
    ],
  },
});
