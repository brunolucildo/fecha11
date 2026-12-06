import { expect, test } from "@playwright/test";

/**
 * E2E mínimo do caminho feliz (Fatia 3, `.plans/0001-project-foundation-plan.md`):
 * front → API real (`GET /api/v1/health`) → banco real (Postgres via Docker).
 * Nada aqui é mockado — ver `web/e2e/README.md` para os pré-requisitos.
 */
test("mostra que o banco de dados está conectado", async ({ page }) => {
  await page.goto("/health");

  const status = page.getByTestId("health-status");

  await expect(status).toContainText("banco de dados está conectado", {
    timeout: 15_000,
  });
});
