import { expect, test, type Page } from "@playwright/test";

/**
 * E2E da capa da partida (spec 0015): front real → back real → banco real,
 * com o storage e o Google em modo fake do `Development` (`FakeImageStorage`
 * servido por `GET /api/v1/dev/images/...` e `FakePlaceImageProvider`). Cobre
 * upload de um arquivo de verdade, arquivo inválido sem perder a partida
 * criada, foto do local com atribuição e remoção de volta ao fallback.
 *
 * A foto "do Google" do fake aponta para `lh3.googleusercontent.com`; o teste a
 * intercepta com `page.route` para não depender de rede externa.
 *
 * Serial para não estourar os rate limits por IP/usuário.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";

// PNG 1x1 válido.
const PNG_1X1 = Buffer.from(
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==",
  "base64",
);

test.describe.configure({ mode: "serial", timeout: 120_000 });

function uniqueEmail() {
  return `capa-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

function localDateTimeInDays(days: number, hour: number): string {
  const date = new Date();
  date.setDate(date.getDate() + days);
  date.setHours(hour, 0, 0, 0);
  const pad = (value: number) => String(value).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

async function registerAndConfirm(page: Page, email: string) {
  await page.goto("/cadastro");
  await page.getByLabel("Nome completo").fill("Organizador Capa");
  await page.getByLabel("E-mail").fill(email);
  await page.getByLabel("Senha", { exact: true }).fill(PASSWORD);
  await page.getByLabel("Confirmar senha").fill(PASSWORD);
  await page.getByRole("button", { name: "Criar conta" }).click();
  await expect(page).toHaveURL(
    `/verifique-seu-email?email=${encodeURIComponent(email)}`,
    { timeout: 15_000 },
  );

  let link = "";
  await expect(async () => {
    const response = await page.request.get(
      `${API_URL}/api/v1/dev/last-email?to=${encodeURIComponent(email)}`,
    );
    expect(response.ok()).toBeTruthy();
    link = ((await response.json()) as { confirmationLink: string })
      .confirmationLink;
    expect(link).toBeTruthy();
  }).toPass({ timeout: 30_000 });
  await page.goto(link);
  await expect(page.getByTestId("confirmar-email-status")).toContainText(
    "conta verificada",
    { timeout: 15_000, ignoreCase: true },
  );
}

async function login(page: Page, email: string) {
  await page.goto("/login");
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(PASSWORD);
  await page.getByTestId("login-submit").click();
  await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
}

/** Cria uma partida pelo formulário e devolve o id (lido da resposta do back). */
async function createMatch(page: Page, name: string): Promise<string> {
  await page.goto("/partidas/criar");
  await expect(page.getByTestId("criar-partida-form")).toBeVisible();
  await page.getByTestId("criar-partida-name-input").fill(name);
  await page
    .getByTestId("criar-partida-sport-category-select")
    .selectOption("Futsal");
  await page
    .getByTestId("criar-partida-competition-level-select")
    .selectOption("Recreativo");
  await page.getByTestId("criar-partida-is-free-checkbox").check();
  await page
    .getByTestId("criar-partida-approval-mode-select")
    .selectOption("Manual");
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

  const created = page.waitForResponse(
    (response) =>
      response.url().endsWith("/api/v1/matches") &&
      response.request().method() === "POST",
  );
  await page.getByTestId("criar-partida-submit").click();
  const body = (await (await created).json()) as { id: string };
  await expect(page.getByTestId("criar-partida-success")).toBeVisible({
    timeout: 15_000,
  });
  return body.id;
}

let organizerEmail = "";

test.beforeAll(async ({ browser }) => {
  organizerEmail = uniqueEmail();
  const context = await browser.newContext();
  const page = await context.newPage();
  await registerAndConfirm(page, organizerEmail);
  await context.close();
});

test.beforeEach(async ({ page }) => {
  await page.route("https://lh3.googleusercontent.com/**", (route) =>
    route.fulfill({ status: 200, contentType: "image/png", body: PNG_1X1 }),
  );
  await login(page, organizerEmail);
});

