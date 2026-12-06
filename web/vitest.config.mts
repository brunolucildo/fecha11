import path from "node:path";
import { fileURLToPath } from "node:url";
import { defineConfig } from "vitest/config";
import react from "@vitejs/plugin-react";

const dirname = path.dirname(fileURLToPath(import.meta.url));

export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: {
      "@": path.resolve(dirname, "."),
    },
  },
  test: {
    environment: "jsdom",
    setupFiles: ["./vitest.setup.ts"],
    // Exclui os testes E2E (Playwright, `web/e2e/**`) — rodam via
    // `npx playwright test`, não via Vitest (nomes `*.spec.ts` colidiriam).
    exclude: ["**/node_modules/**", "**/dist/**", "e2e/**"],
  },
});
