import type { Page } from "@playwright/test";

/**
 * Os filtros completos, o raio e a ordenação de `/explorar` ficam numa folha
 * recolhível (redesenho da spec 0032). Estes auxiliares abrem/fecham a folha
 * para quem precisa interagir com `match-filters-*`, `explorar-radius-select`
 * e `explorar-sort-select`. Fechar é necessário: a folha aberta cobre a tela.
 */
export async function openFilters(page: Page): Promise<void> {
  const toggle = page.getByTestId("explorar-filters-toggle");
  if ((await toggle.getAttribute("aria-expanded")) !== "true") {
    await toggle.click();
  }
}

export async function closeFilters(page: Page): Promise<void> {
  const toggle = page.getByTestId("explorar-filters-toggle");
  if ((await toggle.getAttribute("aria-expanded")) === "true") {
    await page.getByTestId("explorar-filters-close").click();
  }
}
