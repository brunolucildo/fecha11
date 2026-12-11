import {
  expect,
  test,
  type Browser,
  type APIRequestContext,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E de "Minhas partidas" (Tester, spec 0012 Fatia 3,
 * `.plans/0012-my-matches-plan.md`): front real -> back real -> banco real
 * (`fecha11_test0008`, dedicado), nada mockado.
 *
 * Fluxo (serial, um cenário depende do anterior): organizador cria partida com
 * aprovação manual; jogador pede vaga e vê o pedido em "Pendentes"; organizador
 * vê "1 pedido pendente" em "Organizadas", clica e cai em `#pedidos` com o
 * painel visível, e aprova; jogador passa a ver a partida em "Confirmadas" e
 * sai de "Pendentes"; jogador cancela e a partida aparece em "Canceladas".
 * Testes independentes no fim: visitante anônimo e link em `/perfil`.
 *
 * Helpers copiados de `e2e/reservation-review.spec.ts` (mesmo padrão).
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";
const APPROVED_FEEDBACK = "Pedido aprovado. A vaga foi confirmada.";
const CANCELLED_REASON = "Cancelada por você";
const PENDING_COUNT = "1 pedido pendente";
const LOGIN_REDIRECT_PREFIX = "/login\\?redirect=";

test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string };

type Participant = {
  user: VerifiedUser;
  context: BrowserContext;
  page: Page;
};

