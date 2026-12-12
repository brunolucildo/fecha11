import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E dos emblemas (spec 0023, Fatia 4): front real -> back real -> banco real.
 * Perfil novo mostra os 8 emblemas bloqueados; depois de confirmar presença numa
 * partida automática e a data ser deslocada para o passado pelo endpoint de dev
 * `POST /api/v1/dev/occurrences/{id}/move-to-past`, abrir o perfil desbloqueia
 * "1ª partida" e gera a notificação no feed (com link de volta para `/perfil`).
 * O organizador ganha "1ª organizada". Usuário novo por teste (a concessão roda
 * ao carregar o perfil). Sequencial: os passos dependem uns dos outros.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";

test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string; userId: string };

const openContexts: BrowserContext[] = [];

function uniqueEmail() {
  return `badges-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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

const CATALOG_IDS = [
  "FirstMatch",
  "FiveMatches",
  "TenMatches",
  "TwentyFiveMatches",
  "FirstOrganized",
  "FiveOrganized",
  "Streak3",
  "Streak10",
];

test.afterAll(async () => {
  await Promise.all(
    openContexts.map((context) => context.close().catch(() => undefined)),
  );
});

test("perfil novo mostra os 8 emblemas bloqueados, sem erro", async ({
  browser,
}) => {
  const org = await createVerifiedUser(browser, "Organizador Emblema");
  organizer = org.user;
  organizerContext = org.context;
  const pl = await createVerifiedUser(browser, "Jogador Emblema");
  player = pl.user;
  playerContext = pl.context;

  const page = await playerContext.newPage();
  await loginViaUi(page, player.email);
  await expect(page.getByTestId("badges")).toBeVisible();
  await expect(page.getByTestId("badges-summary")).toHaveText(
    "0 de 8 conquistados",
  );
  for (const id of CATALOG_IDS) {
    await expect(page.getByTestId(`badge-${id}`)).toHaveAttribute(
      "data-unlocked",
      "false",
    );
  }
  await expect(page.getByTestId("badges-error")).toHaveCount(0);
  await page.close();
});

test("joga uma partida, abre o perfil e conquista a 1ª partida com notificação", async ({
  request,
}) => {
  const matchId = await createAutomaticMatchViaApi(
    request,
    organizer.token,
    `Racha emblema ${Date.now()}`,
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
  const move = await request.post(
    `${API_URL}/api/v1/dev/occurrences/${occurrenceId}/move-to-past`,
  );
  expect(move.status()).toBe(204);

  const page = await playerContext.newPage();
  await loginViaUi(page, player.email);
  await expect(page.getByTestId("badge-FirstMatch")).toHaveAttribute(
    "data-unlocked",
    "true",
  );
  await expect(page.getByTestId("badge-FiveMatches")).toHaveAttribute(
    "data-unlocked",
    "false",
  );
  await expect(page.getByTestId("badges-summary")).toHaveText(
    "1 de 8 conquistados",
  );

  // A concessão gerou a notificação; o feed leva de volta ao perfil.
  await page.goto("/notificacoes");
  const item = page.getByText("Você conquistou o emblema 1ª partida");
  await expect(item).toBeVisible();
  await item.click();
  await expect(page).toHaveURL("/perfil", { timeout: 15_000 });

  // Abrir de novo não conquista nem notifica outra vez.
  await page.reload();
  await expect(page.getByTestId("badges-summary")).toHaveText(
    "1 de 8 conquistados",
  );
  await page.goto("/notificacoes");
  await expect(
    page.getByText("Você conquistou o emblema 1ª partida"),
  ).toHaveCount(1);
  await page.close();
});

test("o organizador conquista a 1ª organizada", async () => {
  const page = await organizerContext.newPage();
  await loginViaUi(page, organizer.email);
  await expect(page.getByTestId("badge-FirstOrganized")).toHaveAttribute(
    "data-unlocked",
    "true",
  );
  await expect(page.getByTestId("badge-FirstMatch")).toHaveAttribute(
    "data-unlocked",
    "true",
  );
  await page.close();
});

test("o endpoint só devolve o catálogo e o estado, sem ids de terceiros", async ({
  request,
}) => {
  const response = await request.get(`${API_URL}/api/v1/me/badges`, {
    headers: { Authorization: `Bearer ${player.token}` },
  });
  expect(response.status()).toBe(200);
  expect(response.headers()["cache-control"]).toContain("no-store");
  const raw = await response.text();
  const items = (JSON.parse(raw) as { items: Record<string, unknown>[] }).items;
  expect(items.map((item) => item.id)).toEqual(CATALOG_IDS);
  expect(raw).not.toContain(player.userId);
  expect(raw).not.toContain(organizer.userId);
});
