import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E das mensagens diretas (spec 0027): front real -> back real -> banco real, com três usuários.
 * O participante abre a conversa com o organizador pela tela da partida, os dois trocam mensagens
 * (o outro lado recebe sozinho, pelo polling de ~10 s e pela lista com indicador de não lida); quem não
 * faz parte da conversa recebe 404; ao bloquear, o envio some da tela de quem bloqueou e a outra pessoa
 * recebe 409 genérico, sem saber do bloqueio. Sequencial; usuários novos por execução.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";

test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string; userId: string };

const openContexts: BrowserContext[] = [];

function uniqueEmail() {
  return `dm-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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
let stranger: VerifiedUser;
let organizerContext: BrowserContext;
let participantContext: BrowserContext;
let strangerContext: BrowserContext;
let matchId = "";
let conversationId = "";

test.afterAll(async () => {
  await Promise.all(
    openContexts.map((context) => context.close().catch(() => undefined)),
  );
});

async function openMatch(page: Page) {
  await page.goto(`/matches/${matchId}`);
  await expect(page.getByTestId("match-details-name")).toBeVisible({
    timeout: 15_000,
  });
}

test("prepara: organizador com partida automática, participante e desconhecido", async ({
  browser,
}) => {
  const org = await createVerifiedUser(browser, "Organizador Dm");
  organizer = org.user;
  organizerContext = org.context;
  const par = await createVerifiedUser(browser, "Participante Dm");
  participant = par.user;
  participantContext = par.context;
  const str = await createVerifiedUser(browser, "Desconhecido Dm");
  stranger = str.user;
  strangerContext = str.context;

  const startsAt = isoInDays(10, 19);
  const response = await organizerContext.request.post(
    `${API_URL}/api/v1/matches`,
    {
      headers: { Authorization: `Bearer ${organizer.token}` },
      data: {
        name: `DM da partida ${Date.now()}`,
        description: "Partida para o chat",
        sportCategoryId: "Futsal",
        competitionLevelId: "Recreativo",
        minAge: null,
        maxAge: null,
        isFree: false,
        pricePerParticipant: 20,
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
  matchId = ((await response.json()) as { id: string }).id;
});

function conversationPath(suffix = "") {
  return `${API_URL}/api/v1/conversations/${conversationId}${suffix}`;
}

test("o participante abre a conversa com o organizador pela tela da partida e envia", async () => {
  const page = await participantContext.newPage();
  await loginViaUi(page, participant.email);
  await openMatch(page);
  await page.getByTestId("match-details-message-organizer").click();
  await expect(page).toHaveURL(/\/mensagens\/[0-9a-f-]{36}$/, {
    timeout: 15_000,
  });
  conversationId = page.url().split("/").pop() as string;
  await expect(page.getByTestId("conversation-title")).toHaveText(
    /Organizador/,
  );
  await expect(page.getByTestId("conversation-empty")).toBeVisible();

  await page.getByTestId("conversation-input").fill("Posso levar um amigo?");
  await page.getByTestId("conversation-send").click();
  await expect(page.getByTestId("conversation-message")).toHaveCount(1);
  await expect(page.getByTestId("conversation-input")).toHaveValue("");
  await page.close();
});

test("o organizador vê a conversa não lida na lista, responde e o participante recebe sozinho", async () => {
  const organizerPage = await organizerContext.newPage();
  await loginViaUi(organizerPage, organizer.email);
  await organizerPage.goto("/mensagens");
  await expect(
    organizerPage.getByTestId(`conversation-unread-${conversationId}`),
  ).toBeVisible({ timeout: 15_000 });
  await organizerPage.getByTestId(`conversation-${conversationId}`).click();
  await expect(
    organizerPage
      .getByTestId("conversation-message")
      .filter({ hasText: "Posso levar um amigo?" }),
  ).toBeVisible();

  const participantPage = await participantContext.newPage();
  await participantPage.goto(`/mensagens/${conversationId}`);
  await expect(participantPage.getByTestId("conversation-input")).toBeVisible({
    timeout: 15_000,
  });

  await organizerPage.getByTestId("conversation-input").fill("Pode sim!");
  await organizerPage.getByTestId("conversation-send").click();
  // Polling de ~10 s: o participante recebe sem recarregar.
  await expect(
    participantPage
      .getByTestId("conversation-message")
      .filter({ hasText: "Pode sim!" }),
  ).toBeVisible({ timeout: 30_000 });

  await organizerPage.close();
  await participantPage.close();
});

test("o desconhecido não acessa a conversa (404)", async () => {
  const response = await strangerContext.request.get(
    conversationPath("/messages"),
    { headers: { Authorization: `Bearer ${stranger.token}` } },
  );
  expect(response.status()).toBe(404);
  const send = await strangerContext.request.post(
    conversationPath("/messages"),
    {
      headers: { Authorization: `Bearer ${stranger.token}` },
      data: { text: "intruso" },
    },
  );
  expect(send.status()).toBe(404);

  const page = await strangerContext.newPage();
  await loginViaUi(page, stranger.email);
  await page.goto(`/mensagens/${conversationId}`);
  await expect(page.getByTestId("conversation-gone")).toBeVisible({
    timeout: 15_000,
  });
  await page.close();
});

test("ao bloquear, quem bloqueou não envia mais e a outra pessoa recebe erro genérico", async () => {
  const page = await participantContext.newPage();
  await page.goto(`/mensagens/${conversationId}`);
  await page.getByTestId("conversation-block").click();
  await expect(page.getByTestId("conversation-blocked")).toBeVisible();
  await expect(page.getByTestId("conversation-input")).toHaveCount(0);
  await page.close();

  const blocked = await organizerContext.request.post(
    conversationPath("/messages"),
    {
      headers: { Authorization: `Bearer ${organizer.token}` },
      data: { text: "Ainda aí?" },
    },
  );
  expect(blocked.status()).toBe(409);
  const problem = (await blocked.json()) as { type: string };
  expect(problem.type).toBe("https://fecha11.app/errors/message-not-sent");

  const mine = await participantContext.request.post(
    conversationPath("/messages"),
    {
      headers: { Authorization: `Bearer ${participant.token}` },
      data: { text: "teste" },
    },
  );
  expect(mine.status()).toBe(409);
  expect(((await mine.json()) as { type: string }).type).toBe(
    "https://fecha11.app/errors/blocked-by-me",
  );
});
