import { expect, test, type Page } from "@playwright/test";

/**
 * E2E completo da spec 0004 "Recuperação e troca de senha"
 * (`.plans/0004-password-recovery-change-plan.md`, Fatia 3, R3/R5/R6/R7).
 * Front real → back real → banco real → Hangfire real, igual a
 * `e2e/login.spec.ts` e `e2e/register.spec.ts` — nada mockado.
 *
 * Dois caminhos felizes:
 *  1. Recuperação: `/esqueci-minha-senha` → link capturado pelo endpoint de
 *     desenvolvimento `GET /api/v1/dev/last-password-reset-email` (fake sender)
 *     → `/redefinir-senha` → `/login` → entra só com a senha NOVA.
 *  2. Troca autenticada: login → `/perfil` → `/perfil/senha` → troca → segue
 *     logado (R7) → desloga → só a senha NOVA entra.
 *
 * Serial (`mode: "serial"`): a conta é compartilhada entre os dois caminhos
 * e o rate limit de `AuthEndpoints` é por IP (`appsettings.Development.json`).
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD_ORIGINAL = "Senha@123";
const PASSWORD_AFTER_RESET = "Nova@Senha456";
const PASSWORD_AFTER_CHANGE = "Troca@Senha789";

test.describe.configure({ mode: "serial", timeout: 120_000 });

function uniqueEmail() {
  return `recuperar-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

async function registerViaUi(page: Page, email: string) {
  await page.goto("/cadastro");
  await page.getByLabel("Nome completo").fill("Teste Recuperacao");
  await page.getByLabel("E-mail").fill(email);
  await page.getByLabel("Senha", { exact: true }).fill(PASSWORD_ORIGINAL);
  await page.getByLabel("Confirmar senha").fill(PASSWORD_ORIGINAL);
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

async function loginViaUi(page: Page, email: string, password: string) {
  await page.goto("/login");
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(password);
  await page.getByTestId("login-submit").click();
}

// Conta verificada compartilhada pelos testes em série (criada uma vez).
let accountEmail = "";

test.beforeAll(async ({ browser }) => {
  accountEmail = uniqueEmail();
  const context = await browser.newContext();
  const page = await context.newPage();
  await registerViaUi(page, accountEmail);
  await confirmViaLastEmail(page, accountEmail);
  await context.close();
});

test.describe("recuperação de senha — caminho feliz completo", () => {
  test("esqueci a senha → link do e-mail → redefinir → login só com a senha nova", async ({
    page,
  }) => {
    // R8 (lado do front): nenhuma mensagem de console pode conter a senha
    // antiga, a nova nem o token do link.
    const consoleTexts: string[] = [];
    page.on("console", (message) => consoleTexts.push(message.text()));

    await page.goto("/esqueci-minha-senha");
    await page.getByTestId("esqueci-senha-email-input").fill(accountEmail);
    await page.getByTestId("esqueci-senha-submit").click();

    await expect(page.getByTestId("esqueci-senha-feedback")).toBeVisible({
      timeout: 15_000,
    });

    // E-mail "enviado" pelo fake de desenvolvimento via o job real do Hangfire.
    let resetLink = "";
    await expect(async () => {
      const response = await page.request.get(
        `${API_URL}/api/v1/dev/last-password-reset-email?to=${encodeURIComponent(accountEmail)}`,
      );
      expect(response.ok()).toBeTruthy();
      const body = (await response.json()) as { resetLink: string };
      expect(body.resetLink).toBeTruthy();
      resetLink = body.resetLink;
    }).toPass({ timeout: 30_000 });

    const token = new URL(resetLink).searchParams.get("token");
    expect(token).toBeTruthy();

    await page.goto(resetLink);
    await page
      .getByTestId("redefinir-senha-new-password-input")
      .fill(PASSWORD_AFTER_RESET);
    await page
      .getByTestId("redefinir-senha-confirmation-input")
      .fill(PASSWORD_AFTER_RESET);
    await page.getByTestId("redefinir-senha-submit").click();

    await expect(page.getByTestId("redefinir-senha-status")).toContainText(
      "Senha redefinida com sucesso",
      { timeout: 15_000 },
    );
    await page.getByTestId("redefinir-senha-login-link").click();
    await expect(page).toHaveURL(/\/login$/, { timeout: 15_000 });

    // Senha antiga não entra mais.
    await loginViaUi(page, accountEmail, PASSWORD_ORIGINAL);
    await expect(page.getByTestId("login-error")).toBeVisible({
      timeout: 15_000,
    });
    await expect(page).toHaveURL(/\/login/);

    // Senha nova entra.
    await loginViaUi(page, accountEmail, PASSWORD_AFTER_RESET);
    await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
    await expect(page.getByTestId("perfil-email")).toHaveText(accountEmail);

    const allConsole = consoleTexts.join("\n");
    expect(allConsole).not.toContain(PASSWORD_ORIGINAL);
    expect(allConsole).not.toContain(PASSWORD_AFTER_RESET);
    expect(allConsole).not.toContain(token!);
  });
});

test.describe("troca de senha autenticada — caminho feliz completo", () => {
  test("login → /perfil → /perfil/senha → troca → continua logado → desloga → só a senha nova entra", async ({
    page,
    context,
  }) => {
    // Senha atual para este teste é a definida pelo caminho de recuperação.
    await loginViaUi(page, accountEmail, PASSWORD_AFTER_RESET);
    await expect(page).toHaveURL("/perfil", { timeout: 15_000 });

    await page.getByTestId("trocar-senha-link").click();
    await expect(page).toHaveURL("/perfil/senha", { timeout: 15_000 });

    await page
      .getByTestId("trocar-senha-current-password-input")
      .fill(PASSWORD_AFTER_RESET);
    await page
      .getByTestId("trocar-senha-new-password-input")
      .fill(PASSWORD_AFTER_CHANGE);
    await page
      .getByTestId("trocar-senha-confirmation-input")
      .fill(PASSWORD_AFTER_CHANGE);
    await page.getByTestId("trocar-senha-submit").click();

    await expect(page.getByTestId("trocar-senha-status")).toContainText(
      "Senha trocada com sucesso",
      { timeout: 15_000 },
    );

    // R7: a troca não desloga a sessão atual — o link de volta leva ao perfil logado.
    await expect(page).toHaveURL("/perfil/senha");
    await page.getByTestId("trocar-senha-perfil-link").click();
    await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
    await expect(page.getByTestId("perfil-email")).toHaveText(accountEmail, {
      timeout: 15_000,
    });

    // Desloga e prova que a sessão foi realmente encerrada.
    // Spec 0030 (R7): Sair leva à home (/), não mais ao login.
    await page.getByTestId("logout-button").click();
    await expect(page).toHaveURL("/", { timeout: 15_000 });
    const cookies = await context.cookies();
    expect(cookies.find((c) => c.name === "fecha11_refresh")).toBeUndefined();

    // Senha antiga (da recuperação) não entra mais.
    await loginViaUi(page, accountEmail, PASSWORD_AFTER_RESET);
    await expect(page.getByTestId("login-error")).toBeVisible({
      timeout: 15_000,
    });
    await expect(page).toHaveURL(/\/login/);

    // Só a senha nova (da troca) entra.
    await loginViaUi(page, accountEmail, PASSWORD_AFTER_CHANGE);
    await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
    await expect(page.getByTestId("perfil-email")).toHaveText(accountEmail);
  });
});
