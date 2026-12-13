import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E da assinatura do organizador (spec 0029): front real -> back real (gateway simulado) -> banco real.
 * Sem assinatura o organizador tem no máximo 50 partidas ativas no E2E (limite configurado; o 51º pedido recebe 409 match-limit-reached);
 * assina pela tela `/assinatura` (checkout simulado), passa a criar sem limite, a partida dele sai com
 * `isFeatured` na busca; cancela pela tela e mantém o benefício até o fim do período. Sequencial; usuário novo
 * por execução. Exige a API com `Billing__Provider=Fake` (ver `playwright.config.ts`).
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
let organizerContext: BrowserContext;
let organizerPage: Page;

// Um dia distante e aleatório, para a busca por data conter só as partidas deste teste.
// Limite gratuito configurado na API do E2E (`Billing__FreeActiveMatchLimit` em `playwright.config.ts`).
const FREE_LIMIT = 50;

const DAY_OFFSET = 400 + Math.floor(Math.random() * 300);

// Partidas criadas aqui são canceladas ao final: o assinante fica em destaque (primeiro na busca) e, se elas
// continuassem ativas, empurrariam as partidas de outros specs para fora da primeira página da listagem.
const createdMatchIds: string[] = [];

test.afterAll(async () => {
  for (const id of createdMatchIds) {
    await organizerContext?.request
      .post(`${API_URL}/api/v1/matches/${id}/cancel`, {
        headers: { Authorization: `Bearer ${organizer.token}` },
      })
      .catch(() => undefined);
  }
  await Promise.all(
    openContexts.map((context) => context.close().catch(() => undefined)),
  );
});

async function postMatch(name: string, hour: number) {
  const startsAt = isoInDays(DAY_OFFSET, hour);
  const response = await organizerContext.request.post(
    `${API_URL}/api/v1/matches`,
    {
      headers: { Authorization: `Bearer ${organizer.token}` },
      data: {
        name,
        description: "Partida da assinatura",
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
          new Date(startsAt).getTime() + 60 * 60 * 1000,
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
  if (response.status() === 201) {
    createdMatchIds.push(((await response.json()) as { id: string }).id);
  }
  return response;
}

test("prepara: organizador novo, logado, com a cobrança simulada ligada", async ({
  browser,
}) => {
  ({ user: organizer, context: organizerContext } = await createVerifiedUser(
    browser,
    "Organizador Assinante",
  ));
  organizerPage = await organizerContext.newPage();
  await loginViaUi(organizerPage, organizer.email);

  const state = await organizerContext.request.get(
    `${API_URL}/api/v1/me/subscription`,
    { headers: { Authorization: `Bearer ${organizer.token}` } },
  );
  expect(state.ok()).toBeTruthy();
  expect(
    ((await state.json()) as { enabled: boolean }).enabled,
    "a API do E2E deve rodar com Billing__Provider=Fake",
  ).toBe(true);
});

test("sem assinatura: 50 partidas passam e a 51ª recebe 409 match-limit-reached", async () => {
  for (let i = 1; i <= FREE_LIMIT; i++) {
    const response = await postMatch(`Limite ${i}`, 8 + (i % 14));
    expect(response.status()).toBe(201);
  }
  const blocked = await postMatch(`Limite ${FREE_LIMIT + 1}`, 22);
  expect(blocked.status()).toBe(409);
  expect(((await blocked.json()) as { type: string }).type).toBe(
    "https://fecha11.app/errors/match-limit-reached",
  );
});

test("assina pela tela com o checkout simulado e passa a criar sem limite", async () => {
  await organizerPage.goto("/perfil");
  await expect(organizerPage.getByTestId("assinatura-link")).toBeVisible({
    timeout: 15_000,
  });
  await organizerPage.getByTestId("assinatura-link").click();

  await expect(
    organizerPage.getByTestId("subscription-benefits"),
  ).toContainText(`até ${FREE_LIMIT}`);
  await organizerPage.getByTestId("subscription-subscribe").click();

  await expect(organizerPage).toHaveURL(/\/assinatura\/checkout-simulado$/, {
    timeout: 15_000,
  });
  await organizerPage.getByTestId("checkout-simulado-concluir").click();

  await expect(organizerPage).toHaveURL(/\/assinatura$/, { timeout: 15_000 });
  await expect(organizerPage.getByTestId("subscription-active")).toBeVisible({
    timeout: 15_000,
  });
  await expect(organizerPage.getByTestId("subscription-period")).toContainText(
    "Período atual até",
  );

  const response = await postMatch("Depois de assinar", 23);
  expect(response.status()).toBe(201);
});

test("a partida do assinante aparece em destaque na busca", async () => {
  const date = isoInDays(DAY_OFFSET, 12).slice(0, 10);
  const list = await organizerContext.request.get(
    `${API_URL}/api/v1/matches?startsOnDate=${date}&pageSize=50`,
    { headers: { Authorization: `Bearer ${organizer.token}` } },
  );
  expect(list.ok()).toBeTruthy();
  const items = (
    (await list.json()) as {
      items: { name: string; isFeatured: boolean }[];
    }
  ).items;
  const mine = items.filter(
    (item) =>
      item.name.startsWith("Limite") || item.name === "Depois de assinar",
  );
  expect(mine.length).toBeGreaterThanOrEqual(4);
  expect(mine.every((item) => item.isFeatured)).toBe(true);
});

test("cancela pela tela: mantém o benefício até o fim do período", async () => {
  await organizerPage.goto("/assinatura");
  await organizerPage.getByTestId("subscription-cancel").click();
  await organizerPage.getByTestId("subscription-cancel-confirm").click();

  await expect(organizerPage.getByTestId("subscription-period")).toContainText(
    "Cancelamento agendado",
    { timeout: 15_000 },
  );
  await expect(organizerPage.getByTestId("subscription-cancel")).toHaveCount(0);

  // O benefício continua: ainda cria partida além do limite gratuito.
  const response = await postMatch("Depois de cancelar", 21);
  expect(response.status()).toBe(201);
});