function uniqueEmail() {
  return `minhas-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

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

async function registerViaUi(page: Page, email: string, fullName: string) {
  await page.goto("/cadastro");
  await page.getByLabel("Nome completo").fill(fullName);
  await page.getByLabel("E-mail").fill(email);
  await page.getByLabel("Senha", { exact: true }).fill(PASSWORD);
  await page.getByLabel("Confirmar senha").fill(PASSWORD);
  await page.getByRole("button", { name: "Criar conta" }).click();
  await expect(page).toHaveURL(
    `/verifique-seu-email?email=${encodeURIComponent(email)}`,
    { timeout: 15_000 },
  );
}

async function loginToken(
  request: APIRequestContext,
  email: string,
): Promise<string> {
  const response = await request.post(`${API_URL}/api/v1/auth/login`, {
    data: { email, password: PASSWORD },
  });
  expect(response.ok(), `login via API de ${email}`).toBeTruthy();
  return ((await response.json()) as { accessToken: string }).accessToken;
}

/** Confirma o e-mail pelo endpoint da API (mesmo fluxo de `reservation-review`). */
async function confirmViaApi(request: APIRequestContext, email: string) {
  let link = "";
  await expect(async () => {
    const response = await request.get(
      `${API_URL}/api/v1/dev/last-email?to=${encodeURIComponent(email)}`,
    );
    expect(response.ok()).toBeTruthy();
    link = ((await response.json()) as { confirmationLink: string })
      .confirmationLink;
    expect(link).toBeTruthy();
  }).toPass({ timeout: 30_000 });

  const url = new URL(link);
  const response = await request.post(`${API_URL}/api/v1/auth/confirm-email`, {
    data: {
      userId: url.searchParams.get("userId"),
      token: url.searchParams.get("token"),
    },
  });
  expect(response.status(), "confirm-email deveria devolver 200").toBe(200);
}

/** Cria usuário com e-mail verificado; o contexto do próprio usuário fica aberto. */
async function createVerifiedUser(
  browser: Browser,
  fullName: string,
  openContexts: BrowserContext[],
): Promise<{ user: VerifiedUser; context: BrowserContext }> {
  const email = uniqueEmail();
  const context = await browser.newContext();
  openContexts.push(context);
  const page = await context.newPage();
  await registerViaUi(page, email, fullName);
  await confirmViaApi(context.request, email);
  const token = await loginToken(context.request, email);
  await page.close();
  return { user: { email, token }, context };
}

async function loginViaUi(page: Page, email: string) {
  await page.goto("/login");
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(PASSWORD);
  await page.getByTestId("login-submit").click();
  await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
}

async function createMatchViaApi(
  request: APIRequestContext,
  token: string,
  options: { name: string; totalCapacity: number; startsAt: string },
): Promise<string> {
  const response = await request.post(`${API_URL}/api/v1/matches`, {
    headers: { Authorization: `Bearer ${token}` },
    data: {
      name: options.name,
      description: `Descrição ${options.name}`,
      sportCategoryId: "Futsal",
      competitionLevelId: "Recreativo",
      minAge: null,
      maxAge: null,
      isFree: false,
      pricePerParticipant: 20,
      approvalMode: "Manual",
      additionalInstructions: null,
      startsAt: options.startsAt,
      endsAt: isoPlusHours(options.startsAt, 2),
      totalCapacity: options.totalCapacity,
      minimumPlayers: 1,
      addressStreet: STREET,
      addressNeighborhood: "Centro",
      addressCity: "São Paulo",
      addressState: "SP",
      addressZipCode: ZIP_DIGITS,
    },
  });
  expect(
    response.status(),
    `criação de "${options.name}" deveria devolver 201`,
  ).toBe(201);
  return ((await response.json()) as { id: string }).id;
}

/** Card de "Minhas partidas" da partida pelo nome dentro de uma seção. */
function cardIn(page: Page, sectionTestId: string, matchName: string) {
  return page
    .getByTestId(sectionTestId)
    .locator('[data-testid^="my-reservation-"], [data-testid^="my-organized-"]')
    .filter({ hasText: matchName });
}

/**
 * Espera a seção sair do estado de carregamento (skeleton ausente) e mostrar
 * itens ou o estado vazio. Sem isso, uma asserção negativa (`toHaveCount(0)`)
 * passa antes da lista chegar e não prova nada.
 */
async function expectSectionReady(page: Page, sectionTestId: string) {
  const section = page.getByTestId(sectionTestId);
  await expect(section.getByTestId("my-matches-skeleton")).toHaveCount(0, {
    timeout: 15_000,
  });
  await expect(
    section
      .locator(
        '[data-testid$="-empty"], [data-testid^="my-reservation-"], [data-testid^="my-organized-"]',
      )
      .first(),
  ).toBeVisible({ timeout: 15_000 });
}

let organizer: VerifiedUser;
let organizerPage: Page;
let organizerContext: BrowserContext;
let matchId = "";
let matchName = "";
let requester: Participant;
const openContexts: BrowserContext[] = [];

test.beforeAll(async ({ browser }) => {
  const created = await createVerifiedUser(
    browser,
    "Organizador Minhas",
    openContexts,
  );
  organizer = created.user;
  organizerContext = await browser.newContext();
  openContexts.push(organizerContext);
  organizerPage = await organizerContext.newPage();
  await loginViaUi(organizerPage, organizer.email);

  matchName = `Minhas partidas ${Date.now()}`;
  matchId = await createMatchViaApi(organizerContext.request, organizer.token, {
    name: matchName,
    totalCapacity: 10,
    startsAt: isoInDays(10, 19),
  });
});

test.afterAll(async () => {
  for (const context of openContexts) {
    await context.close();
  }
});

test.describe("fluxo completo de Minhas partidas", () => {
  test("jogador pede vaga e o pedido aparece em Pendentes", async ({
    browser,
  }) => {
    const { user, context } = await createVerifiedUser(
      browser,
      "Jogador Minhas",
      openContexts,
    );
    const page = await context.newPage();
    await loginViaUi(page, user.email);
    requester = { user, context, page };

    await page.goto(`/matches/${matchId}`);
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });
    await page.getByTestId("match-details-reserve").click();
    await expect(page.getByTestId("match-details-pending-banner")).toBeVisible({
      timeout: 15_000,
    });

    await page.goto("/minhas-partidas");
    await expect(page.getByTestId("my-section-pending")).toBeVisible({
      timeout: 15_000,
    });
    await expect(cardIn(page, "my-section-pending", matchName)).toBeVisible({
      timeout: 15_000,
    });
    await expectSectionReady(page, "my-section-confirmed");
    await expect(cardIn(page, "my-section-confirmed", matchName)).toHaveCount(
      0,
    );
  });

  test("organizador vê '1 pedido pendente', abre #pedidos e aprova", async () => {
    await organizerPage.goto("/minhas-partidas?aba=organizadas");
    const card = cardIn(organizerPage, "my-section-active", matchName);
    await expect(card).toBeVisible({ timeout: 15_000 });
    await expect(card.getByTestId("my-matches-pending")).toHaveText(
      PENDING_COUNT,
    );

    await card.getByRole("link").click();
    // Spec 0013 (A5): o link de pedidos fixa a ocorrência (`?occurrenceId=…#pedidos`).
    await expect(organizerPage).toHaveURL(
      new RegExp(`/matches/${matchId}\\?occurrenceId=[0-9a-f-]{36}#pedidos$`),
      {
        timeout: 15_000,
      },
    );

    const panel = organizerPage.getByTestId("match-details-organizer-panel");
    await expect(panel).toBeVisible({ timeout: 15_000 });
    const row = organizerPage
      .locator('[data-testid^="reservation-item-"]')
      .filter({ hasText: "Jogador M." });
    await expect(row).toBeVisible({ timeout: 15_000 });
    await row
      .getByRole("button", { name: "Aprovar pedido de Jogador M." })
      .click();

    await expect(
      organizerPage.getByTestId("organizer-panel-feedback"),
    ).toContainText(APPROVED_FEEDBACK, { timeout: 15_000 });
  });

  test("jogador vê a partida em Confirmadas e fora de Pendentes", async () => {
    const page = requester.page;
    await page.goto("/minhas-partidas");
    await expect(cardIn(page, "my-section-confirmed", matchName)).toBeVisible({
      timeout: 15_000,
    });
    await expectSectionReady(page, "my-section-pending");
    await expect(cardIn(page, "my-section-pending", matchName)).toHaveCount(0);
  });

  test("jogador cancela a vaga e a partida aparece em Canceladas", async () => {
    const page = requester.page;
    await page.goto(`/matches/${matchId}`);
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });
    await page.getByTestId("match-details-cancel-reservation").click();
    const cancelResponse = page.waitForResponse(
      (response) =>
        response.request().method() === "POST" &&
        response.url().includes("/reservations/") &&
        response.url().endsWith("/cancel"),
      { timeout: 15_000 },
    );
    await page.getByTestId("match-details-cancel-reservation-confirm").click();
    expect((await cancelResponse).ok()).toBeTruthy();
    await expect(
      page.getByText("Vaga cancelada. Você pode pedir de novo quando quiser."),
    ).toBeVisible({ timeout: 15_000 });

    await page.goto("/minhas-partidas");
    const card = cardIn(page, "my-section-cancelled", matchName);
    await expect(card).toBeVisible({ timeout: 15_000 });
    await expect(card.getByTestId("my-matches-reason")).toHaveText(
      CANCELLED_REASON,
    );
    await expectSectionReady(page, "my-section-confirmed");
    await expect(cardIn(page, "my-section-confirmed", matchName)).toHaveCount(
      0,
    );
  });

  test("link 'Minhas partidas' em /perfil leva a /minhas-partidas", async () => {
    const page = requester.page;
    await page.goto("/perfil");
    await page.getByTestId("minhas-partidas-link").click();
    await expect(page).toHaveURL("/minhas-partidas", { timeout: 15_000 });
    await expect(page.getByRole("tablist")).toBeVisible();
  });
});

test("visitante anônimo em /minhas-partidas vai para o login com redirect", async ({
  browser,
}) => {
  const context = await browser.newContext();
  openContexts.push(context);
  const page = await context.newPage();
  await page.goto("/minhas-partidas");
  await expect(page).toHaveURL(
    new RegExp(`${LOGIN_REDIRECT_PREFIX}.*minhas-partidas`),
    { timeout: 15_000 },
  );
});
