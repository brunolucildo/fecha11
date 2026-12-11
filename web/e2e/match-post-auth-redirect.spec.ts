import { expect, test, type BrowserContext, type Page } from "@playwright/test";

/**
 * E2E do retorno pós-autenticação (Tester, Fatia 2b de
 * `.plans/0009-match-details-plan.md`, decisão D3 e Abordagem 10; spec 0009
 * R4): front real -> back real -> banco real, igual a
 * `e2e/match-details.spec.ts` — nada mockado.
 *
 * Cobre:
 * (A) visitante NOVO, sem sessão, abre `/matches/{id}` -> login com retorno ->
 *     "Criar conta" -> cadastro -> verifique-seu-email -> link do e-mail numa
 *     NOVA aba do mesmo contexto -> "Entrar" -> login -> de volta à partida;
 * (B) visitante com conta já verificada: `/matches/{id}` -> login -> partida;
 * (C) `?redirect=` malicioso com login válido cai em `/perfil` no mesmo host.
 *
 * Serial (`mode: "serial"`) para não estourar os rate limits por IP. O banco
 * de desenvolvimento é persistente, então todos os e-mails e nomes são únicos.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const FRONT_ORIGIN = `http://localhost:${process.env.E2E_WEB_PORT ?? "3000"}`;
const PASSWORD = "Senha@123";
const STORAGE_KEY = "fecha11_post_auth_redirect";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";

test.describe.configure({ mode: "serial", timeout: 90_000 });

function uniqueEmail(prefix: string) {
  return `${prefix}-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

function isoInDays(days: number, hour: number): string {
  const date = new Date();
  date.setDate(date.getDate() + days);
  date.setHours(hour, 0, 0, 0);
  return date.toISOString();
}

function isoPlusHours(iso: string, hours: number): string {
  return new Date(
    new Date(iso).getTime() + hours * 60 * 60 * 1000,
  ).toISOString();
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

async function fetchConfirmationLink(page: Page, email: string) {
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
  return confirmationLink;
}

async function confirmViaLastEmail(page: Page, email: string) {
  const confirmationLink = await fetchConfirmationLink(page, email);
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

/** Cria uma partida via API e devolve o `id` (Guid) da resposta 201. */
async function seedMatchViaApi(
  context: BrowserContext,
  accessToken: string,
  name: string,
  startsAt: string,
): Promise<string> {
  const response = await context.request.post(`${API_URL}/api/v1/matches`, {
    headers: { Authorization: `Bearer ${accessToken}` },
    data: {
      name,
      description: `Descrição do E2E de retorno ${name}`,
      sportCategoryId: "Futsal",
      competitionLevelId: "Recreativo",
      minAge: 18,
      maxAge: 45,
      isFree: false,
      pricePerParticipant: 20,
      approvalMode: "Automatic",
      additionalInstructions: "Chegar 10 minutos antes.",
      startsAt,
      endsAt: isoPlusHours(startsAt, 2),
      totalCapacity: 10,
      minimumPlayers: 5,
      addressStreet: STREET,
      addressNeighborhood: "Centro",
      addressCity: "São Paulo",
      addressState: "SP",
      addressZipCode: ZIP_DIGITS,
    },
  });
  expect(response.status(), `criação de "${name}" deveria devolver 201`).toBe(
    201,
  );
  const body = (await response.json()) as { id: string };
  expect(body.id).toBeTruthy();
  return body.id;
}

let matchId = "";
let matchName = "";
let verifiedVisitorEmail = "";

test.beforeAll(async ({ browser }) => {
  // Organizador A: cria a partida via API.
  const organizerEmail = uniqueEmail("redir-org");
  const organizerContext = await browser.newContext();
  const organizerPage = await organizerContext.newPage();
  await registerViaUi(organizerPage, organizerEmail, "Organizador Redirect");
  await confirmViaLastEmail(organizerPage, organizerEmail);

  const loginResponse = await organizerContext.request.post(
    `${API_URL}/api/v1/auth/login`,
    { data: { email: organizerEmail, password: PASSWORD } },
  );
  expect(loginResponse.ok()).toBeTruthy();
  const organizerToken = (
    (await loginResponse.json()) as { accessToken: string }
  ).accessToken;

  matchName = `Partida Retorno E2E ${Date.now()}`;
  matchId = await seedMatchViaApi(
    organizerContext,
    organizerToken,
    matchName,
    isoInDays(3, 19),
  );
  await organizerContext.close();

  // Visitante (cenário B e C): conta já criada e verificada.
  verifiedVisitorEmail = uniqueEmail("redir-visitante");
  const visitorContext = await browser.newContext();
  const visitorPage = await visitorContext.newPage();
  await registerViaUi(
    visitorPage,
    verifiedVisitorEmail,
    "Visitante Verificado",
  );
  await confirmViaLastEmail(visitorPage, verifiedVisitorEmail);
  await visitorContext.close();
});

