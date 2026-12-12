import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E dos grupos de amigos (spec 0024, Fatia 5): front real -> back real -> banco real, com três usuários.
 * O criador cria o grupo, convida por e-mail exato (e vê o erro de quem não existe), o convidado vê o aviso no
 * feed e aceita (vira membro), outro convidado não acessa o grupo e recusa, o membro sai e o criador exclui.
 * Sequencial: os passos dependem uns dos outros; usuário novo por execução (rate limit de convites 5/min).
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";

test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string; userId: string };

const openContexts: BrowserContext[] = [];

function uniqueEmail() {
  return `grupos-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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

let owner: VerifiedUser;
let friend: VerifiedUser;
let other: VerifiedUser;
let ownerContext: BrowserContext;
let friendContext: BrowserContext;
let otherContext: BrowserContext;
let groupId = "";

test.afterAll(async () => {
  await Promise.all(
    openContexts.map((context) => context.close().catch(() => undefined)),
  );
});

test("criador cria o grupo e vê o convite para convidar amigos", async ({
  browser,
}) => {
  const org = await createVerifiedUser(browser, "Criadora Grupo");
  owner = org.user;
  ownerContext = org.context;
  const fr = await createVerifiedUser(browser, "Amigo Grupo");
  friend = fr.user;
  friendContext = fr.context;
  const ot = await createVerifiedUser(browser, "Outro Grupo");
  other = ot.user;
  otherContext = ot.context;

  const page = await ownerContext.newPage();
  await loginViaUi(page, owner.email);
  await page.goto("/grupos");
  await expect(page.getByTestId("groups-empty")).toBeVisible();

  await page.getByTestId("groups-create-name").fill("Turma E2E");
  await page.getByTestId("groups-create-submit").click();
  await expect(page).toHaveURL(/\/grupos\/[0-9a-f-]{36}$/, { timeout: 15_000 });
  groupId = page.url().split("/").pop() as string;
  await expect(page.getByTestId("group-name")).toHaveText("Turma E2E");
  await expect(page.getByTestId("group-empty-hint")).toBeVisible();
  await expect(page.getByTestId("group-delete")).toBeVisible();
  await expect(page.getByTestId("group-leave")).toHaveCount(0);
  await page.close();
});

test("convida por e-mail exato; quem não existe mostra erro específico", async () => {
  const page = await ownerContext.newPage();
  await loginViaUi(page, owner.email);
  await page.goto(`/grupos/${groupId}`);

  await page
    .getByTestId("group-invite-query")
    .fill("ninguem-existe@example.com");
  await page.getByTestId("group-invite-submit").click();
  await expect(page.getByTestId("group-message")).toContainText(
    "Não encontramos uma conta verificada",
  );

  await page.getByTestId("group-invite-query").fill(friend.email);
  await page.getByTestId("group-invite-submit").click();
  await expect(page.getByTestId("group-invitations")).toContainText(
    "convite pendente",
  );
  await expect(page.getByTestId("group-members").locator("li")).toHaveCount(1);
  await page.close();
});

test("o convidado vê o aviso no feed, aceita e vira membro", async () => {
  const page = await friendContext.newPage();
  await loginViaUi(page, friend.email);

  await page.goto("/notificacoes");
  await expect(
    page.getByText("convidou você para o grupo Turma E2E"),
  ).toBeVisible();

  await page.goto("/grupos");
  await expect(page.getByTestId("groups-invitations")).toContainText(
    "Turma E2E",
  );
  await page.getByTestId(`invitation-accept-${groupId}`).click();
  await expect(page.getByTestId(`group-item-${groupId}`)).toBeVisible();
  await expect(page.getByTestId("groups-invitations")).toHaveCount(0);

  await page.getByTestId(`group-item-${groupId}`).click();
  await expect(page.getByTestId("group-members").locator("li")).toHaveCount(2);
  // Membro comum: sem convidar/remover/excluir; pode sair.
  await expect(page.getByTestId("group-invite-query")).toHaveCount(0);
  await expect(page.getByTestId("group-delete")).toHaveCount(0);
  await expect(page.getByTestId("group-leave")).toBeVisible();
  await page.close();
});

test("o criador vê o aviso de entrada e o novo membro na lista", async () => {
  const page = await ownerContext.newPage();
  await loginViaUi(page, owner.email);
  await page.goto("/notificacoes");
  await expect(page.getByText("entrou no grupo Turma E2E")).toBeVisible();

  await page.goto(`/grupos/${groupId}`);
  await expect(page.getByTestId("group-members").locator("li")).toHaveCount(2);
  await expect(page.getByTestId("group-empty-hint")).toHaveCount(0);
  await page.close();
});

test("convidado pendente não acessa o grupo e recusa o convite", async () => {
  const ownerPage = await ownerContext.newPage();
  await loginViaUi(ownerPage, owner.email);
  await ownerPage.goto(`/grupos/${groupId}`);
  await ownerPage.getByTestId("group-invite-query").fill(other.email);
  await ownerPage.getByTestId("group-invite-submit").click();
  await expect(ownerPage.getByTestId("group-invitations")).toBeVisible();

  const page = await otherContext.newPage();
  await loginViaUi(page, other.email);
  await page.goto(`/grupos/${groupId}`);
  await expect(page.getByTestId("group-error")).toContainText(
    "Grupo não encontrado",
  );

  await page.goto("/grupos");
  await page.getByTestId(`invitation-decline-${groupId}`).click();
  await expect(page.getByTestId("groups-invitations")).toHaveCount(0);
  await expect(page.getByTestId("groups-empty")).toBeVisible();

  await ownerPage.reload();
  await expect(ownerPage.getByTestId("group-invitations")).toHaveCount(0);
  await expect(
    ownerPage.getByTestId("group-members").locator("li"),
  ).toHaveCount(2);
  await page.close();
  await ownerPage.close();
});

test("o membro sai do grupo e o criador exclui; depois ninguém acessa", async () => {
  const friendPage = await friendContext.newPage();
  await loginViaUi(friendPage, friend.email);
  await friendPage.goto(`/grupos/${groupId}`);
  await friendPage.getByTestId("group-leave").click();
  await expect(friendPage).toHaveURL("/grupos", { timeout: 15_000 });
  await expect(friendPage.getByTestId("groups-empty")).toBeVisible();

  const ownerPage = await ownerContext.newPage();
  await loginViaUi(ownerPage, owner.email);
  await ownerPage.goto(`/grupos/${groupId}`);
  await expect(
    ownerPage.getByTestId("group-members").locator("li"),
  ).toHaveCount(1);
  await ownerPage.getByTestId("group-delete").click();
  await ownerPage.getByTestId("group-delete-confirm").click();
  await expect(ownerPage).toHaveURL("/grupos", { timeout: 15_000 });
  await expect(ownerPage.getByTestId("groups-empty")).toBeVisible();

  await ownerPage.goto(`/grupos/${groupId}`);
  await expect(ownerPage.getByTestId("group-error")).toContainText(
    "Grupo não encontrado",
  );
  await friendPage.close();
  await ownerPage.close();
});
