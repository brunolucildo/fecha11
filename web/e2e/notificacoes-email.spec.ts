import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E do e-mail de notificações (Tester, spec 0019 Fatia 3,
 * `.plans/0019-email-notifications-plan.md`): front real -> back real -> banco
 * real (`fecha11_test0008`, dedicado), nada mockado. O envio usa o sender fake
 * de Development; o gatilho é `POST /api/v1/dev/run-notification-emails` e a
 * leitura é `GET /api/v1/dev/last-notification-email?to=…`.
 *
 * Cobre:
 * - pedido de vaga: o organizador recebe e-mail "pediu vaga" com link absoluto
 *   para `/matches/{id}?occurrenceId=…#pedidos`;
 * - aprovação: o solicitante recebe "Vaga confirmada", com link absoluto para
 *   `/matches/{id}`; abrir o link (já logado) cai na página da partida; e o
 *   sino in-app do solicitante mostra a mesma notificação.
 *
 * Sequencial (`mode: "serial"`): os passos dependem uns dos outros. Cada
 * leitura de e-mail roda a rodada do job dentro de `expect.poll`, porque o
 * Hangfire server pode estar ligado no E2E e a fila é compartilhada.
 *
 * Nomes de exibição são "Primeiro U." (`DisplayNameFormatter`).
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const WEB_ORIGIN = `http://localhost:${process.env.E2E_WEB_PORT ?? "3000"}`;
const PASSWORD = "Senha@123";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";
const APPROVED_FEEDBACK = "Pedido aprovado. A vaga foi confirmada.";
const PENDING_BANNER = "O organizador vai confirmar sua vaga.";
const APPROVED_TEXT = /Sua vaga em .* foi confirmada/;
const APPROVED_SUBJECT_PREFIX = "Você tá dentro! Vaga confirmada em ";

test.use({ timezoneId: "America/Sao_Paulo" });
test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string };

type SentEmail = { to: string; subject: string; html: string; text: string };

type Requester = {
  user: VerifiedUser;
  context: BrowserContext;
  page: Page;
};

const openContexts: BrowserContext[] = [];
let organizer: VerifiedUser;
let organizerContext: BrowserContext;
let organizerPage: Page;
let organizerRequest: APIRequestContext;
let matchId = "";
let matchName = "";
let requester: Requester;

function uniqueEmail() {
  return `email-notif-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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

/** Confirma o e-mail pelo mesmo endpoint da tela `/confirmar-email` (ver `notifications.spec.ts`). */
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

/** Dispara uma rodada do job de e-mail de notificações (endpoint só de Development: 204). */
async function runNotificationEmails(request: APIRequestContext) {
  const response = await request.post(
    `${API_URL}/api/v1/dev/run-notification-emails`,
  );
  expect(
    response.status(),
    "run-notification-emails deveria devolver 204",
  ).toBe(204);
}

/**
 * Espera o último e-mail capturado pelo fake para `to`. Cada tentativa roda a
 * rodada do job antes de ler (o Hangfire server também pode drenar a fila).
 */
async function waitForNotificationEmail(
  request: APIRequestContext,
  to: string,
): Promise<SentEmail> {
  const url = `${API_URL}/api/v1/dev/last-notification-email?to=${encodeURIComponent(to)}`;
  await expect
    .poll(
      async () => {
        await runNotificationEmails(request);
        return (await request.get(url)).status();
      },
      { timeout: 30_000, intervals: [500, 1_000, 2_000] },
    )
    .toBe(200);
  const response = await request.get(url);
  return (await response.json()) as SentEmail;
}

/** Primeiro link absoluto do corpo de texto do e-mail. */
function linkFromText(email: SentEmail): string {
  const link = email.text.match(/https?:\/\/\S+/)?.[0];
  expect(link, "o e-mail deveria trazer um link absoluto").toBeTruthy();
  return link as string;
}

test.beforeAll(async ({ browser }) => {
  const created = await createVerifiedUser(browser, "Organizador Email");
  organizer = created.user;
  organizerRequest = created.context.request;
  organizerContext = await browser.newContext();
  openContexts.push(organizerContext);
  organizerPage = await organizerContext.newPage();
  await loginViaUi(organizerPage, organizer.email);

  matchName = `Email Notif ${Date.now()}`;
  matchId = await createManualMatchViaApi(
    organizerRequest,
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

test.describe("e-mail de notificações (spec 0019, fatia 3)", () => {
  test("pedido de vaga: organizador recebe 'pediu vaga' com link para #pedidos", async ({
    browser,
  }) => {
    requester = await requestSeat(browser, matchId, "Solicitante Email");
    openContexts.push(requester.context);

    const email = await waitForNotificationEmail(
      organizerRequest,
      organizer.email,
    );

    expect(email.subject).toContain("Solicitante E. pediu vaga em");
    expect(email.subject).toContain(matchName);
    expect(email.text).toContain(`pediu vaga em ${matchName}`);

    const link = linkFromText(email);
    const url = new URL(link);
    expect(`${url.origin}`).toBe(WEB_ORIGIN);
    expect(url.pathname).toBe(`/matches/${matchId}`);
    expect(url.hash).toBe("#pedidos");
    expect(url.searchParams.get("occurrenceId")).toMatch(/^[0-9a-f-]{36}$/);
    expect(email.html).toContain(`href="${link}"`);
  });

  test("aprovação: solicitante recebe 'Vaga confirmada' com link que abre a partida e o sino mostra a notificação", async () => {
    await openMatch(organizerPage, matchId);
    const row = panelRow(organizerPage, "Solicitante E.");
    await expect(row).toBeVisible({ timeout: 15_000 });
    await row
      .getByRole("button", { name: "Aprovar pedido de Solicitante E." })
      .click();
    await expect(
      organizerPage.getByTestId("organizer-panel-feedback"),
    ).toContainText(APPROVED_FEEDBACK, { timeout: 15_000 });

    const email = await waitForNotificationEmail(
      requester.context.request,
      requester.user.email,
    );

    expect(email.subject.startsWith(APPROVED_SUBJECT_PREFIX)).toBeTruthy();
    expect(email.subject).toContain(matchName);
    expect(email.text).toContain(`Sua vaga em ${matchName} foi confirmada.`);

    const link = linkFromText(email);
    const url = new URL(link);
    expect(url.origin).toBe(WEB_ORIGIN);
    expect(url.pathname).toBe(`/matches/${matchId}`);
    expect(url.hash).toBe("");

    // Abrir o link pelo navegador do solicitante (já logado) cai na partida.
    const page = requester.page;
    await page.goto(link);
    await expect(page).toHaveURL(new RegExp(`/matches/${matchId}(\\?|$)`), {
      timeout: 15_000,
    });
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });

    // Sino in-app do solicitante mostra a mesma notificação.
    await openMatch(page, matchId);
    await expectUnreadCount(page, 1);
    await page.getByTestId("notification-bell").click();
    await expect(
      page
        .locator('[data-testid^="notification-item-"]')
        .filter({ hasText: APPROVED_TEXT }),
    ).toHaveCount(1);
  });
});
