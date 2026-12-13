import { expect, test, type Page } from "@playwright/test";

/**
 * E2E da criação de partida (Tester, Fatia 3 da
 * `.plans/0006-match-creation-plan.md`): front real → back real → banco real,
 * igual a `e2e/login.spec.ts` — nada mockado. A conta de organizador é criada
 * pelo próprio fluxo de cadastro + confirmação (`GET /api/v1/dev/last-email`
 * para o link, `FakeVerificationEmailSender`), depois entra pelo login real.
 *
 * O sucesso é verificado no estado renderizado a partir do `201` do back
 * (`data-testid="criar-partida-success"`). Não há tela de listagem/detalhes
 * nesta spec, então o teste não navega para lugar nenhum depois do sucesso.
 *
 * O caso de "endereço não encontrado" (`400 address-not-geocoded`) não é
 * coberto aqui: em `Development` o `FakeAddressGeocoder` sempre devolve
 * sucesso — esse caminho fica no Vitest (`tests/criar-partida.test.tsx`).
 *
 * Serial (`mode: "serial"`) para não estourar os rate limits por IP
 * (`AuthEndpoints` e `MatchMutations`).
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const FRONT_ORIGIN = `http://localhost:${process.env.E2E_WEB_PORT ?? "3000"}`;
const PASSWORD = "Senha@123";

test.describe.configure({ mode: "serial", timeout: 90_000 });

function uniqueEmail() {
  return `organizador-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

/** Data/hora local (formato de `<input type="datetime-local">`) a N dias no futuro. */
function localDateTimeInDays(days: number, hour: number): string {
  const date = new Date();
  date.setDate(date.getDate() + days);
  date.setHours(hour, 0, 0, 0);
  const pad = (value: number) => String(value).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

async function registerViaUi(page: Page, email: string) {
  await page.goto("/cadastro");
  await page.getByLabel("Nome completo").fill("Organizador Teste");
  await page.getByLabel("E-mail").fill(email);
  await page.getByLabel("Senha", { exact: true }).fill(PASSWORD);
  await page.getByLabel("Confirmar senha").fill(PASSWORD);
  await page.getByRole("button", { name: "Criar conta" }).click();
  await expect(page).toHaveURL(
    `/verifique-seu-email?email=${encodeURIComponent(email)}`,
    { timeout: 15_000 },
  );
}

async function confirmViaLastEmail(page: Page, email: string) {
  let confirmationLink = "";
  await expect(async () => {
    const response = await page.request.get(
      `${API_URL}/api/v1/dev/last-email?to=${encodeURIComponent(email)}`,
    );
    expect(response.ok()).toBeTruthy();
    const body = (await response.json()) as { confirmationLink: string };
    expect(body.confirmationLink).toBeTruthy();
    confirmationLink = body.confirmationLink;
  }).toPass({ timeout: 30_000 });

  await page.goto(confirmationLink);
  await expect(page.getByTestId("confirmar-email-status")).toContainText(
    "conta verificada",
    { timeout: 15_000, ignoreCase: true },
  );
}

async function loginViaUi(page: Page, email: string) {
  await page.goto("/login");
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(PASSWORD);
  await page.getByTestId("login-submit").click();
  await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
}

// Conta verificada compartilhada pelos testes em série (criada uma vez).
let organizerEmail = "";

test.beforeAll(async ({ browser }) => {
  organizerEmail = uniqueEmail();
  const context = await browser.newContext();
  const page = await context.newPage();
  await registerViaUi(page, organizerEmail);
  await confirmViaLastEmail(page, organizerEmail);
  await context.close();
});

test.describe("criação de partida — caminho feliz", () => {
  test("organizador logado chega ao formulário pelo perfil, cria a partida e vê o estado de sucesso", async ({
    page,
  }) => {
    await loginViaUi(page, organizerEmail);

    await page.getByTestId("criar-partida-link").click();
    await expect(page).toHaveURL("/partidas/criar", { timeout: 15_000 });
    await expect(page.getByTestId("criar-partida-form")).toBeVisible();

    const matchName = `Pelada E2E ${Date.now()}`;

    await page.getByTestId("criar-partida-name-input").fill(matchName);
    await page
      .getByTestId("criar-partida-description-textarea")
      .fill("Partida de teste automatizado.");
    await page
      .getByTestId("criar-partida-sport-category-select")
      .selectOption("Futsal");
    await page
      .getByTestId("criar-partida-competition-level-select")
      .selectOption("Recreativo");
    await page.getByTestId("criar-partida-min-age-input").fill("18");
    await page.getByTestId("criar-partida-max-age-input").fill("45");
    await page.getByTestId("criar-partida-price-input").fill("25.50");
    await page
      .getByTestId("criar-partida-approval-mode-select")
      .selectOption("Manual");
    await page
      .getByTestId("criar-partida-additional-instructions-textarea")
      .fill("Chegar 10 minutos antes.");
    await page
      .getByTestId("criar-partida-start-date-input")
      .fill(localDateTimeInDays(30, 19).slice(0, 10));
    await page
      .getByTestId("criar-partida-start-time-input")
      .fill(localDateTimeInDays(30, 19).slice(11, 16));
    await page.getByTestId("criar-partida-duration-select").selectOption("60");
    await page.getByTestId("criar-partida-total-capacity-input").fill("10");
    await page.getByTestId("criar-partida-minimum-players-input").fill("5");
    await page
      .getByTestId("criar-partida-address-street-input")
      .fill("Rua das Flores, 100");
    await page
      .getByTestId("criar-partida-address-neighborhood-input")
      .fill("Centro");
    await page
      .getByTestId("criar-partida-address-city-input")
      .fill("São Paulo");
    await page.getByTestId("criar-partida-address-state-select").click();
    await page
      .getByTestId("criar-partida-address-state-select-option-SP")
      .click();
    await page
      .getByTestId("criar-partida-address-zip-code-input")
      .fill("01310-100");

    await page.getByTestId("criar-partida-submit").click();

    const success = page.getByTestId("criar-partida-success");
    await expect(success).toBeVisible({ timeout: 15_000 });
    await expect(page.getByTestId("criar-partida-success-name")).toHaveText(
      matchName,
    );
    await expect(
      page.getByTestId("criar-partida-success-cover-image"),
    ).toBeVisible();

    // Sem navegação depois do sucesso: a tela de detalhes não existe nesta spec.
    await expect(page).toHaveURL("/partidas/criar");
  });
});

test.describe("criação de partida — erros observáveis sem back-end", () => {
  test("preço vazio com partida paga é bloqueado pela validação do navegador, sem chamar a API", async ({
    page,
  }) => {
    await loginViaUi(page, organizerEmail);
    await page.goto("/partidas/criar");
    await expect(page.getByTestId("criar-partida-form")).toBeVisible();

    const matchApiRequests: string[] = [];
    page.on("request", (request) => {
      if (
        request.method() === "POST" &&
        request.url().includes("/api/v1/matches")
      ) {
        matchApiRequests.push(request.url());
      }
    });

    await page
      .getByTestId("criar-partida-name-input")
      .fill("Partida sem preço");
    await page
      .getByTestId("criar-partida-sport-category-select")
      .selectOption("Society");
    await page
      .getByTestId("criar-partida-competition-level-select")
      .selectOption("Rachao");
    // Partida NÃO marcada como gratuita e preço deixado em branco.
    await expect(
      page.getByTestId("criar-partida-is-free-checkbox"),
    ).not.toBeChecked();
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
    await page.getByTestId("criar-partida-total-capacity-input").fill("10");
    await page.getByTestId("criar-partida-minimum-players-input").fill("5");
    await page
      .getByTestId("criar-partida-address-street-input")
      .fill("Rua das Flores, 100");
    await page
      .getByTestId("criar-partida-address-neighborhood-input")
      .fill("Centro");
    await page
      .getByTestId("criar-partida-address-city-input")
      .fill("São Paulo");
    await page.getByTestId("criar-partida-address-state-select").click();
    await page
      .getByTestId("criar-partida-address-state-select-option-SP")
      .click();
    await page
      .getByTestId("criar-partida-address-zip-code-input")
      .fill("01310100");

    await page.getByTestId("criar-partida-submit").click();

    // Validação nativa do HTML5: o campo de preço fica inválido e a página não navega.
    const priceIsInvalid = await page
      .getByTestId("criar-partida-price-input")
      .evaluate((element) => !(element as HTMLInputElement).validity.valid);
    expect(priceIsInvalid).toBe(true);

    await expect(page.getByTestId("criar-partida-success")).toHaveCount(0);
    await expect(page.getByTestId("criar-partida-form")).toBeVisible();
    expect(matchApiRequests).toHaveLength(0);
  });

  test("visitante sem sessão em /partidas/criar é redirecionado para o login com o redirect correto", async ({
    browser,
  }) => {
    // Contexto novo, sem cookies: nenhuma sessão herdada dos outros testes.
    const context = await browser.newContext();
    const page = await context.newPage();

    await page.goto("/partidas/criar");

    await expect(page).toHaveURL(/\/login\?redirect=/, { timeout: 15_000 });
    await expect(page).toHaveURL(
      `${FRONT_ORIGIN}/login?redirect=%2Fpartidas%2Fcriar`,
    );
    await expect(page.getByTestId("criar-partida-form")).toHaveCount(0);

    await context.close();
  });
});