test("envia uma foto depois de criar a partida, vê na tela de detalhes e remove de volta ao fallback", async ({
  page,
}) => {
  const matchId = await createMatch(page, `Capa upload ${Date.now()}`);
  const preview = page.getByTestId("criar-partida-success-cover-image");
  await expect(preview).toHaveAttribute("src", /match-cover-fallback/);

  await page.getByTestId("criar-partida-capa-file-input").setInputFiles({
    name: "foto.png",
    mimeType: "image/png",
    buffer: PNG_1X1,
  });

  await expect(preview).toHaveAttribute(
    "src",
    /\/matches\/[0-9a-f]{32}\/[0-9a-f]{32}\.jpg$/,
    {
      timeout: 15_000,
    },
  );
  // O objeto realmente está no ar (o fake do storage serve os bytes regravados).
  const url = (await preview.getAttribute("src"))!;
  const served = await page.request.get(url);
  expect(served.ok()).toBeTruthy();
  expect(served.headers()["content-type"]).toContain("image/jpeg");

  await page.goto(`/matches/${matchId}`);
  await expect(page.getByTestId("match-details-cover")).toHaveAttribute(
    "src",
    url,
  );

  await page.goto(`/matches/${matchId}/editar`);
  await expect(page.getByTestId("editar-partida-capa-picker")).toBeVisible();
  await page.getByTestId("editar-partida-capa-remove-button").click();
  await expect(page.getByTestId("editar-partida-capa-preview")).toHaveAttribute(
    "src",
    /match-cover-fallback/,
    { timeout: 15_000 },
  );

  await page.goto(`/matches/${matchId}`);
  await expect(page.getByTestId("match-details-cover")).toHaveAttribute(
    "src",
    /match-cover-fallback/,
  );
});

test("arquivo inválido mostra erro claro e a partida criada continua na tela", async ({
  page,
}) => {
  const name = `Capa inválida ${Date.now()}`;
  await createMatch(page, name);

  await page.getByTestId("criar-partida-capa-file-input").setInputFiles({
    name: "falso.jpg",
    mimeType: "image/jpeg",
    buffer: Buffer.from("isto não é uma imagem de verdade"),
  });

  await expect(page.getByTestId("criar-partida-capa-error")).toContainText(
    /JPEG, PNG ou WebP|imagem válida/,
    { timeout: 15_000 },
  );
  await expect(page.getByTestId("criar-partida-success-name")).toHaveText(name);
  await expect(
    page.getByTestId("criar-partida-success-cover-image"),
  ).toHaveAttribute("src", /match-cover-fallback/);

  // Tipo não suportado é barrado antes de chamar a API.
  const uploads: string[] = [];
  page.on("request", (request) => {
    if (request.method() === "POST" && request.url().endsWith("/image")) {
      uploads.push(request.url());
    }
  });
  await page.getByTestId("criar-partida-capa-file-input").setInputFiles({
    name: "animado.gif",
    mimeType: "image/gif",
    buffer: Buffer.from("GIF89a"),
  });
  await expect(page.getByTestId("criar-partida-capa-error")).toContainText(
    "JPEG, PNG ou WebP",
  );
  expect(uploads).toHaveLength(0);
});

test("usa a foto do local com atribuição, só confirma depois e mostra a foto do Google nos detalhes", async ({
  page,
}) => {
  const matchId = await createMatch(page, `Capa local ${Date.now()}`);

  await page.getByTestId("criar-partida-capa-place-button").click();
  const suggestion = page.getByTestId("criar-partida-capa-suggestion");
  await expect(suggestion).toBeVisible({ timeout: 15_000 });
  await expect(
    page.getByTestId("criar-partida-capa-suggestion-attribution"),
  ).toContainText("Fulano de Tal");

  // Cancelar não grava nada: a capa segue no fallback.
  await page.getByTestId("criar-partida-capa-suggestion-cancel").click();
  await expect(suggestion).toBeHidden();
  await expect(
    page.getByTestId("criar-partida-success-cover-image"),
  ).toHaveAttribute("src", /match-cover-fallback/);

  await page.getByTestId("criar-partida-capa-place-button").click();
  await expect(suggestion).toBeVisible({ timeout: 15_000 });
  await page.getByTestId("criar-partida-capa-suggestion-confirm").click();
  await expect(page.getByTestId("criar-partida-capa-google-note")).toBeVisible({
    timeout: 15_000,
  });
  await expect(page.getByTestId("criar-partida-capa-place-button")).toHaveCount(
    0,
  );

  await page.goto(`/matches/${matchId}`);
  const cover = page.getByTestId("match-details-cover");
  await expect(cover).toHaveAttribute("src", /lh3\.googleusercontent\.com/, {
    timeout: 15_000,
  });
  await expect(
    page.getByTestId("match-details-cover-attribution"),
  ).toContainText("Fulano de Tal");

  // Uma vez por partida: o botão não volta nem na criação nem na edição.
  await page.goto(`/matches/${matchId}/editar`);
  await expect(page.getByTestId("editar-partida-capa-picker")).toBeVisible({
    timeout: 15_000,
  });
  await expect(
    page.getByTestId("editar-partida-capa-place-button"),
  ).toHaveCount(0);
  await expect(
    page.getByTestId("editar-partida-capa-place-used-note"),
  ).toBeVisible();
});
