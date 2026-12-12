import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E da avaliação do organizador (spec 0021, Fatia 5): front real -> back real
 * -> banco real. O jogador confirma presença (partida automática), a data é
 * deslocada para o passado pelo endpoint de dev `POST /api/v1/dev/occurrences/{id}/move-to-past`
 * (criar partida passada é impossível), avalia pela UI, e o resultado aparece:
 * resumo da avaliação, média na tela da partida para outro usuário e comentário
 * (sem autor) em `/perfil` do organizador. O organizador não vê o formulário na
 * própria partida.
 *
 * Sequencial: os passos dependem uns dos outros.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";
const COMMENT = `Jogo organizado e pontual ${Date.now()}`;

test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string; userId: string };

const openContexts: BrowserContext[] = [];

function uniqueEmail() {
  return `review-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

function isoInDays(days: number, hour: number): string {
  const date = new Date();
  date.setDate(date.getDate() + days);
  date.setHours(hour, 0, 0, 0);
  return date.toISOString();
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

async function createAutomaticMatchViaApi(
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
      isFree: true,
      pricePerParticipant: null,
      approvalMode: "Automatic",
      additionalInstructions: null,
      startsAt,
      endsAt: new Date(
        new Date(startsAt).getTime() + 2 * 60 * 60 * 1000,
      ).toISOString(),
      totalCapacity: 10,
      minimumPlayers: 1,
      addressStreet: STREET,
      addressNeighborhood: "Centro",
      addressCity: "São Paulo",
      addressState: "SP",
      addressZipCode: ZIP_DIGITS,
    },
  });
  expect(response.status(), "criação de partida deveria devolver 201").toBe(
    201,
  );
  return ((await response.json()) as { id: string }).id;
}

let organizer: VerifiedUser;
let player: VerifiedUser;
let viewer: VerifiedUser;
let playerContext: BrowserContext;
let organizerContext: BrowserContext;
let viewerContext: BrowserContext;
let matchId = "";
let matchName = "";

test.afterAll(async () => {
  await Promise.all(
    openContexts.map((context) => context.close().catch(() => undefined)),
  );
});

test("prepara organizador, jogador confirmado e partida já terminada", async ({
  browser,
  request,
}) => {
  const org = await createVerifiedUser(browser, "Organizador Avaliado");
  organizer = org.user;
  organizerContext = org.context;
  const pl = await createVerifiedUser(browser, "Jogador Avaliador");
  player = pl.user;
  playerContext = pl.context;
  const vw = await createVerifiedUser(browser, "Outro Jogador");
  viewer = vw.user;
  viewerContext = vw.context;

  matchName = `Racha avaliação ${Date.now()}`;
  matchId = await createAutomaticMatchViaApi(
    request,
    organizer.token,
    matchName,
    isoInDays(3, 20),
  );

  const details = await request.get(`${API_URL}/api/v1/matches/${matchId}`, {
    headers: { Authorization: `Bearer ${player.token}` },
  });
  expect(details.ok()).toBeTruthy();
  const occurrenceId = ((await details.json()) as { occurrenceId: string })
    .occurrenceId;

  const reserve = await request.post(
    `${API_URL}/api/v1/matches/${matchId}/occurrences/${occurrenceId}/reservations`,
    { headers: { Authorization: `Bearer ${player.token}` } },
  );
  expect(reserve.status(), "reserva automática deveria ser criada").toBe(201);

  // Antes de a partida terminar, o jogador não vê o formulário (testado abaixo após o deslocamento).
  const before = await request.get(
    `${API_URL}/api/v1/matches/${matchId}/occurrences/${occurrenceId}/reviews/mine`,
    { headers: { Authorization: `Bearer ${player.token}` } },
  );
  expect(((await before.json()) as { canReview: boolean }).canReview).toBe(
    false,
  );

  const move = await request.post(
    `${API_URL}/api/v1/dev/occurrences/${occurrenceId}/move-to-past`,
  );
  expect(move.status()).toBe(204);
});

test("organizador não vê o formulário na própria partida", async () => {
  const page = await organizerContext.newPage();
  await loginViaUi(page, organizer.email);
  await page.goto(`/matches/${matchId}`);
  await expect(page.getByTestId("match-details-name")).toHaveText(matchName);
  await expect(page.getByTestId("review-section")).toHaveCount(0);
  await page.close();
});

test("jogador avalia pela interface e vê o resumo da avaliação", async () => {
  const page = await playerContext.newPage();
  await loginViaUi(page, player.email);
  await page.goto(`/matches/${matchId}`);

  await expect(page.getByTestId("review-section")).toBeVisible();
  await expect(page.getByTestId("review-submit")).toBeDisabled();
  await page.getByTestId("review-star-5").click();
  await page.getByTestId("review-comment").fill(COMMENT);
  await page.getByTestId("review-submit").click();

  await expect(page.getByTestId("review-feedback")).toHaveText(
    "Avaliação enviada. Obrigado!",
  );
  await expect(page.getByTestId("review-summary")).toContainText("5 de 5");

  // Persistiu: ao recarregar, o resumo continua e dá para editar dentro dos 7 dias.
  await page.reload();
  await expect(page.getByTestId("review-summary")).toContainText(COMMENT);
  await expect(page.getByTestId("review-edit")).toBeVisible();
  await expect(page.getByTestId("match-details-rating")).toContainText(
    "5,0 (1 avaliação)",
  );
  await page.close();
});

test("outro usuário vê só a média e nunca o comentário", async () => {
  const page = await viewerContext.newPage();
  await loginViaUi(page, viewer.email);
  await page.goto(`/matches/${matchId}`);
  await expect(page.getByTestId("match-details-rating")).toContainText(
    "5,0 (1 avaliação)",
  );
  await expect(page.getByTestId("review-section")).toHaveCount(0);
  await expect(page.locator("body")).not.toContainText(COMMENT);
  await page.close();
});

test("organizador lê o comentário em /perfil, sem o nome de quem avaliou", async () => {
  const page = await organizerContext.newPage();
  await loginViaUi(page, organizer.email);
  const section = page.getByTestId("received-reviews");
  await expect(section).toBeVisible();
  await expect(section.getByTestId("received-reviews-average")).toContainText(
    "5,0",
  );
  await expect(section.getByTestId("received-review")).toContainText(COMMENT);
  await expect(section.getByTestId("received-review")).toContainText(matchName);
  await expect(section).not.toContainText("Jogador Avaliador");
  await page.close();
});
