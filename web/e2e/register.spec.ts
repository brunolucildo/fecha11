import { expect, test } from "@playwright/test";

/**
 * E2E do caminho feliz completo de cadastro + verificação de e-mail (Fatia
 * 4, `.plans/0002-user-registration-email-verification-plan.md`): front real
 * → back real → banco real → Hangfire real, igual a `web/e2e/health.spec.ts`
 * — nada mockado. Lê o e-mail "enviado" via `GET /api/v1/dev/last-email`
 * (endpoint de dev do back, só existe em `Development`, já no ar graças ao
 * `webServer` do Playwright).
 *
 * Os 3 testes rodam em série (`mode: "serial"`) e compartilham um único
 * e-mail de cadastro bem-sucedido entre o caminho feliz e o teste de e-mail
 * duplicado — mantém o total de chamadas aos endpoints de autenticação bem
 * abaixo do limite de 5/min por IP (rate limiter do back, `Program.cs`),
 * que todos os testes deste arquivo compartilham (mesmo IP, `localhost`).
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";

function uniqueEmail() {
  return `teste-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

// `timeout: 60_000` (acima do default de 30s): o job real do Hangfire
// (envio do e-mail) é assíncrono e depende do polling do servidor contra o
// Postgres, não de um mock instantâneo.
test.describe.configure({ mode: "serial", timeout: 60_000 });

test.describe("cadastro e verificação de e-mail — caminho feliz", () => {
  const email = uniqueEmail();

  test("cadastro redireciona para verifique-seu-email e o link do e-mail confirma a conta", async ({
    page,
  }) => {
    // R8 (lado do front): nenhuma mensagem de console pode conter a senha
    // nem o token de confirmação durante o fluxo inteiro.
    const consoleTexts: string[] = [];
    page.on("console", (message) => consoleTexts.push(message.text()));

    await page.goto("/cadastro");

    await page.getByLabel("Nome completo").fill("Maria da Silva");
    await page.getByLabel("E-mail").fill(email);
    await page.getByLabel("Senha", { exact: true }).fill("Senha@123");
    await page.getByLabel("Confirmar senha").fill("Senha@123");
    await page.getByRole("button", { name: "Criar conta" }).click();

    await expect(page).toHaveURL(
      `/verifique-seu-email?email=${encodeURIComponent(email)}`,
      { timeout: 15_000 },
    );
    await expect(page.getByTestId("verifique-seu-email-card")).toContainText(
      email,
    );

    // E-mail "enviado" pelo fake de desenvolvimento (`FakeVerificationEmailSender`),
    // via o job real do Hangfire — não há mock neste teste.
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

    const confirmationToken = new URL(confirmationLink).searchParams.get(
      "token",
    );
    expect(confirmationToken).toBeTruthy();
    const allConsole = consoleTexts.join("\n");
    expect(allConsole).not.toContain(PASSWORD);
    expect(allConsole).not.toContain(confirmationToken!);
  });

  test("e-mail duplicado mostra mensagem genérica de e-mail já cadastrado", async ({
    page,
  }) => {
    await page.goto("/cadastro");

    await page.getByLabel("Nome completo").fill("Maria da Silva");
    await page.getByLabel("E-mail").fill(email);
    await page.getByLabel("Senha", { exact: true }).fill("Senha@123");
    await page.getByLabel("Confirmar senha").fill("Senha@123");
    await page.getByRole("button", { name: "Criar conta" }).click();

    await expect(page.getByTestId("cadastro-error")).toContainText(
      "já cadastrado",
      { timeout: 15_000 },
    );
    // Nunca redireciona para a tela de verificação quando o cadastro falha.
    await expect(page).toHaveURL("/cadastro");
  });

  test("senha fraca mostra a mensagem de política de senha", async ({
    page,
  }) => {
    await page.goto("/cadastro");

    await page.getByLabel("Nome completo").fill("João Souza");
    await page.getByLabel("E-mail").fill(uniqueEmail());
    await page.getByLabel("Senha", { exact: true }).fill("abc123");
    await page.getByLabel("Confirmar senha").fill("abc123");
    await page.getByRole("button", { name: "Criar conta" }).click();

    await expect(page.getByTestId("cadastro-error")).toContainText(
      "mínimo 8 caracteres",
      { timeout: 15_000 },
    );
  });
});
