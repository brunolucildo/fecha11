import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E do controle manual de pagamento (spec 0028): front real -> back real -> banco real. O organizador cria uma
 * partida paga (aprovação automática) por API; o participante entra pela UI e vê "Pagamento pendente"; o
 * organizador vê o resumo e marca como pago pelo painel; o participante vê "Pago" (e volta a pendente quando o
 * organizador reverte). Em partida gratuita não há controle algum. Sequencial; usuários novos por execução.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";

test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string; userId: string };

const openContexts: BrowserContext[] = [];

function uniqueEmail() {
  return `pay-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

function userIdFromToken(token: string): string {
  const payload = JSON.parse(
    Buffer.from(token.split(".")[1], "base64url").toString("utf8"),
  ) as Record<string, unknown>;
  const entry = Object.entries(payload).find(
    ([key, value]) =>
      /(^sub$|nameidentifier)/.test(key) && typeof value === "string",
  );
  expect(entry, "o token deveria trazer o id do usuário").toBeTruthy();
  return (entry as [string, string])[1];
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
  const login = await context.request.post(`${API_URL}/api/v1/auth/login`, {
    data: { email, password: PASSWORD },
  });
  expect(login.ok(), `login via API de ${email}`).toBeTruthy();
  const token = ((await login.json()) as { accessToken: string }).accessToken;
  await page.close();
  return { user: { email, token, userId: userIdFromToken(token) }, context };
}

async function loginViaUi(page: Page, email: string) {
  await page.goto("/login");
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(PASSWORD);
  await page.getByTestId("login-submit").click();
  await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
}

function isoInDays(days: number, hour: number): string {
  const date = new Date();
  date.setDate(date.getDate() + days);
  date.setHours(hour, 0, 0, 0);
  return date.toISOString();
}

let organizer: VerifiedUser;
let participant: VerifiedUser;
let organizerContext: BrowserContext;
let participantContext: BrowserContext;
let paidMatchId = "";
let freeMatchId = "";

test.afterAll(async () => {
  await Promise.all(
    openContexts.map((context) => context.close().catch(() => undefined)),
  );
});

async function createMatch(isFree: boolean, name: string): Promise<string> {
  const startsAt = isoInDays(10, 19);
  const response = await organizerContext.request.post(
    `${API_URL}/api/v1/matches`,
    {
      headers: { Authorization: `Bearer ${organizer.token}` },
      data: {
        name,
        description: "Partida para o pagamento",
        sportCategoryId: "Futsal",
        competitionLevelId: "Recreativo",
        minAge: null,
        maxAge: null,
        isFree,
        pricePerParticipant: isFree ? null : 20,
        approvalMode: "Automatic",
        additionalInstructions: null,
        startsAt,
        endsAt: new Date(
          new Date(startsAt).getTime() + 2 * 60 * 60 * 1000,
        ).toISOString(),
        totalCapacity: 10,
        minimumPlayers: 1,
        addressStreet: "Rua das Flores, 100",
        addressNeighborhood: "Centro",
        addressCity: "São Paulo",
        addressState: "SP",
        addressZipCode: "01310100",
      },
    },
  );
  expect(response.status()).toBe(201);
  return ((await response.json()) as { id: string }).id;
}

async function openMatch(page: Page, matchId: string) {
  await page.goto(`/matches/${matchId}`);
  await expect(page.getByTestId("match-details-name")).toBeVisible({
    timeout: 15_000,
  });
}

async function openConfirmedTab(page: Page) {
  await page.getByTestId("organizer-tab-confirmed").click();
  await expect(page.getByTestId("organizer-list-loading")).toHaveCount(0, {
    timeout: 15_000,
  });
}

test("prepara: organizador, participante e duas partidas (paga e gratuita)", async ({
  browser,
}) => {
  const org = await createVerifiedUser(browser, "Organizador Pay");
  organizer = org.user;
  organizerContext = org.context;
  const par = await createVerifiedUser(browser, "Participante Pay");
  participant = par.user;
  participantContext = par.context;

  paidMatchId = await createMatch(false, `Paga ${Date.now()}`);
  freeMatchId = await createMatch(true, `Gratis ${Date.now()}`);
});

test("o participante entra na partida paga e vê Pagamento pendente com o aviso", async () => {
  const page = await participantContext.newPage();
  await loginViaUi(page, participant.email);
  await openMatch(page, paidMatchId);
  await page.getByTestId("match-details-reserve").click();
  await expect(page.getByTestId("match-details-payment-status")).toHaveText(
    "Pagamento pendente",
    { timeout: 20_000 },
  );
  await expect(page.getByTestId("match-details-payment")).toContainText(
    "fora do app",
  );
  await page.close();
});

test("o organizador vê o resumo, marca como pago e o participante vê Pago", async () => {
  const organizerPage = await organizerContext.newPage();
  await loginViaUi(organizerPage, organizer.email);
  await openMatch(organizerPage, paidMatchId);
  await openConfirmedTab(organizerPage);

  await expect(organizerPage.getByTestId("payment-summary-paid")).toContainText(
    /^0 /,
  );
  await expect(
    organizerPage.getByTestId("payment-summary-pending"),
  ).toContainText(/^1 /);
  const badge = organizerPage.locator('[data-testid^="payment-badge-"]');
  await expect(badge).toHaveCount(1);
  await expect(badge).toHaveText("Pagamento pendente");

  await organizerPage.locator('[data-testid^="payment-toggle-"]').click();
  await expect(badge).toHaveText("Pago");
  await expect(organizerPage.getByTestId("payment-summary-paid")).toContainText(
    /^1 /,
  );

  const participantPage = await participantContext.newPage();
  await openMatch(participantPage, paidMatchId);
  await expect(
    participantPage.getByTestId("match-details-payment-status"),
  ).toHaveText("Pago", { timeout: 15_000 });

  // Reverter: volta a pendente nos dois lados.
  await organizerPage.locator('[data-testid^="payment-toggle-"]').click();
  await expect(badge).toHaveText("Pagamento pendente");
  await participantPage.reload();
  await expect(
    participantPage.getByTestId("match-details-payment-status"),
  ).toHaveText("Pagamento pendente", { timeout: 15_000 });

  await organizerPage.close();
  await participantPage.close();
});

test("o participante não consegue marcar o próprio pagamento pela API (403)", async () => {
  const details = await participantContext.request.get(
    `${API_URL}/api/v1/matches/${paidMatchId}`,
    { headers: { Authorization: `Bearer ${participant.token}` } },
  );
  const { occurrenceId, myReservationId } = (await details.json()) as {
    occurrenceId: string;
    myReservationId: string;
  };
  const response = await participantContext.request.patch(
    `${API_URL}/api/v1/matches/${paidMatchId}/occurrences/${occurrenceId}/reservations/${myReservationId}/payment-status`,
    {
      headers: { Authorization: `Bearer ${participant.token}` },
      data: { status: "Paid" },
    },
  );
  expect(response.status()).toBe(403);
});

test("em partida gratuita não há controle de pagamento", async () => {
  const participantPage = await participantContext.newPage();
  await openMatch(participantPage, freeMatchId);
  await participantPage.getByTestId("match-details-reserve").click();
  await expect(
    participantPage.getByTestId("match-details-confirmed-banner"),
  ).toBeVisible({ timeout: 20_000 });
  await expect(
    participantPage.getByTestId("match-details-payment"),
  ).toHaveCount(0);

  const organizerPage = await organizerContext.newPage();
  await openMatch(organizerPage, freeMatchId);
  await openConfirmedTab(organizerPage);
  await expect(
    organizerPage.locator('[data-testid^="reservation-item-"]'),
  ).toHaveCount(2);
  await expect(organizerPage.getByTestId("payment-summary")).toHaveCount(0);
  await expect(
    organizerPage.locator('[data-testid^="payment-toggle-"]'),
  ).toHaveCount(0);

  await organizerPage.close();
  await participantPage.close();
});
