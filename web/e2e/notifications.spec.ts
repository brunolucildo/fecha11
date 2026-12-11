import {
  expect,
  test,
  type Browser,
  type APIRequestContext,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E das notificações in-app (Tester, spec 0018 Fatia 4,
 * `.plans/0018-in-app-notifications-plan.md`): front real -> back real -> banco
 * real (`fecha11_test0008`, dedicado), nada mockado.
 *
 * Cobre: organizador recebe "pediu vaga" (sino com 1 não lida), abre o feed e
 * clica (leva a `/matches/{id}?occurrenceId=…#pedidos` e marca como lida);
 * organizador aprova e o solicitante vê "Sua vaga em … foi confirmada" no sino
 * e em `/notificacoes`; "Marcar todas como lidas" zera; isolamento (terceiro
 * usuário vê o feed vazio); anônimo em `/notificacoes` vai ao login.
 *
 * O polling de 60 s não é esperado: cada passo recarrega a página (o sino
 * consulta o unread-count ao montar). Sequencial (`mode: "serial"`): os passos
 * dependem uns dos outros (contagens exatas, usuário novo por execução).
 *
 * Nomes de exibição são "Primeiro U." (`DisplayNameFormatter`).
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";
const APPROVED_FEEDBACK = "Pedido aprovado. A vaga foi confirmada.";
const PENDING_BANNER = "O organizador vai confirmar sua vaga.";
const EMPTY_FEED = "Nenhuma notificação ainda.";
const REQUESTED_TEXT = /pediu vaga em/;
const APPROVED_TEXT = /Sua vaga em .* foi confirmada/;

test.use({ timezoneId: "America/Sao_Paulo" });
test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string };

type Requester = {
  user: VerifiedUser;
  context: BrowserContext;
  page: Page;
};

const openContexts: BrowserContext[] = [];
let organizer: VerifiedUser;
let organizerContext: BrowserContext;
let organizerPage: Page;
let matchId = "";
let matchName = "";
let requester: Requester;
let secondRequester: Requester;

