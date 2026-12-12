import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E do Web Push (Tester, spec 0020 Fatia 5, `.plans/0020-push-notifications-plan.md`):
 * front real -> service worker real -> back real -> banco real, nada mockado
 * no nosso código. Só o serviço de push do navegador é simulado: o init script
 * troca `PushManager.prototype.subscribe/getSubscription` por uma assinatura
 * fake com endpoint da allowlist (A11) e a permissão vem de
 * `grantPermissions(["notifications"])`. O envio usa o sender fake de
 * Development; o gatilho é `POST /api/v1/dev/run-notification-pushes` e a
 * leitura é `GET /api/v1/dev/last-push?userId=…`. O push real com chaves VAPID
 * reais é verificação manual (Bruno).
 *
 * Cobre: ativar avisos em `/notificacoes` (PUT de assinatura); pedido de vaga
 * gera push para o organizador com texto seguro (sem nome de terceiros) e
 * link relativo; desativar manda o DELETE com o endpoint no CORPO (A10) e a
 * rota reescrita devolve 204.
 *
 * Sequencial: os passos dependem uns dos outros.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const WEB_ORIGIN = `http://localhost:${process.env.E2E_WEB_PORT ?? "3000"}`;
const PASSWORD = "Senha@123";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";
const FAKE_ENDPOINT = `https://fcm.googleapis.com/fcm/send/e2e-${Date.now()}-${Math.random().toString(36).slice(2)}`;
const FAKE_P256DH =
  "BNcRdreALRFXTkOOUHK1EtK2wtaz5Ry4YfYCA_0QTpQtUbVlUls0VJXg7A8u-Ts1XbjhazAkj7I99e8QcYP7DkM";
const FAKE_AUTH = "tBHItJI5svbpez7KI4CCXg";

test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string; userId: string };

const openContexts: BrowserContext[] = [];
let organizer: VerifiedUser;
let organizerContext: BrowserContext;
let organizerPage: Page;
let matchId = "";
let matchName = "";

function uniqueEmail() {
  return `push-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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

/** Troca o `PushManager` por uma assinatura fake com endpoint da allowlist (o service worker segue real). */
async function installFakePushManager(context: BrowserContext) {
  await context.addInitScript(
    ({ endpoint, p256dh, auth }) => {
      const state: { subscription: unknown } = { subscription: null };
      const build = (key: ArrayBuffer | null) => {
        const subscription = {
          endpoint,
          options: { applicationServerKey: key },
          toJSON: () => ({ endpoint, keys: { p256dh, auth } }),
          unsubscribe: async () => {
            state.subscription = null;
            return true;
          },
        };
        state.subscription = subscription;
        return subscription;
      };
      PushManager.prototype.subscribe = async function (options?: {
        applicationServerKey?: BufferSource | string | null;
      }) {
        const raw = options?.applicationServerKey;
        const key =
          raw && typeof raw !== "string"
            ? ((raw as Uint8Array).buffer.slice(0) as ArrayBuffer)
            : null;
        return build(key) as unknown as PushSubscription;
      };
      PushManager.prototype.getSubscription = async function () {
        return state.subscription as PushSubscription | null;
      };
    },
    { endpoint: FAKE_ENDPOINT, p256dh: FAKE_P256DH, auth: FAKE_AUTH },
  );
}

type PushPayload = { title: string; body: string; url: string; tag: string };

async function waitForLastPush(
  request: APIRequestContext,
  userId: string,
): Promise<PushPayload> {
  const url = `${API_URL}/api/v1/dev/last-push?userId=${userId}`;
  await expect
    .poll(
      async () => {
        const run = await request.post(
          `${API_URL}/api/v1/dev/run-notification-pushes`,
        );
        expect(
          run.status(),
          "run-notification-pushes deveria devolver 204",
        ).toBe(204);
        return (await request.get(url)).status();
      },
      { timeout: 30_000, intervals: [500, 1_000, 2_000] },
    )
    .toBe(200);
  return (await (await request.get(url)).json()) as PushPayload;
}

test.beforeAll(async ({ browser }) => {
  const created = await createVerifiedUser(browser, "Organizador Push");
  organizer = created.user;

  organizerContext = await browser.newContext();
  openContexts.push(organizerContext);
  await organizerContext.grantPermissions(["notifications"], {
    origin: WEB_ORIGIN,
  });
  await installFakePushManager(organizerContext);
  organizerPage = await organizerContext.newPage();
  await loginViaUi(organizerPage, organizer.email);

  matchName = `Push Teste ${Date.now()}`;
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

test.describe("Web Push (spec 0020, fatia 5)", () => {
  test("ativar avisos em /notificacoes assina o aparelho e registra no back", async () => {
    await organizerPage.goto("/notificacoes");

    const put = organizerPage.waitForRequest(
      (request) =>
        request.method() === "PUT" &&
        request.url().endsWith("/api/v1/me/push/subscription"),
    );
    await organizerPage
      .getByRole("button", { name: "Ativar avisos neste aparelho" })
      .click();

    const request = await put;
    expect(JSON.parse(request.postData() ?? "{}")).toEqual({
      endpoint: FAKE_ENDPOINT,
      keys: { p256dh: FAKE_P256DH, auth: FAKE_AUTH },
    });
    expect((await request.response())?.status()).toBe(200);
    await expect(
      organizerPage.getByRole("button", {
        name: "Desativar avisos neste aparelho",
      }),
    ).toBeVisible();
  });

  test("pedido de vaga gera push para o organizador, com texto seguro e link relativo", async ({
    browser,
  }) => {
    const { user, context } = await createVerifiedUser(
      browser,
      "Solicitante Push",
    );
    const page = await context.newPage();
    await loginViaUi(page, user.email);
    await page.goto(`/matches/${matchId}`);
    await page.getByTestId("match-details-reserve").click();
    await expect(page.getByTestId("match-details-pending-banner")).toBeVisible({
      timeout: 15_000,
    });

    const push = await waitForLastPush(
      organizerContext.request,
      organizer.userId,
    );

    expect(push.title).toBe("Novo pedido de vaga");
    expect(push.body).toContain(matchName);
    expect(push.body).not.toContain("Solicitante");
    expect(push.body).not.toContain(STREET);
    expect(push.url.startsWith(`/matches/${matchId}`)).toBe(true);
    expect(push.url.startsWith("//")).toBe(false);
    expect(Object.keys(push).sort()).toEqual(["body", "tag", "title", "url"]);
  });

  test("desativar avisos manda o endpoint no corpo do DELETE e a rota reescrita devolve 204", async () => {
    // Mesma página do primeiro teste (a assinatura fake vive na página; um reload a zeraria).
    await expect(organizerPage).toHaveURL(/\/notificacoes$/);

    const del = organizerPage.waitForRequest(
      (request) =>
        request.method() === "DELETE" &&
        request.url().includes("/api/v1/me/push/subscription"),
    );
    await organizerPage
      .getByRole("button", { name: "Desativar avisos neste aparelho" })
      .click();

    const request = await del;
    expect(request.url()).not.toContain("?");
    expect(JSON.parse(request.postData() ?? "{}")).toEqual({
      endpoint: FAKE_ENDPOINT,
    });
    expect((await request.response())?.status()).toBe(204);
    await expect(
      organizerPage.getByRole("button", {
        name: "Ativar avisos neste aparelho",
      }),
    ).toBeVisible();
  });
});
