import { expect, test, type Page } from "@playwright/test";

/**
 * E2E da spec 0005 "User profile & preferences"
 * (`.plans/0005-user-profile-preferences-plan.md`, Fatia 3, R1–R4).
 * Front real → back real → banco real — nada mockado, mesmo padrão de
 * `e2e/password-recovery.spec.ts`:
 *   registro via UI → confirmação de e-mail pelo endpoint de desenvolvimento
 *   `GET /api/v1/dev/last-email` → login via UI → `/perfil`.
 *
 * Serial (`mode: "serial"`): os três testes compartilham uma conta criada uma
 * vez no `beforeAll`, e cada um assume o estado deixado pelo anterior (o
 * terceiro confere que o valor válido do primeiro continua no banco).
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";

const NEW_PHONE = "11977776666";
const NEW_STREET = "Avenida Paulista, 1000";
const NEW_CITY = "São Paulo";
const NEW_CITY_ALT = "Campinas";
const NEW_STATE = "SP";
const NEW_ZIP = "01310100";
const NEW_BIRTH_DATE = "1990-05-10";

const INVALID_ZIP = "123";

test.describe.configure({ mode: "serial", timeout: 120_000 });

function uniqueEmail() {
  return `perfil-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

async function registerViaUi(page: Page, email: string) {
  await page.goto("/cadastro");
  await page.getByLabel("Nome completo").fill("Teste Perfil");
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

async function loginViaUi(page: Page, email: string, password: string) {
  await page.goto("/login");
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(password);
  await page.getByTestId("login-submit").click();
  await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
}

/** Espera o formulário de Dados pessoais em /perfil/dados (leitura concluída). */
async function waitForDadosLoaded(page: Page) {
  await expect(page.getByTestId("perfil-dados-form")).toBeVisible({
    timeout: 15_000,
  });
}

/** Espera o formulário de Preferências esportivas em /perfil/preferencias (leitura concluída). */
async function waitForPreferenciasLoaded(page: Page) {
  await expect(page.getByTestId("perfil-preferencias-form")).toBeVisible({
    timeout: 15_000,
  });
}