function uniqueEmail() {
  return `notif-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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

/** Confirma o e-mail pelo mesmo endpoint da tela `/confirmar-email` (ver `reservation-review.spec.ts`). */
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

/** Cria usuário com e-mail verificado (sem sessão no contexto devolvido). */
async function createVerifiedUser(
  browser: Browser,
  fullName: string,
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

async function createManualMatchViaApi(
  request: APIRequestContext,
  token: string,
  name: string,
  startsAt: string,
): Promise<string> {
  const response = await request.post(`${API_URL}/api/v1/matches`, {
    headers: { Authorization: `Bearer ${token}` },
    data: {
      name,
      description: `Descrição ${name}`,
      sportCategoryId: "Futsal",
      competitionLevelId: "Recreativo",
      minAge: null,
      maxAge: null,
      isFree: false,
      pricePerParticipant: 20,
      approvalMode: "Manual",
      additionalInstructions: null,
      startsAt,
      endsAt: isoPlusHours(startsAt, 2),
      totalCapacity: 10,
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
    "criação de partida manual deveria devolver 201",
  ).toBe(201);
  return ((await response.json()) as { id: string }).id;
}

async function openMatch(page: Page, id: string) {
  await page.goto(`/matches/${id}`);
  await expect(page.getByTestId("match-details-name")).toBeVisible({
    timeout: 15_000,
  });
}

/** Sino com a contagem de não lidas (ou sem badge quando zero). */
async function expectUnreadCount(page: Page, count: number | null) {
  if (count === null) {
    // Sem badge também é o estado inicial, antes da resposta do unread-count:
    // por isso a asserção de "zero" vem depois de `reloadAndAwaitUnreadCount`.
    await expect(page.getByTestId("notification-bell")).toHaveAttribute(
      "aria-label",
      "Notificações",
    );
    await expect(page.getByTestId("notification-bell-count")).toHaveCount(0);
    return;
  }
  await expect(page.getByTestId("notification-bell-count")).toHaveText(
    String(count),
  );
}

/** Recarrega e só segue depois da resposta de unread-count (estado já pós-reload). */
async function reloadAndAwaitUnreadCount(page: Page) {
  const unreadResponse = page.waitForResponse(
    (response) =>
      response.request().method() === "GET" &&
      response.url().includes("/api/v1/me/notifications/unread-count"),
    { timeout: 15_000 },
  );
  await page.reload();
  await unreadResponse;
}

/** Linha do painel do organizador pelo nome de exibição ("Primeiro U."). */
function panelRow(page: Page, displayName: string) {
  return page
    .locator('[data-testid^="reservation-item-"]')
    .filter({ hasText: displayName });
}

/** Solicitante: cria usuário, entra pela UI, pede vaga e espera o banner de pendência. */
async function requestSeat(
  browser: Browser,
  id: string,
  fullName: string,
): Promise<Requester> {
  const { user, context } = await createVerifiedUser(browser, fullName);
  const page = await context.newPage();
  await loginViaUi(page, user.email);
  await openMatch(page, id);
  await page.getByTestId("match-details-reserve").click();
  await expect(page.getByTestId("match-details-pending-banner")).toContainText(
    PENDING_BANNER,
    { timeout: 15_000 },
  );
  return { user, context, page };
}

test.beforeAll(async ({ browser }) => {
  const created = await createVerifiedUser(browser, "Organizador Notif");
  organizer = created.user;
  organizerContext = await browser.newContext();
  openContexts.push(organizerContext);
  organizerPage = await organizerContext.newPage();
  await loginViaUi(organizerPage, organizer.email);

  matchName = `Notificacoes ${Date.now()}`;
  matchId = await createManualMatchViaApi(
    created.context.request,
    organizer.token,
    matchName,
    isoInDays(10, 19),
  );
});

test.afterAll(async () => {
  for (const context of openContexts) {
    await context.close();
  }
});

test.describe("notificações in-app (spec 0018)", () => {
  test("solicitação de vaga: organizador vê 1 não lida, abre o feed e clicar leva à partida e marca como lida", async ({
    browser,
  }) => {
    requester = await requestSeat(browser, matchId, "Solicitante Notif");
    openContexts.push(requester.context);

    // Organizador recarrega a partida e o sino mostra 1 não lida.
    await openMatch(organizerPage, matchId);
    await expectUnreadCount(organizerPage, 1);

    // Abre o feed: "pediu vaga" para a partida.
    await organizerPage.getByTestId("notification-bell").click();
    const item = organizerPage
      .locator('[data-testid^="notification-item-"]')
      .filter({ hasText: REQUESTED_TEXT });
    await expect(item).toHaveCount(1);
    await expect(item).toContainText("Solicitante N. pediu vaga em");
    await expect(item).toContainText(matchName);

    // Clicar leva à partida (#pedidos) e marca como lida (POST confirmado antes de navegar).
    const markReadResponse = organizerPage.waitForResponse(
      (response) =>
        response.request().method() === "POST" &&
        /\/api\/v1\/me\/notifications\/[^/]+\/read$/.test(response.url()),
      { timeout: 15_000 },
    );
    await item.click();
    await markReadResponse;
    await expect(organizerPage).toHaveURL(
      new RegExp(`/matches/${matchId}\\?occurrenceId=[0-9a-f-]+#pedidos$`),
      { timeout: 15_000 },
    );

    // Após recarregar (e a resposta do unread-count), o contador some: a notificação ficou lida.
    await reloadAndAwaitUnreadCount(organizerPage);
    await expect(organizerPage.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });
    await expectUnreadCount(organizerPage, null);
  });

  test("aprovação: solicitante vê 'Sua vaga … foi confirmada' no sino e em /notificacoes", async () => {
    await openMatch(organizerPage, matchId);
    const row = panelRow(organizerPage, "Solicitante N.");
    await expect(row).toBeVisible({ timeout: 15_000 });
    await row
      .getByRole("button", { name: "Aprovar pedido de Solicitante N." })
      .click();
    await expect(
      organizerPage.getByTestId("organizer-panel-feedback"),
    ).toContainText(APPROVED_FEEDBACK, { timeout: 15_000 });

    // Solicitante recarrega a partida: 1 não lida no sino.
    const page = requester.page;
    await openMatch(page, matchId);
    await expectUnreadCount(page, 1);

    await page.getByTestId("notification-bell").click();
    await expect(
      page
        .locator('[data-testid^="notification-item-"]')
        .filter({ hasText: APPROVED_TEXT }),
    ).toHaveCount(1);

    // Mesma notificação na página /notificacoes.
    await page.goto("/notificacoes");
    await expect(
      page.getByRole("heading", { name: "Notificações" }),
    ).toBeVisible({ timeout: 15_000 });
    await expect(
      page
        .locator('[data-testid^="notification-item-"]')
        .filter({ hasText: APPROVED_TEXT }),
    ).toHaveCount(1);
  });

  test("'Marcar todas como lidas' zera o sino (organizador com novo pedido)", async ({
    browser,
  }) => {
    secondRequester = await requestSeat(browser, matchId, "Segundo Notif");
    openContexts.push(secondRequester.context);

    await openMatch(organizerPage, matchId);
    await expectUnreadCount(organizerPage, 1);

    await organizerPage.getByTestId("notification-bell").click();
    await organizerPage.getByTestId("notification-read-all").click();
    await expect(
      organizerPage.getByTestId("notification-bell-count"),
    ).toHaveCount(0, { timeout: 15_000 });

    await reloadAndAwaitUnreadCount(organizerPage);
    await expect(organizerPage.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });
    await expectUnreadCount(organizerPage, null);
  });

  test("isolamento: outro usuário vê o feed vazio", async ({ browser }) => {
    const { user, context } = await createVerifiedUser(
      browser,
      "Terceiro Notif",
    );
    openContexts.push(context);
    const page = await context.newPage();
    await loginViaUi(page, user.email);

    await page.goto("/notificacoes");
    await expect(page.getByTestId("notification-empty")).toHaveText(
      EMPTY_FEED,
      {
        timeout: 15_000,
      },
    );
    await expect(
      page.locator('[data-testid^="notification-item-"]'),
    ).toHaveCount(0);
  });

  test("anônimo em /notificacoes é levado ao login com redirect", async ({
    browser,
  }) => {
    const context = await browser.newContext();
    openContexts.push(context);
    const page = await context.newPage();

    await page.goto("/notificacoes");

    await expect(page).toHaveURL(/\/login\?redirect=%2Fnotificacoes$/, {
      timeout: 15_000,
    });
  });
});
