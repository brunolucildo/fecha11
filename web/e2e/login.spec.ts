import { expect, test, type Page } from "@playwright/test";

/**
 * E2E de login, sessão e rotas protegidas (Tester, Fatia 3 da
 * `.plans/0003-login-session-protected-routes-plan.md`, R1/R4/R5/R6).
 * Front real → back real → banco real, igual a `e2e/register.spec.ts` — nada
 * mockado. Contas são criadas pelo próprio fluxo de cadastro + confirmação
 * (`GET /api/v1/dev/last-email` para o link, `FakeVerificationEmailSender`).
 *
 * Serial (`mode: "serial"`) para não estourar o rate limit de
 * `AuthEndpoints` por IP (`appsettings.Development.json`: 100/janela, bem
 * acima do volume desta suíte).
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const FRONT_ORIGIN = `http://localhost:${process.env.E2E_WEB_PORT ?? "3000"}`;
const PASSWORD = "Senha@123";

test.describe.configure({ mode: "serial", timeout: 90_000 });

function uniqueEmail() {
  return `login-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

async function registerViaUi(page: Page, email: string) {
  await page.goto("/cadastro");
  await page.getByLabel("Nome completo").fill("Teste Login");
  await page.getByLabel("E-mail").fill(email);
  await page.getByLabel("Senha", { exact: true }).fill(PASSWORD);
  await page.getByLabel("Confirmar senha").fill(PASSWORD);
  await page.getByRole("button", { name: "Criar conta" }).click();
  await expect(page).toHaveURL(
    `/verifique-seu-email?email=${encodeURIComponent(email)}`,
    { timeout: 15_000 },
  );
}

async function confirmViaLastEmail(page: Page, email: string) {
  let confirmationLink = "";
  await expect(async () => {
    const response = await page.request.get(
      `${API_URL}/api/v1/dev/last-email?to=${encodeURIComponent(email)}`,
    );
    expect(response.ok()).toBeTruthy();
    const body = (await response.json()) as { confirmationLink: string };
    expect(body.confirmationLink).toBeTruthy();
    confirmationLink = body.confirmationLink;
  }).toPass({ timeout: 30_000 });

  await page.goto(confirmationLink);
  await expect(page.getByTestId("confirmar-email-status")).toContainText(
    "conta verificada",
    { timeout: 15_000, ignoreCase: true },
  );
}

async function fillLoginAndSubmit(page: Page, email: string) {
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(PASSWORD);
  await page.getByTestId("login-submit").click();
}

// Conta verificada compartilhada pelos testes em série (criada uma vez).
let verifiedEmail = "";

test.beforeAll(async ({ browser }) => {
  verifiedEmail = uniqueEmail();
  const context = await browser.newContext();
  const page = await context.newPage();
  await registerViaUi(page, verifiedEmail);
  await confirmViaLastEmail(page, verifiedEmail);
  await context.close();
});

test.describe("login — caminho feliz completo", () => {
  test("login → /perfil → reload mantém a sessão → logout → /perfil volta para /login", async ({
    page,
    context,
  }) => {
    await page.goto("/login");
    await fillLoginAndSubmit(page, verifiedEmail);

    await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
    await expect(page.getByTestId("perfil-email")).toHaveText(verifiedEmail);

    // Reload: prova que a renovação silenciosa via cookie HttpOnly funciona de
    // verdade, não só o estado do React em memória (que sumiria no reload).
    await page.reload();
    await expect(page).toHaveURL("/perfil");
    await expect(page.getByTestId("perfil-email")).toHaveText(verifiedEmail, {
      timeout: 15_000,
    });

    // Spec 0030 (R7): Sair leva à home (/), não mais ao login.
    await page.getByTestId("logout-button").click();
    await expect(page).toHaveURL("/", { timeout: 15_000 });

    // Sessão realmente encerrada no servidor/cookie, não só na UI.
    const cookies = await context.cookies();
    expect(cookies.find((c) => c.name === "fecha11_refresh")).toBeUndefined();

    await page.goto("/perfil");
    await expect(page).toHaveURL(/\/login\?redirect=/, { timeout: 15_000 });
  });
});

test.describe("login — redirecionamento de rota protegida", () => {
  test("visitante sem sessão em /perfil é redirecionado pelo proxy antes de qualquer API, e volta para /perfil após logar", async ({
    browser,
  }) => {
    // Contexto novo, sem nenhum cookie: isolado dos outros testes.
    const context = await browser.newContext();
    const page = await context.newPage();

    const apiRequests: string[] = [];
    page.on("request", (request) => {
      if (request.url().includes("/api/v1/")) {
        apiRequests.push(request.url());
      }
    });

    let apiRequestsBeforeRedirect = -1;
    let redirectStatus = 0;
    let redirectLocation = "";
    page.on("response", (response) => {
      if (
        apiRequestsBeforeRedirect === -1 &&
        new URL(response.url()).pathname === "/perfil" &&
        response.status() >= 300 &&
        response.status() < 400
      ) {
        redirectStatus = response.status();
        redirectLocation = response.headers()["location"] ?? "";
        apiRequestsBeforeRedirect = apiRequests.length;
      }
    });

    await page.goto("/perfil");

    await expect(page).toHaveURL(/\/login\?redirect=/, { timeout: 15_000 });
    await expect(page).toHaveURL(/\/login\?redirect=%2Fperfil$/);

    // Prova que é o proxy (edge) e não um redirecionamento client-side depois
    // de uma tentativa de API: o 3xx veio sem nenhuma chamada prévia a /api/v1.
    expect(redirectStatus).toBeGreaterThanOrEqual(300);
    expect(redirectStatus).toBeLessThan(400);
    expect(redirectLocation).toContain("/login?redirect=");
    expect(apiRequestsBeforeRedirect).toBe(0);

    await fillLoginAndSubmit(page, verifiedEmail);

    // Volta para /perfil (não para uma página default): o ?redirect= funcionou
    // de ponta a ponta.
    await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
    await expect(page.getByTestId("perfil-email")).toHaveText(verifiedEmail);

    await context.close();
  });
});

test.describe("login — rewrite do Next.js está em uso de verdade", () => {
  test("POST /api/v1/auth/login sai da origem do front (rewrite), não direto para o back", async ({
    page,
  }) => {
    await page.goto("/login");

    const requestPromise = page.waitForRequest(
      (request) =>
        request.method() === "POST" &&
        request.url().includes("/api/v1/auth/login"),
    );
    const responsePromise = page.waitForResponse(
      (response) =>
        response.request().method() === "POST" &&
        response.url().includes("/api/v1/auth/login"),
    );

    await fillLoginAndSubmit(page, verifiedEmail);

    const request = await requestPromise;
    const response = await responsePromise;

    // Destino da chamada do navegador: a própria origem do front (porta do front),
    // nunca a porta do back (5047).
    expect(new URL(request.url()).origin).toBe(FRONT_ORIGIN);
    expect(request.url()).not.toContain(":5047");
    // O rewrite entrega a resposta do back (200) através do front.
    expect(response.status()).toBe(200);
    expect(new URL(response.url()).origin).toBe(FRONT_ORIGIN);

    await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
  });
});

test.describe("login — conta não verificada", () => {
  test("mostra mensagem de e-mail não verificado com link de reenvio e não entra em /perfil", async ({
    page,
  }) => {
    const unverifiedEmail = uniqueEmail();
    await registerViaUi(page, unverifiedEmail);

    // Sem confirmar o e-mail: tenta logar pelo fluxo de login real.
    await page.goto("/login");
    await fillLoginAndSubmit(page, unverifiedEmail);

    await expect(page.getByTestId("login-error")).toContainText(
      "Confirme seu e-mail para entrar.",
      { timeout: 15_000 },
    );
    await expect(page.getByTestId("login-resend-link")).toHaveAttribute(
      "href",
      `/verifique-seu-email?email=${encodeURIComponent(unverifiedEmail)}`,
    );

    // A página não navega para /perfil em nenhum momento após o erro.
    await expect(page).toHaveURL(/\/login$/);
    expect(new URL(page.url()).pathname).not.toBe("/perfil");
  });
});
