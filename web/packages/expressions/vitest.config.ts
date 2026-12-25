import { defineConfig } from "vitest/config";

export default defineConfig({
  test: {
    name: "expressions",
    environment: "node",
    include: ["test/**/*.test.ts"],
  },
});