test.describe("retorno pós-autenticação — visitante novo que cria conta", () => {
  test("login com retorno -> criar conta -> verificar em outra aba -> entrar volta para a partida", async ({
    browser,
  }) => {
    const newVisitorEmail = uniqueEmail("redir-novo");
    const context = await browser.newContext();
    const page = await context.newPage();

    // 1. Visitante sem sessão abre a partida: cai no login com retorno.
    await page.goto(`/matches/${matchId}`);
    await expect(page).toHaveURL(
      `${FRONT_ORIGIN}/login?redirect=${encodeURIComponent(`/matches/${matchId}`)}`,
      { timeout: 15_000 },
    );

    // 2. "Criar conta" leva o ?redirect= para o cadastro.
    await page.getByTestId("login-signup-link").click();
    await expect(page).toHaveURL(
      `/cadastro?redirect=${encodeURIComponent(`/matches/${matchId}`)}`,
      { timeout: 15_000 },
    );

    // 3. Cadastro: o destino fica guardado na chave (24 h).
    await page.getByLabel("Nome completo").fill("Novo Visitante Redirect");
    await page.getByLabel("E-mail").fill(newVisitorEmail);
    await page.getByLabel("Senha", { exact: true }).fill(PASSWORD);
    await page.getByLabel("Confirmar senha").fill(PASSWORD);
    await page.getByRole("button", { name: "Criar conta" }).click();
    await expect(page).toHaveURL(
      `/verifique-seu-email?email=${encodeURIComponent(newVisitorEmail)}`,
      { timeout: 15_000 },
    );

    const storedAfterSignup = await page.evaluate(
      (key) => window.localStorage.getItem(key),
      STORAGE_KEY,
    );
    expect(storedAfterSignup).not.toBeNull();
    expect(JSON.parse(storedAfterSignup!).path).toBe(`/matches/${matchId}`);

    // 4. Link do e-mail numa NOVA aba do mesmo contexto (mesmo localStorage).
    const confirmationLink = await fetchConfirmationLink(page, newVisitorEmail);
    const emailTab = await context.newPage();
    await emailTab.goto(confirmationLink);
    await expect(emailTab.getByTestId("confirmar-email-status")).toContainText(
      "conta verificada",
      { timeout: 15_000, ignoreCase: true },
    );

    // 5. "Entrar" na confirmação leva o destino guardado ao login.
    await emailTab.getByTestId("confirmar-email-login-link").click();
    await expect(emailTab).toHaveURL(
      `/login?redirect=${encodeURIComponent(`/matches/${matchId}`)}`,
      { timeout: 15_000 },
    );

    // 6. Login: termina na partida, mostrando o nome dela.
    await fillLoginAndSubmit(emailTab, newVisitorEmail);
    await expect(emailTab).toHaveURL(`/matches/${matchId}`, {
      timeout: 15_000,
    });
    await expect(emailTab.getByTestId("match-details-name")).toContainText(
      matchName,
      { timeout: 15_000 },
    );

    // O login bem-sucedido apaga a chave guardada.
    const storedAfterLogin = await emailTab.evaluate(
      (key) => window.localStorage.getItem(key),
      STORAGE_KEY,
    );
    expect(storedAfterLogin).toBeNull();

    await context.close();
  });
});

test.describe("retorno pós-autenticação — visitante com conta existente", () => {
  test("abre a partida, faz login e volta para ela", async ({ browser }) => {
    const context = await browser.newContext();
    const page = await context.newPage();

    await page.goto(`/matches/${matchId}`);
    await expect(page).toHaveURL(
      `${FRONT_ORIGIN}/login?redirect=${encodeURIComponent(`/matches/${matchId}`)}`,
      { timeout: 15_000 },
    );

    await fillLoginAndSubmit(page, verifiedVisitorEmail);

    await expect(page).toHaveURL(`/matches/${matchId}`, { timeout: 15_000 });
    await expect(page.getByTestId("match-details-name")).toContainText(
      matchName,
      { timeout: 15_000 },
    );

    await context.close();
  });
});

test.describe("retorno pós-autenticação — destino malicioso", () => {
  test("?redirect=//evil.example.com com login válido termina em /perfil no mesmo host", async ({
    browser,
  }) => {
    const context = await browser.newContext();
    const page = await context.newPage();

    await page.goto("/login?redirect=//evil.example.com");
    await fillLoginAndSubmit(page, verifiedVisitorEmail);

    await expect(page).toHaveURL(`${FRONT_ORIGIN}/perfil`, {
      timeout: 15_000,
    });
    expect(new URL(page.url()).host).toBe(new URL(FRONT_ORIGIN).host);

    await context.close();
  });

  test("?redirect=/%09/evil.example.com com login válido termina em /perfil no mesmo host", async ({
    browser,
  }) => {
    const context = await browser.newContext();
    const page = await context.newPage();

    await page.goto("/login?redirect=/%09/evil.example.com");
    await fillLoginAndSubmit(page, verifiedVisitorEmail);

    await expect(page).toHaveURL(`${FRONT_ORIGIN}/perfil`, {
      timeout: 15_000,
    });
    expect(new URL(page.url()).host).toBe(new URL(FRONT_ORIGIN).host);

    await context.close();
  });
});
