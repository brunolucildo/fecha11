import { expect, test, type BrowserContext, type Page } from "@playwright/test";

/**
 * E2E da listagem de partidas (Tester, Fatia 2 de
 * `.plans/0007-match-listing-plan.md`): front real → back real → banco real,
 * igual a `e2e/match-creation.spec.ts` — nada mockado.
 *
 * As partidas são criadas via API direta (`POST /api/v1/matches`) com o
 * token obtido em `POST /api/v1/auth/login`, para não preencher o formulário
 * várias vezes. Depois o teste entra pela UI (`/perfil` → `explorar-link` →
 * `/explorar`) e confere a ordem renderizada.
 *
 * Não há teste E2E de estado vazio: o banco de desenvolvimento é real e
 * persistente entre execuções (outros specs criam partidas futuras nele), não
 * há endpoint de reset e cancelamento é terminal — estado vazio é garantido
 * só no nível de componente (Vitest, `tests/explorar.test.tsx`, cenário 2) e
 * no back-end (`MatchListingTests.cs`).
 *
 * Como o banco acumula partidas entre execuções, a 1ª página pode não conter
 * todas as partidas deste teste: a lista é percorrida com "Carregar mais" até
 * encontrar as três partidas criadas aqui, e só então se confere a ordem
 * relativa entre elas (sempre por `startsAt` crescente).
 *
 * Serial (`mode: "serial"`) para não estourar os rate limits por IP.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const FRONT_ORIGIN = `http://localhost:${process.env.E2E_WEB_PORT ?? "3000"}`;
const PASSWORD = "Senha@123";

test.describe.configure({ mode: "serial", timeout: 90_000 });

function uniqueEmail() {
  return `explorar-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

/** Data/hora ISO 8601 completa, N dias no futuro, às `hour` horas (fuso local). */
function isoInDays(days: number, hour: number): string {
  const date = new Date();
  date.setDate(date.getDate() + days);
  date.setHours(hour, 0, 0, 0);
  return date.toISOString();
}

function isoPlusHours(iso: string, hours: number): string {
  return new Date(
    new Date(iso).getTime() + hours * 60 * 60 * 1000,
  ).toISOString();
}

async function registerViaUi(page: Page, email: string) {
  await page.goto("/cadastro");
  await page.getByLabel("Nome completo").fill("Jogador Explorar");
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

/** Cria uma partida direto na API (sem UI). Devolve o nome usado. */
async function seedMatchViaApi(
  context: BrowserContext,
  accessToken: string,
  name: string,
  startsAt: string,
) {
  const response = await context.request.post(`${API_URL}/api/v1/matches`, {
    headers: { Authorization: `Bearer ${accessToken}` },
    data: {
      name,
      description: "Partida semeada pelo E2E de listagem.",
      sportCategoryId: "Futsal",
      competitionLevelId: "Recreativo",
      minAge: 18,
      maxAge: 45,
      isFree: false,
      pricePerParticipant: 20,
      approvalMode: "Automatic",
      additionalInstructions: "Chegar 10 minutos antes.",
      startsAt,
      endsAt: isoPlusHours(startsAt, 2),
      totalCapacity: 10,
      minimumPlayers: 5,
      addressStreet: "Rua das Flores, 100",
      addressNeighborhood: "Centro",
      addressCity: "São Paulo",
      addressState: "SP",
      addressZipCode: "01310100",
    },
  });
  expect(
    response.ok(),
    `criação de "${name}" deveria devolver 201`,
  ).toBeTruthy();
  expect(response.status()).toBe(201);
}

/** Nomes das partidas renderizadas em `explorar-list`, na ordem da tela. */
async function renderedNames(page: Page): Promise<string[]> {
  return page
    .locator(
      '[data-testid="explorar-list"] article [data-testid="match-card-name"]',
    )
    .allTextContents();
}

// Conta organizadora compartilhada pelos testes em série (criada uma vez).
let organizerEmail = "";
// Nomes das partidas semeadas, do mais cedo para o mais tarde.
const seededNames = {
  in5Days: "",
  in15Days: "",
  in20Days: "",
};

test.beforeAll(async ({ browser }) => {
  organizerEmail = uniqueEmail();
  const context = await browser.newContext();
  const page = await context.newPage();
  await registerViaUi(page, organizerEmail);
  await confirmViaLastEmail(page, organizerEmail);

  const loginResponse = await context.request.post(
    `${API_URL}/api/v1/auth/login`,
    {
      data: { email: organizerEmail, password: PASSWORD },
    },
  );
  expect(loginResponse.ok()).toBeTruthy();
  const { accessToken } = (await loginResponse.json()) as {
    accessToken: string;
  };

  const stamp = Date.now();
  seededNames.in20Days = `Explorar 20d ${stamp}`;
  seededNames.in5Days = `Explorar 5d ${stamp}`;
  seededNames.in15Days = `Explorar 15d ${stamp}`;

  // Criadas fora de ordem de `startsAt` de propósito: a tela não pode reordenar.
  await seedMatchViaApi(
    context,
    accessToken,
    seededNames.in20Days,
    isoInDays(20, 19),
  );
  await seedMatchViaApi(
    context,
    accessToken,
    seededNames.in5Days,
    isoInDays(5, 19),
  );
  await seedMatchViaApi(
    context,
    accessToken,
    seededNames.in15Days,
    isoInDays(15, 19),
  );

  await context.close();
});

test.describe("listagem de partidas — caminho feliz", () => {
  test("organizador logado acessa /explorar pelo perfil e vê as partidas na ordem de início crescente", async ({
    page,
  }) => {
    await loginViaUi(page, organizerEmail);

    await page.getByTestId("explorar-link").click();
    await expect(page).toHaveURL("/explorar", { timeout: 15_000 });
    await expect(page.getByTestId("explorar-list")).toBeVisible({
      timeout: 15_000,
    });

    // Percorre "Carregar mais" até as três partidas semeadas aparecerem.
    const wanted = [
      seededNames.in5Days,
      seededNames.in15Days,
      seededNames.in20Days,
    ];
    let names = await renderedNames(page);
    const firstPageNames = [...names];
    while (!wanted.every((name) => names.includes(name))) {
      const loadMore = page.getByTestId("carregar-mais-button");
      await expect(loadMore).toBeVisible({ timeout: 15_000 });
      const countBefore = names.length;
      await loadMore.click();
      await expect
        .poll(async () => (await renderedNames(page)).length, {
          timeout: 15_000,
        })
        .toBeGreaterThan(countBefore);
      names = await renderedNames(page);
    }

    // Ordem relativa das partidas deste teste, como renderizadas na tela.
    const ordered = names.filter((name) => wanted.includes(name));
    expect(ordered).toEqual([
      seededNames.in5Days,
      seededNames.in15Days,
      seededNames.in20Days,
    ]);

    // Itens já carregados continuam na frente após "carregar mais" (a lista só cresce).
    expect(names.slice(0, firstPageNames.length)).toEqual(firstPageNames);
  });

  test("visitante sem sessão vê a lista em /explorar, sem redirect para o login (spec 0031)", async ({
    browser,
  }) => {
    // Contexto novo, sem cookies: nenhuma sessão herdada dos outros testes.
    const context = await browser.newContext();
    const page = await context.newPage();

    await page.goto("/explorar");

    await expect(page.getByTestId("explorar-list")).toBeVisible({
      timeout: 15_000,
    });
    await expect(page).toHaveURL(`${FRONT_ORIGIN}/explorar`);
    await expect(
      page.getByTestId("explorar-list").locator("article").first(),
    ).toBeVisible();

    await context.close();
  });
});
