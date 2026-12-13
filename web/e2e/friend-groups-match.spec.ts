import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";
import { closeFilters, openFilters } from "./explorar-filters";

/**
 * E2E da integração de grupos com partidas (spec 0025): front real -> back real -> banco real, com três usuários.
 * O grupo e o membro entram por API (a jornada de grupos está em `friend-groups.spec.ts`). O organizador cria a
 * partida pela UI convidando a turma; o membro vê o aviso no feed e a partida na descoberta com o filtro "Minha
 * turma" (com o selo "Da sua turma"); quem não é da turma não vê a partida com o filtro.
 * Sequencial; usuários novos por execução (rate limits de convites).
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";

test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string; userId: string };

const openContexts: BrowserContext[] = [];

function uniqueEmail() {
  return `turma-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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

/** Data/hora local (formato de `<input type="datetime-local">`) a N dias no futuro. */
function localDateTimeInDays(days: number, hour: number): string {
  const date = new Date();
  date.setDate(date.getDate() + days);
  date.setHours(hour, 0, 0, 0);
  const pad = (value: number) => String(value).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

async function api(
  request: APIRequestContext,
  token: string,
  method: "post",
  path: string,
  data?: unknown,
) {
  const response = await request[method](`${API_URL}${path}`, {
    headers: { Authorization: `Bearer ${token}` },
    data,
  });
  expect(response.ok(), `${method} ${path}`).toBeTruthy();
  return response;
}

let owner: VerifiedUser;
let member: VerifiedUser;
let stranger: VerifiedUser;
let ownerContext: BrowserContext;
let memberContext: BrowserContext;
let strangerContext: BrowserContext;
const matchName = `Pelada da turma ${Date.now()}`;

test.afterAll(async () => {
  await Promise.all(
    openContexts.map((context) => context.close().catch(() => undefined)),
  );
});

test("prepara: organizador, grupo com um membro confirmado e um desconhecido", async ({
  browser,
}) => {
  const org = await createVerifiedUser(browser, "Organizadora Turma");
  owner = org.user;
  ownerContext = org.context;
  const mem = await createVerifiedUser(browser, "Membro Turma");
  member = mem.user;
  memberContext = mem.context;
  const str = await createVerifiedUser(browser, "Desconhecido Turma");
  stranger = str.user;
  strangerContext = str.context;

  const created = await api(
    ownerContext.request,
    owner.token,
    "post",
    "/api/v1/groups",
    {
      name: "Turma E2E",
    },
  );
  const group = (await created.json()) as { id: string };
  await api(
    ownerContext.request,
    owner.token,
    "post",
    `/api/v1/groups/${group.id}/invitations`,
    { query: member.email },
  );
  await api(
    memberContext.request,
    member.token,
    "post",
    `/api/v1/groups/${group.id}/invitations/accept`,
  );
});

test("organizador cria a partida pela UI convidando a turma e vê o resultado", async () => {
  const page = await ownerContext.newPage();
  await loginViaUi(page, owner.email);
  await page.goto("/partidas/criar");
  await expect(page.getByTestId("criar-partida-form")).toBeVisible();

  await expect(page.getByTestId("criar-partida-groups")).toContainText(
    "Turma E2E",
  );
  await page
    .getByTestId("criar-partida-groups")
    .getByRole("checkbox", { name: "Turma E2E" })
    .check();

  await page.getByTestId("criar-partida-name-input").fill(matchName);
  await page
    .getByTestId("criar-partida-sport-category-select")
    .selectOption("Futsal");
  await page
    .getByTestId("criar-partida-competition-level-select")
    .selectOption("Recreativo");
  await page.getByTestId("criar-partida-is-free-checkbox").check();
  await page
    .getByTestId("criar-partida-approval-mode-select")
    .selectOption("Automatic");
  await page
    .getByTestId("criar-partida-start-date-input")
    .fill(localDateTimeInDays(30, 19).slice(0, 10));
  await page
    .getByTestId("criar-partida-start-time-input")
    .fill(localDateTimeInDays(30, 19).slice(11, 16));
  await page.getByTestId("criar-partida-duration-select").selectOption("60");
  await page.getByTestId("criar-partida-total-capacity-input").fill("10");
  await page.getByTestId("criar-partida-minimum-players-input").fill("5");
  await page
    .getByTestId("criar-partida-address-street-input")
    .fill("Rua das Flores, 100");
  await page
    .getByTestId("criar-partida-address-neighborhood-input")
    .fill("Centro");
  await page.getByTestId("criar-partida-address-city-input").fill("São Paulo");
  await page.getByTestId("criar-partida-address-state-select").click();
  await page
    .getByTestId("criar-partida-address-state-select-option-SP")
    .click();
  await page
    .getByTestId("criar-partida-address-zip-code-input")
    .fill("01310-100");
  await page.getByTestId("criar-partida-submit").click();

  await expect(page.getByTestId("criar-partida-success")).toBeVisible({
    timeout: 20_000,
  });
  await expect(page.getByTestId("criar-partida-success-name")).toHaveText(
    matchName,
  );
  const result = page.getByTestId("criar-partida-group-results");
  await expect(result).toContainText("Turma E2E");
  await expect(result).toContainText("1 convidado(s)");
  await page.close();
});

test("o membro vê o aviso no feed e a vaga confirmada", async () => {
  const page = await memberContext.newPage();
  await loginViaUi(page, member.email);
  await page.goto("/notificacoes");
  await expect(
    page.getByText(`convidou você para ${matchName}: sua vaga está confirmada`),
  ).toBeVisible({ timeout: 15_000 });
  await page.close();
});

test("o membro encontra a partida da turma com o filtro 'Minha turma'; o desconhecido não", async () => {
  const memberPage = await memberContext.newPage();
  await loginViaUi(memberPage, member.email);
  await memberPage.goto("/explorar");
  await openFilters(memberPage);
  await memberPage.getByTestId("match-filters-from-my-groups").click();
  await closeFilters(memberPage);
  await expect(
    memberPage.getByTestId("match-card-name").filter({ hasText: matchName }),
  ).toBeVisible({ timeout: 15_000 });
  await expect(
    memberPage.getByTestId("match-card-from-my-groups").first(),
  ).toHaveText("Da sua turma");
  await memberPage.close();

  const strangerPage = await strangerContext.newPage();
  await loginViaUi(strangerPage, stranger.email);
  await strangerPage.goto("/explorar");
  await openFilters(strangerPage);
  await strangerPage.getByTestId("match-filters-from-my-groups").click();
  await closeFilters(strangerPage);
  await expect(strangerPage.getByTestId("explorar-empty")).toBeVisible({
    timeout: 15_000,
  });
  await expect(
    strangerPage.getByTestId("match-card-name").filter({ hasText: matchName }),
  ).toHaveCount(0);
  await strangerPage.close();
});
