import { expect, test, type Page } from "@playwright/test";

/**
 * E2E da spec 0033 (vagas já preenchidas): front real → API real → banco real,
 * nada mockado. O organizador cria uma partida com 15 vagas e 8 já confirmados
 * (incluindo ele), vê "7 vagas abertas" antes de enviar e, depois, a API
 * confirma `availableSlots` 7 na ocorrência e `prefilledSlots` 8 ao organizador.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";

test.describe.configure({ mode: "serial", timeout: 90_000 });

function localDateTimeInDays(days: number, hour: number): string {
  const date = new Date();
  date.setDate(date.getDate() + days);
  date.setHours(hour, 0, 0, 0);
  const pad = (value: number) => String(value).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

async function registerAndConfirm(page: Page, email: string) {
  await page.goto("/cadastro");
  await page.getByLabel("Nome completo").fill("Organizador Vagas");
  await page.getByLabel("E-mail").fill(email);
  await page.getByLabel("Senha", { exact: true }).fill(PASSWORD);
  await page.getByLabel("Confirmar senha").fill(PASSWORD);
  await page.getByRole("button", { name: "Criar conta" }).click();
  await expect(page).toHaveURL(
    `/verifique-seu-email?email=${encodeURIComponent(email)}`,
    { timeout: 15_000 },
  );

  let link = "";
  await expect(async () => {
    const response = await page.request.get(
      `${API_URL}/api/v1/dev/last-email?to=${encodeURIComponent(email)}`,
    );
    expect(response.ok()).toBeTruthy();
    link = ((await response.json()) as { confirmationLink: string })
      .confirmationLink;
    expect(link).toBeTruthy();
  }).toPass({ timeout: 30_000 });

  await page.goto(link);
  await expect(page.getByTestId("confirmar-email-status")).toContainText(
    "conta verificada",
    { timeout: 15_000, ignoreCase: true },
  );
}

test("organizador cria com 15 vagas e 8 já confirmados: vê 7 vagas abertas e a API confirma", async ({
  page,
}) => {
  const email = `vagas-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
  await registerAndConfirm(page, email);

  await page.goto("/login");
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(PASSWORD);
  await page.getByTestId("login-submit").click();
  await expect(page).toHaveURL("/perfil", { timeout: 15_000 });

  await page.goto("/partidas/criar");
  await expect(page.getByTestId("criar-partida-form")).toBeVisible();

  await page
    .getByTestId("criar-partida-name-input")
    .fill(`Pelada Vagas ${Date.now()}`);
  await page
    .getByTestId("criar-partida-sport-category-select")
    .selectOption("Society");
  await page
    .getByTestId("criar-partida-competition-level-select")
    .selectOption("Recreativo");
  await page.getByTestId("criar-partida-is-free-checkbox").check();
  await page
    .getByTestId("criar-partida-approval-mode-select")
    .selectOption("Automatic");
  await page
    .getByTestId("criar-partida-start-date-input")
    .fill(localDateTimeInDays(30, 19).slice(0, 10));
  await page
    .getByTestId("criar-partida-start-time-input")
    .fill(localDateTimeInDays(30, 19).slice(11, 16));
  await page.getByTestId("criar-partida-duration-select").selectOption("60");
  await page.getByTestId("criar-partida-total-capacity-input").fill("15");
  await page.getByTestId("criar-partida-minimum-players-input").fill("5");
  await page.getByTestId("criar-partida-prefilled-slots-input").fill("8");
  await expect(page.getByTestId("criar-partida-open-slots")).toHaveText(
    "7 vagas abertas",
  );
  await page
    .getByTestId("criar-partida-address-street-input")
    .fill("Rua das Flores, 100");
  await page
    .getByTestId("criar-partida-address-neighborhood-input")
    .fill("Centro");
  await page.getByTestId("criar-partida-address-city-input").fill("São Paulo");
  await page.getByTestId("criar-partida-address-state-select").click();
  await page
    .getByTestId("criar-partida-address-state-select-option-SP")
    .click();
  await page
    .getByTestId("criar-partida-address-zip-code-input")
    .fill("01310100");

  const created = page.waitForResponse(
    (response) =>
      response.url().endsWith("/api/v1/matches") &&
      response.request().method() === "POST",
  );
  await page.getByTestId("criar-partida-submit").click();
  const createdResponse = await created;
  expect(createdResponse.status()).toBe(201);
  const matchId = ((await createdResponse.json()) as { id: string }).id;
  await expect(page.getByTestId("criar-partida-success")).toBeVisible({
    timeout: 15_000,
  });

  const login = await page.request.post(`${API_URL}/api/v1/auth/login`, {
    data: { email, password: PASSWORD },
  });
  expect(login.ok()).toBeTruthy();
  const { accessToken } = (await login.json()) as { accessToken: string };

  const details = await page.request.get(
    `${API_URL}/api/v1/matches/${matchId}`,
    { headers: { Authorization: `Bearer ${accessToken}` } },
  );
  expect(details.status()).toBe(200);
  const body = (await details.json()) as Record<string, unknown>;
  expect(body, "API deve devolver prefilledSlots (código novo)").toHaveProperty(
    "prefilledSlots",
  );
  expect(body.prefilledSlots).toBe(8);
  expect(body.availableSlots).toBe(7);
  // Detalhe: ocupadas = confirmadas + externas ("8 de 15") e 7 vagas vazias.
  await page.goto(`/matches/${matchId}`);
  await expect(page.getByTestId("match-details-confirmed-count")).toHaveText(
    "8 de 15 confirmados",
    { timeout: 15_000 },
  );
  await expect(page.getByTestId("match-details-filled-slot")).toHaveCount(8);
  await expect(page.getByTestId("match-details-empty-slot")).toHaveCount(7);
  await expect(page.getByTestId("match-details-missing-count")).toHaveText(
    "faltam 7",
  );
});