/** Espera o cabeçalho de /perfil (nome de exibição, leitura concluída). */
async function waitForPerfilLoaded(page: Page) {
  await expect(page.getByTestId("perfil-display-name")).toBeVisible({
    timeout: 15_000,
  });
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

test.describe("perfil — dados pessoais e preferências", () => {
  test("edita dados pessoais, salva e os valores persistem após recarregar", async ({
    page,
  }) => {
    await loginViaUi(page, accountEmail, PASSWORD);
    await page.goto("/perfil/dados");
    await waitForDadosLoaded(page);

    await page.getByTestId("perfil-dados-birthdate-input").fill(NEW_BIRTH_DATE);
    await page.getByTestId("perfil-dados-phone-input").fill(NEW_PHONE);
    await page.getByTestId("perfil-dados-street-input").fill(NEW_STREET);
    await page.getByTestId("perfil-dados-city-input").fill(NEW_CITY);
    await page.getByTestId("perfil-dados-state-input").fill(NEW_STATE);
    await page.getByTestId("perfil-dados-zipcode-input").fill(NEW_ZIP);
    await page.getByTestId("perfil-dados-save").click();

    await expect(page.getByTestId("perfil-dados-status")).toBeVisible({
      timeout: 15_000,
    });

    await page.reload();
    await waitForDadosLoaded(page);

    await expect(page.getByTestId("perfil-dados-birthdate-input")).toHaveValue(
      NEW_BIRTH_DATE,
    );
    await expect(page.getByTestId("perfil-dados-phone-input")).toHaveValue(
      "(11) 97777-6666",
    );
    await expect(page.getByTestId("perfil-dados-street-input")).toHaveValue(
      NEW_STREET,
    );
    await expect(page.getByTestId("perfil-dados-city-input")).toHaveValue(
      NEW_CITY,
    );
    await expect(page.getByTestId("perfil-dados-state-input")).toHaveValue(
      NEW_STATE,
    );
    await expect(page.getByTestId("perfil-dados-zipcode-input")).toHaveValue(
      "01310-100",
    );
  });

  test("marca categoria esportiva e dia da semana, salva e os checkboxes continuam marcados após recarregar", async ({
    page,
  }) => {
    await loginViaUi(page, accountEmail, PASSWORD);
    await page.goto("/perfil/preferencias");
    await waitForPreferenciasLoaded(page);

    await expect(
      page.getByTestId("preferencias-sport-futsal"),
    ).not.toBeChecked();
    await expect(
      page.getByTestId("preferencias-weekday-saturday"),
    ).not.toBeChecked();

    await page.getByTestId("preferencias-sport-futsal").check();
    await page.getByTestId("preferencias-weekday-saturday").check();
    await page.getByTestId("perfil-preferencias-save").click();

    await expect(page.getByTestId("perfil-preferencias-status")).toBeVisible({
      timeout: 15_000,
    });

    await page.reload();
    await waitForPreferenciasLoaded(page);

    await expect(page.getByTestId("preferencias-sport-futsal")).toBeChecked();
    await expect(
      page.getByTestId("preferencias-weekday-saturday"),
    ).toBeChecked();
    await expect(
      page.getByTestId("preferencias-sport-society"),
    ).not.toBeChecked();
  });

  test("CEP inválido mostra erro em dados pessoais e não é persistido", async ({
    page,
  }) => {
    await loginViaUi(page, accountEmail, PASSWORD);
    await page.goto("/perfil/dados");
    await waitForDadosLoaded(page);

    await page.getByTestId("perfil-dados-zipcode-input").fill(INVALID_ZIP);
    await page.getByTestId("perfil-dados-save").click();

    await expect(page.getByTestId("perfil-dados-error")).toBeVisible({
      timeout: 15_000,
    });
    // Formulário continua visível com o valor digitado.
    await expect(page.getByTestId("perfil-dados-zipcode-input")).toHaveValue(
      INVALID_ZIP,
    );

    // Após recarregar, volta o CEP válido salvo pelo primeiro teste.
    await page.reload();
    await waitForDadosLoaded(page);

    await expect(page.getByTestId("perfil-dados-zipcode-input")).toHaveValue(
      "01310-100",
    );
    await expect(
      page.getByTestId("perfil-dados-zipcode-input"),
    ).not.toHaveValue(INVALID_ZIP);
  });

  test("de /perfil, o atalho Dados pessoais abre /perfil/dados; salvar e Voltar levam de volta a /perfil", async ({
    page,
  }) => {
    await loginViaUi(page, accountEmail, PASSWORD);
    await waitForPerfilLoaded(page);

    await page.getByTestId("perfil-dados-link").click();
    await expect(page).toHaveURL("/perfil/dados", { timeout: 15_000 });
    await waitForDadosLoaded(page);

    // Troca a cidade para habilitar Salvar (o valor salvo até aqui é outro).
    await page.getByTestId("perfil-dados-city-input").fill(NEW_CITY_ALT);
    await page.getByTestId("perfil-dados-save").click();
    await expect(page.getByTestId("perfil-dados-status")).toBeVisible({
      timeout: 15_000,
    });

    await page.getByTestId("perfil-voltar-link").click();
    await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
    await waitForPerfilLoaded(page);
  });

  test("de /perfil, o atalho Preferências esportivas abre /perfil/preferencias; salvar e Voltar levam de volta a /perfil", async ({
    page,
  }) => {
    await loginViaUi(page, accountEmail, PASSWORD);
    await waitForPerfilLoaded(page);

    await page.getByTestId("perfil-preferencias-link").click();
    await expect(page).toHaveURL("/perfil/preferencias", { timeout: 15_000 });
    await waitForPreferenciasLoaded(page);

    // Alterna Campo para habilitar Salvar (a alteração fica salva no banco).
    await page.getByTestId("preferencias-sport-campo").click();
    await page.getByTestId("perfil-preferencias-save").click();
    await expect(page.getByTestId("perfil-preferencias-status")).toBeVisible({
      timeout: 15_000,
    });

    await page.getByTestId("perfil-voltar-link").click();
    await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
    await waitForPerfilLoaded(page);
  });

  test("sem sessão, abrir /perfil/preferencias cai no login com redirect para a própria rota", async ({
    browser,
  }) => {
    const context = await browser.newContext();
    const page = await context.newPage();
    await page.goto("/perfil/preferencias");

    await expect(page).toHaveURL(
      /\/login\?redirect=%2Fperfil%2Fpreferencias$/,
      {
        timeout: 15_000,
      },
    );
    await context.close();
  });

  test("sem sessão, abrir /perfil/dados cai no login com redirect para a própria rota", async ({
    browser,
  }) => {
    const context = await browser.newContext();
    const page = await context.newPage();
    await page.goto("/perfil/dados");

    await expect(page).toHaveURL(/\/login\?redirect=%2Fperfil%2Fdados$/, {
      timeout: 15_000,
    });
    await context.close();
  });
});
