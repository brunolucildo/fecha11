import { expect, test, type BrowserContext, type Page } from "@playwright/test";
import { closeFilters, openFilters } from "./explorar-filters";

/**
 * E2E do mapa interativo (spec 0016, Fatia 3): front real → back real → banco
 * real, com o mapa FALSO (`NEXT_PUBLIC_MAPS_FAKE=1`, definido no
 * `playwright.config.ts`): o headless não tem rede de tiles nem WebGL
 * garantidos. A integração real com o MapLibre é verificada manualmente
 * (`.docs/QA.md`).
 *
 * Premissas (as mesmas de `match-discovery-filters.spec.ts`): em Development
 * o geocodificador é `FakeAddressGeocoder` — todo endereço cai em
 * (-23.5505, -46.6333) —, então todas as partidas semeadas compartilham UM
 * pin agrupado (coordenada aproximada -23.55, -46.63). O banco acumula
 * partidas entre execuções: a contagem do pin nunca é igual a um número
 * fixo; confere-se "contém as semeadas".
 *
 * Serial para não estourar o rate limit de login por IP/usuário.
 */

test.describe.configure({ mode: "serial", timeout: 120_000 });

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";

function uniqueEmail() {
  return `mapa-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

/** Data/hora ISO 8601 completa, N dias no futuro, às `hour` horas (fuso local). */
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

async function registerViaUi(page: Page, email: string) {
  await page.goto("/cadastro");
  await page.getByLabel("Nome completo").fill("Jogador Mapa");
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

async function loginViaUi(page: Page, email: string) {
  await page.goto("/login");
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(PASSWORD);
  await page.getByTestId("login-submit").click();
  await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
}

/** Cria uma partida direto na API (sem UI). Falha se não for 201. */
async function seedMatchViaApi(
  context: BrowserContext,
  accessToken: string,
  opts: {
    name: string;
    sportCategoryId: "Futsal" | "Society" | "Campo";
    startsAt: string;
  },
) {
  const response = await context.request.post(`${API_URL}/api/v1/matches`, {
    headers: { Authorization: `Bearer ${accessToken}` },
    data: {
      name: opts.name,
      description: "Partida semeada pelo E2E do mapa.",
      sportCategoryId: opts.sportCategoryId,
      competitionLevelId: "Recreativo",
      minAge: 18,
      maxAge: 45,
      isFree: false,
      pricePerParticipant: 20,
      approvalMode: "Automatic",
      additionalInstructions: "Chegar 10 minutos antes.",
      startsAt: opts.startsAt,
      endsAt: isoPlusHours(opts.startsAt, 2),
      totalCapacity: 10,
      minimumPlayers: 5,
      addressStreet: "Rua das Flores, 100",
      addressNeighborhood: "Centro",
      addressCity: "São Paulo",
      addressState: "SP",
      addressZipCode: "01310100",
    },
  });
  expect(
    response.ok(),
    `criação de "${opts.name}" deveria devolver 201`,
  ).toBeTruthy();
  expect(response.status()).toBe(201);
}

const PIN_TESTID = "map-pin--23.55,-46.63";

let organizerEmail = "";
const names = { futsal: "", society: "" };

test.beforeAll(async ({ browser }) => {
  organizerEmail = uniqueEmail();
  const context = await browser.newContext();
  const page = await context.newPage();
  await registerViaUi(page, organizerEmail);
  await confirmViaLastEmail(page, organizerEmail);

  const loginResponse = await context.request.post(
    `${API_URL}/api/v1/auth/login`,
    { data: { email: organizerEmail, password: PASSWORD } },
  );
  expect(loginResponse.ok()).toBeTruthy();
  const { accessToken } = (await loginResponse.json()) as {
    accessToken: string;
  };

  const stamp = Date.now();
  names.futsal = `Mapa Futsal ${stamp}`;
  names.society = `Mapa Society ${stamp}`;
  await seedMatchViaApi(context, accessToken, {
    name: names.futsal,
    sportCategoryId: "Futsal",
    startsAt: isoInDays(7, 19),
  });
  await seedMatchViaApi(context, accessToken, {
    name: names.society,
    sportCategoryId: "Society",
    startsAt: isoInDays(8, 19),
  });
  await context.close();
});

test.describe("mapa interativo", () => {
  test("abre o Mapa, mostra o pin agrupado, abre o mini-card e vai aos detalhes", async ({
    page,
  }) => {
    await loginViaUi(page, organizerEmail);
    await page.goto("/explorar");
    await expect(page.getByTestId("explorar-list")).toBeVisible({
      timeout: 15_000,
    });

    await page.getByTestId("explorar-view-mapa").click();
    await expect(page).toHaveURL(/\/explorar\?view=mapa$/);

    const pin = page.getByTestId(PIN_TESTID);
    await expect(pin).toBeVisible({ timeout: 15_000 });
    await expect(page.getByTestId("explorar-list")).toHaveCount(0);

    await pin.click();
    const card = page.getByTestId("map-mini-card");
    await expect(card).toBeVisible();
    await expect(
      card.locator('[data-testid="map-mini-card-name"]', {
        hasText: names.futsal,
      }),
    ).toBeVisible();

    await card
      .locator('[data-testid^="map-mini-card-item-"]', {
        hasText: names.futsal,
      })
      .getByTestId("map-mini-card-link")
      .click();
    await expect(page).toHaveURL(/\/matches\/[0-9a-f-]+/, { timeout: 15_000 });
  });

  test("filtro aplicado no Mapa persiste ao voltar para a Lista", async ({
    page,
  }) => {
    await loginViaUi(page, organizerEmail);
    await page.goto("/explorar?view=mapa");
    await expect(page.getByTestId(PIN_TESTID)).toBeVisible({ timeout: 15_000 });

    const filtered = page.waitForResponse(
      (response) =>
        response.url().includes("/api/v1/matches?") &&
        response.url().includes("sportCategoryId=Society"),
    );
    await openFilters(page);
    await page.getByTestId("match-filters-category-Society").click();
    await filtered;
    await closeFilters(page);

    await page.getByTestId("explorar-view-lista").click();
    await expect(page).toHaveURL(/\/explorar$/);
    await expect(
      page.getByTestId("match-filters-category-Society"),
    ).toHaveAttribute("aria-pressed", "true");
    await expect(page.getByTestId("explorar-list")).toBeVisible({
      timeout: 15_000,
    });
    await expect(
      page.locator('[data-testid="explorar-list"] article', {
        hasText: names.futsal,
      }),
    ).toHaveCount(0);
  });

  test("combinação sem resultados mostra o estado vazio no Mapa", async ({
    page,
  }) => {
    await loginViaUi(page, organizerEmail);
    await page.goto("/explorar?view=mapa");
    await expect(page.getByTestId(PIN_TESTID)).toBeVisible({ timeout: 15_000 });

    await openFilters(page);
    await page.getByTestId("match-filters-starts-on-date").fill("2099-01-01");
    await closeFilters(page);
    await expect(page.getByTestId("map-empty")).toBeVisible({
      timeout: 15_000,
    });
    await expect(page.getByTestId(PIN_TESTID)).toHaveCount(0);
  });

  test("visitante anônimo em ?view=mapa vê o convite (sem mapa), entra e volta ao Mapa (spec 0031)", async ({
    page,
  }) => {
    await page.goto("/explorar?view=mapa");
    await expect(page.getByTestId("explorar-mapa-convite")).toBeVisible({
      timeout: 15_000,
    });
    await expect(page.getByTestId("match-map")).toHaveCount(0);
    await expect(page).toHaveURL(/\/explorar\?view=mapa$/);

    await page.getByTestId("explorar-mapa-convite-link").click();
    await expect(page).toHaveURL(/\/login\?redirect=/, { timeout: 15_000 });

    await page.getByTestId("login-email-input").fill(organizerEmail);
    await page.getByTestId("login-password-input").fill(PASSWORD);
    await page.getByTestId("login-submit").click();

    await expect(page).toHaveURL(/\/explorar\?view=mapa$/, {
      timeout: 15_000,
    });
    await expect(page.getByTestId(PIN_TESTID)).toBeVisible({ timeout: 15_000 });
  });
});
