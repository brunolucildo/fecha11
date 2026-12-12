import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E do chat da partida (spec 0026): front real -> back real -> banco real, com três usuários.
 * O organizador cria a partida por API; o participante entra pela UI ("Quero jogar", aprovação automática) e
 * os dois conversam pela tela (o participante recebe a mensagem sozinho, pelo polling de ~10 s). Quem não
 * participa não vê o chat (e a API devolve 404); ao cancelar a vaga o participante perde o acesso e o
 * organizador mantém o histórico. Sequencial; usuários novos por execução.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";

test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string; userId: string };

const openContexts: BrowserContext[] = [];

function uniqueEmail() {
  return `chat-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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
let occurrenceId = "";

test.afterAll(async () => {
  await Promise.all(
    openContexts.map((context) => context.close().catch(() => undefined)),
  );
});

function chatPath() {
  return `${API_URL}/api/v1/matches/${matchId}/occurrences/${occurrenceId}/chat`;
}

async function openMatch(page: Page) {
  await page.goto(`/matches/${matchId}`);
  await expect(page.getByTestId("match-details-name")).toBeVisible({
    timeout: 15_000,
  });
}

test("prepara: organizador com partida automática, participante e desconhecido", async ({
  browser,
}) => {
  const org = await createVerifiedUser(browser, "Organizador Chat");
  organizer = org.user;
  organizerContext = org.context;
  const par = await createVerifiedUser(browser, "Participante Chat");
  participant = par.user;
  participantContext = par.context;
  const str = await createVerifiedUser(browser, "Desconhecido Chat");
  stranger = str.user;
  strangerContext = str.context;

  const startsAt = isoInDays(10, 19);
  const response = await organizerContext.request.post(
    `${API_URL}/api/v1/matches`,
    {
      headers: { Authorization: `Bearer ${organizer.token}` },
      data: {
        name: `Chat da partida ${Date.now()}`,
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
  const details = await organizerContext.request.get(
    `${API_URL}/api/v1/matches/${matchId}`,
    { headers: { Authorization: `Bearer ${organizer.token}` } },
  );
  occurrenceId = ((await details.json()) as { occurrenceId: string })
    .occurrenceId;
});

test("antes de participar, o desconhecido e o futuro participante não veem o chat", async () => {
  const page = await participantContext.newPage();
  await loginViaUi(page, participant.email);
  await openMatch(page);
  await expect(page.getByTestId("match-chat")).toHaveCount(0);
  await page.close();

  const denied = await participantContext.request.get(chatPath(), {
    headers: { Authorization: `Bearer ${participant.token}` },
  });
  expect(denied.status()).toBe(404);
});

test("o participante entra pela UI, o chat aparece e as mensagens chegam nos dois lados", async () => {
  const participantPage = await participantContext.newPage();
  await loginViaUi(participantPage, participant.email);
  await openMatch(participantPage);
  await participantPage.getByTestId("match-details-reserve").click();
  await expect(participantPage.getByTestId("match-chat")).toBeVisible({
    timeout: 20_000,
  });
  await expect(participantPage.getByTestId("chat-empty")).toBeVisible();

  const organizerPage = await organizerContext.newPage();
  await loginViaUi(organizerPage, organizer.email);
  await openMatch(organizerPage);
  await expect(organizerPage.getByTestId("match-chat")).toBeVisible();
  await organizerPage.getByTestId("chat-input").fill("Quem leva a bola?");
  await organizerPage.getByTestId("chat-send").click();
  await expect(organizerPage.getByTestId("chat-message")).toHaveCount(1);
  await expect(organizerPage.getByTestId("chat-input")).toHaveValue("");

  // Polling de ~10 s: o participante recebe sem recarregar.
  await expect(
    participantPage
      .getByTestId("chat-message")
      .filter({ hasText: "Quem leva a bola?" }),
  ).toBeVisible({ timeout: 30_000 });

  await participantPage.getByTestId("chat-input").fill("Eu levo!");
  await participantPage.getByTestId("chat-send").click();
  await expect(
    organizerPage.getByTestId("chat-message").filter({ hasText: "Eu levo!" }),
  ).toBeVisible({ timeout: 30_000 });

  await organizerPage.close();
  await participantPage.close();
});

test("o desconhecido continua sem chat, pela API e pela UI", async () => {
  const strangerChat = await strangerContext.request.get(chatPath(), {
    headers: { Authorization: `Bearer ${stranger.token}` },
  });
  expect(strangerChat.status()).toBe(404);

  const page = await strangerContext.newPage();
  await loginViaUi(page, stranger.email);
  await openMatch(page);
  await expect(page.getByTestId("match-chat")).toHaveCount(0);
  await page.close();
});

test("ao cancelar a vaga o participante perde o acesso e o organizador mantém o histórico", async () => {
  const page = await participantContext.newPage();
  await openMatch(page);
  await page.getByTestId("match-details-cancel-reservation").click();
  await page.getByTestId("match-details-cancel-reservation-confirm").click();
  await expect(page.getByTestId("match-chat")).toHaveCount(0, {
    timeout: 20_000,
  });
  await page.close();

  const denied = await participantContext.request.get(chatPath(), {
    headers: { Authorization: `Bearer ${participant.token}` },
  });
  expect(denied.status()).toBe(404);

  const organizerChat = await organizerContext.request.get(chatPath(), {
    headers: { Authorization: `Bearer ${organizer.token}` },
  });
  expect(organizerChat.status()).toBe(200);
  const body = (await organizerChat.json()) as {
    items: { text: string }[];
  };
  expect(body.items.map((item) => item.text)).toEqual([
    "Quem leva a bola?",
    "Eu levo!",
  ]);
});
