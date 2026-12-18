import { expect, test, type Page } from "@playwright/test";

/**
 * E2E da foto de perfil (spec 0034): front real → API real → banco real, com o
 * storage em modo fake do `Development` (`FakeImageStorage`, servido por
 * `GET /api/v1/dev/images/...`). Cobre adicionar, trocar e remover a foto em
 * `/perfil/foto` (atalho a partir de `/perfil`, volta com a foto no cabeçalho),
 * arquivo inválido, acesso anônimo, e a foto do confirmado na escalação do detalhe
 * (sem nome). Serial para não estourar os rate limits.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";

// PNG 1x1 válido (o back recorta/amplia para 512x512 e regrava como JPEG).
const PNG_1X1 = Buffer.from(
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==",
  "base64",
);

test.describe.configure({ mode: "serial", timeout: 120_000 });

function uniqueEmail(prefix: string) {
  return `${prefix}-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

function localDateTimeInDays(days: number, hour: number): string {
  const date = new Date();
  date.setDate(date.getDate() + days);
  date.setHours(hour, 0, 0, 0);
  const pad = (value: number) => String(value).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

async function registerAndConfirm(page: Page, email: string, fullName: string) {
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

async function createAutomaticMatch(page: Page, name: string): Promise<string> {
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

const userEmail = uniqueEmail("foto");
const organizerEmail = uniqueEmail("foto-org");
const PHOTO_URL = /\/avatars\/[0-9a-f]{32}\.jpg$/;

test.beforeAll(async ({ browser }) => {
  for (const [email, name] of [
    [userEmail, "Maria Fotografada"],
    [organizerEmail, "Organizador Foto"],
  ]) {
    const context = await browser.newContext();
    const page = await context.newPage();
    await registerAndConfirm(page, email, name);
    await context.close();
  }
});

test("adiciona, troca e remove a foto de perfil; arquivo inválido mostra o erro", async ({
  page,
}) => {
  await login(page, userEmail);
  await page.getByTestId("perfil-foto-link").click();
  await expect(page).toHaveURL("/perfil/foto");

  const avatar = page.getByTestId("perfil-foto-avatar");
  await expect(page.getByTestId("perfil-foto-aviso")).toContainText(
    "Sua foto aparece para quem vê a escalação",
  );
  await expect(avatar).toHaveText("MF");
  await expect(page.getByTestId("perfil-foto-trocar")).toHaveText(
    "Adicionar foto",
  );
  await expect(page.getByTestId("perfil-foto-remover")).toHaveCount(0);

  // Arquivo inválido (conteúdo não é imagem): erro do back, sem mudar a foto.
  await page.getByTestId("perfil-foto-input").setInputFiles({
    name: "falso.jpg",
    mimeType: "image/jpeg",
    buffer: Buffer.from("isto não é uma imagem de verdade"),
  });
  await expect(page.getByTestId("perfil-foto-error")).toContainText(
    "Use uma foto JPEG, PNG ou WebP, até 5 MB.",
    { timeout: 15_000 },
  );
  await expect(avatar).toHaveText("MF");

  // Tipo não suportado é barrado antes de chamar a API.
  const uploads: string[] = [];
  page.on("request", (request) => {
    if (
      request.method() === "PUT" &&
      request.url().includes("/profile/photo")
    ) {
      uploads.push(request.url());
    }
  });
  await page.getByTestId("perfil-foto-input").setInputFiles({
    name: "animado.gif",
    mimeType: "image/gif",
    buffer: Buffer.from("GIF89a"),
  });
  await expect(page.getByTestId("perfil-foto-error")).toContainText(
    "JPEG, PNG ou WebP",
  );
  expect(uploads).toHaveLength(0);

  // Adicionar.
  await page.getByTestId("perfil-foto-input").setInputFiles({
    name: "foto.png",
    mimeType: "image/png",
    buffer: PNG_1X1,
  });
  await expect(page.getByTestId("perfil-foto-status")).toHaveText(
    "Foto atualizada.",
    { timeout: 15_000 },
  );
  await expect(page.getByTestId("perfil-foto-error")).toHaveCount(0);
  await expect(avatar).toHaveAttribute("src", PHOTO_URL);
  await expect(page.getByTestId("perfil-foto-trocar")).toHaveText(
    "Trocar foto",
  );
  const firstUrl = (await avatar.getAttribute("src"))!;
  const served = await page.request.get(firstUrl);
  expect(served.ok()).toBeTruthy();
  expect(served.headers()["content-type"]).toContain("image/jpeg");

  // A foto persiste ao recarregar.
  await page.reload();
  await expect(page.getByTestId("perfil-foto-avatar")).toHaveAttribute(
    "src",
    firstUrl,
  );

  // Trocar.
  await page.getByTestId("perfil-foto-input").setInputFiles({
    name: "outra.png",
    mimeType: "image/png",
    buffer: PNG_1X1,
  });
  await expect(page.getByTestId("perfil-foto-status")).toHaveText(
    "Foto atualizada.",
    { timeout: 15_000 },
  );
  await expect(page.getByTestId("perfil-foto-avatar")).not.toHaveAttribute(
    "src",
    firstUrl,
  );

  // Remover e voltar às iniciais.
  await page.getByTestId("perfil-foto-remover").click();
  await expect(page.getByTestId("perfil-foto-status")).toHaveText(
    "Foto removida.",
    { timeout: 15_000 },
  );
  await expect(page.getByTestId("perfil-foto-avatar")).toHaveText("MF");
  await expect(page.getByTestId("perfil-foto-trocar")).toHaveText(
    "Adicionar foto",
  );
  await expect(page.getByTestId("perfil-foto-remover")).toHaveCount(0);
});

test("de /perfil, o atalho abre /perfil/foto; Voltar mostra a foto no cabeçalho", async ({
  page,
}) => {
  await login(page, userEmail);
  await page.getByTestId("perfil-foto-link").click();
  await expect(page).toHaveURL("/perfil/foto");

  await page.getByTestId("perfil-foto-input").setInputFiles({
    name: "foto.png",
    mimeType: "image/png",
    buffer: PNG_1X1,
  });
  await expect(page.getByTestId("perfil-foto-status")).toHaveText(
    "Foto atualizada.",
    { timeout: 15_000 },
  );
  const photo = (await page
    .getByTestId("perfil-foto-avatar")
    .getAttribute("src"))!;
  expect(photo).toMatch(PHOTO_URL);

  await page.getByTestId("perfil-voltar-link").click();
  await expect(page).toHaveURL("/perfil");
  // Imagem (não iniciais): o cabeçalho relê photoUrl ao montar (spec 0037, R9).
  await expect(page.getByTestId("perfil-header-avatar")).toHaveAttribute(
    "src",
    photo,
  );
});

test("anônimo em /perfil/foto cai em /login com redirect para a subtela", async ({
  page,
}) => {
  await page.goto("/perfil/foto");
  await expect(page).toHaveURL("/login?redirect=%2Fperfil%2Ffoto", {
    timeout: 15_000,
  });
});

test("a escalação do detalhe mostra a foto do confirmado, sem nenhum nome", async ({
  browser,
}) => {
  // Organizador cria a partida (reserva automática).
  const orgContext = await browser.newContext();
  const orgPage = await orgContext.newPage();
  await login(orgPage, organizerEmail);
  const matchId = await createAutomaticMatch(orgPage, `Foto ${Date.now()}`);

  // Outro usuário, com foto, confirma a reserva.
  const userContext = await browser.newContext();
  const userPage = await userContext.newPage();
  await login(userPage, userEmail);
  await userPage.goto("/perfil/foto");
  await userPage.getByTestId("perfil-foto-input").setInputFiles({
    name: "foto.png",
    mimeType: "image/png",
    buffer: PNG_1X1,
  });
  await expect(userPage.getByTestId("perfil-foto-status")).toHaveText(
    "Foto atualizada.",
    { timeout: 15_000 },
  );
  await userPage.goto(`/matches/${matchId}`);
  await userPage.getByTestId("match-details-reserve").click();
  await expect(userPage.getByTestId("match-details-reserve")).toHaveText(
    "Vaga confirmada",
    { timeout: 15_000 },
  );

  // O próprio confirmado vê a sua foto (isMe) na escalação.
  await userPage.reload();
  const ownSlots = userPage.getByTestId("match-details-slot-photo");
  await expect(ownSlots).toHaveCount(1, { timeout: 15_000 });
  await expect(ownSlots.first()).toHaveAttribute("src", PHOTO_URL);

  // O organizador (outro usuário logado) vê o rosto do confirmado, sem nome.
  await orgPage.goto(`/matches/${matchId}`);
  const photos = orgPage.getByTestId("match-details-slot-photo");
  await expect(photos).toHaveCount(1, { timeout: 15_000 });
  await expect(photos.first()).toHaveAttribute("src", PHOTO_URL);
  await expect(photos.first()).toHaveAttribute("alt", "");
  const lineup = orgPage
    .getByTestId("match-details-filled-slot")
    .first()
    .locator("xpath=ancestor::div[1]");
  await expect(lineup.locator("img")).toHaveCount(1);
  await expect(lineup).not.toContainText("Maria");
  await expect(lineup).not.toContainText("Fotografada");

  await orgContext.close();
  await userContext.close();
});
