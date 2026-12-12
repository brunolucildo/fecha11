import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E das estatísticas de jogador (spec 0022, Fatia 3): front real -> back real
 * -> banco real. Usuário sem histórico vê o convite em `/perfil`; depois de
 * confirmar presença numa partida automática e a data ser deslocada para o passado
 * pelo endpoint de dev `POST /api/v1/dev/occurrences/{id}/move-to-past` (criar partida
 * passada é impossível), o jogador vê 1 jogo e o organizador vê 1 jogo e 1 partida
 * organizada. Sequencial: os passos dependem uns dos outros.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";

test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string; userId: string };

const openContexts: BrowserContext[] = [];

function uniqueEmail() {
  return `stats-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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
let organizerContext: BrowserContext;
let playerContext: BrowserContext;
let matchId = "";
let occurrenceId = "";

test.afterAll(async () => {
  await Promise.all(
    openContexts.map((context) => context.close().catch(() => undefined)),
  );
});

test("usuário sem histórico vê o convite, não erro", async ({ browser }) => {
  const org = await createVerifiedUser(browser, "Organizador Estatística");
  organizer = org.user;
  organizerContext = org.context;
  const pl = await createVerifiedUser(browser, "Jogador Estatística");
  player = pl.user;
  playerContext = pl.context;

  const page = await playerContext.newPage();
  await loginViaUi(page, player.email);
  await expect(page.getByTestId("player-statistics")).toBeVisible();
  await expect(page.getByTestId("player-statistics-empty")).toContainText(
    "Você ainda não jogou nenhuma partida.",
  );
  await expect(page.getByTestId("player-statistics-error")).toHaveCount(0);
  await page.close();
});

test("confirma presença, a data passa e o contador sobe", async ({
  request,
}) => {
  matchId = await createAutomaticMatchViaApi(
    request,
    organizer.token,
    `Racha estatística ${Date.now()}`,
    isoInDays(3, 20),
  );
  const details = await request.get(`${API_URL}/api/v1/matches/${matchId}`, {
    headers: { Authorization: `Bearer ${player.token}` },
  });
  expect(details.ok()).toBeTruthy();
  occurrenceId = ((await details.json()) as { occurrenceId: string })
    .occurrenceId;

  const reserve = await request.post(
    `${API_URL}/api/v1/matches/${matchId}/occurrences/${occurrenceId}/reservations`,
    { headers: { Authorization: `Bearer ${player.token}` } },
  );
  expect(reserve.status(), "reserva automática deveria ser criada").toBe(201);

  // Ainda futura: não conta.
  const page = await playerContext.newPage();
  await loginViaUi(page, player.email);
  await expect(page.getByTestId("player-statistics-empty")).toBeVisible();

  const move = await request.post(
    `${API_URL}/api/v1/dev/occurrences/${occurrenceId}/move-to-past`,
  );
  expect(move.status()).toBe(204);

  await page.reload();
  await expect(page.getByTestId("player-statistics-played")).toHaveText("1");
  await expect(page.getByTestId("player-statistics-organized")).toHaveText("0");
  await expect(page.getByTestId("player-statistics-streak")).toHaveText("1");
  await expect(page.getByTestId("player-statistics-categories")).toContainText(
    "Futsal: 1",
  );
  await expect(page.getByTestId("player-statistics-levels")).toContainText(
    "Recreativo: 1",
  );
  await page.close();
});

test("organizador vê 1 jogo e 1 partida organizada", async () => {
  const page = await organizerContext.newPage();
  await loginViaUi(page, organizer.email);
  await expect(page.getByTestId("player-statistics-organized")).toHaveText("1");
  await expect(page.getByTestId("player-statistics-played")).toHaveText("1");
  await page.close();
});

test("o endpoint de outro usuário devolve só agregados", async ({
  request,
}) => {
  const response = await request.get(
    `${API_URL}/api/v1/users/${player.userId}/statistics`,
    {
      headers: { Authorization: `Bearer ${organizer.token}` },
    },
  );
  expect(response.status()).toBe(200);
  const raw = await response.text();
  expect(Object.keys(JSON.parse(raw)).sort()).toEqual([
    "byCategory",
    "byLevel",
    "longestStreak",
    "organized",
    "totalPlayed",
  ]);
  expect(raw).not.toContain(matchId);
  expect(raw).not.toContain(occurrenceId);
});
