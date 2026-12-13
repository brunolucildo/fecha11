import { expect, test, type BrowserContext, type Page } from "@playwright/test";
import { closeFilters, openFilters } from "./explorar-filters";

/**
 * E2E da listagem pública de `/explorar` (spec 0031, Tester da Fatia 2):
 * front real → back real → banco real. Sem mocks, exceto o `429` da UI, que
 * é um stub de `page.route` (o `429` real fica no xUnit).
 *
 * O visitante sem sessão abre `/explorar` sem ser redirecionado, vê os cartões,
 * filtra, busca por endereço (geocoder falso em Development), recebe a listagem
 * sem `latitude`/`longitude`, vê o convite no lugar do mapa, e clicar num
 * cartão leva ao login e volta ao detalhe.
 *
 * Premissas (as mesmas de `match-discovery-filters.spec.ts`): em Development o
 * geocodificador é `FakeAddressGeocoder` (todo endereço cai em
 * -23.5505,-46.6333), então as partidas semeadas compartilham o mesmo pin
 * (-23.55,-46.63). O banco acumula partidas: nada assume banco limpo; a lista é
 * lida por nomes com stamp único.
 *
 * Serial (`mode: "serial"`) para não estourar o limite de login por IP.
 * Sem `--repeat-each`.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const FRONT_ORIGIN = `http://localhost:${process.env.E2E_WEB_PORT ?? "3000"}`;
const PASSWORD = "Senha@123";
const ADDRESS = "Av. Paulista, 1000";
const PIN_TESTID = "map-pin--23.55,-46.63";
const MAX_LOAD_MORE_ITERATIONS = 10;

/** Chaves de um item da listagem pública (16: as 18 do logado menos latitude/longitude). */
const PUBLIC_ITEM_KEYS = [
  "occurrenceId",
  "matchId",
  "name",
  "sportCategoryId",
  "competitionLevelId",
  "startsAt",
  "endsAt",
  "isFree",
  "pricePerParticipant",
  "totalCapacity",
  "availableSlots",
  "coverImageUrl",
  "distanceKm",
  "organizerRating",
  "fromMyGroups",
  "isFeatured",
];

test.describe.configure({ mode: "serial", timeout: 120_000 });

function uniqueEmail() {
  return `publico-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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

async function registerViaUi(page: Page, email: string) {
  await page.goto("/cadastro");
  await page.getByLabel("Nome completo").fill("Jogador Publico");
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

/** Cria uma partida direto na API (sem UI). Falha se não for 201. */
async function seedMatchViaApi(
  context: BrowserContext,
  accessToken: string,
  opts: {
    name: string;
    sportCategoryId: "Futsal" | "Campo";
    startsAt: string;
  },
) {
  const response = await context.request.post(`${API_URL}/api/v1/matches`, {
    headers: { Authorization: `Bearer ${accessToken}` },
    data: {
      name: opts.name,
      description: "Partida semeada pelo E2E de listagem pública.",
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

async function renderedNames(page: Page): Promise<string[]> {
  return page
    .locator(
      '[data-testid="explorar-list"] article [data-testid="match-card-name"]',
    )
    .allTextContents();
}

/** Carrega "Carregar mais" até o cartão com `name` aparecer (ou esgotar as páginas). */
async function loadUntilRendered(page: Page, name: string) {
  await expect(page.getByTestId("explorar-loading")).toHaveCount(0, {
    timeout: 15_000,
  });
  await expect(page.getByTestId("explorar-list")).toBeVisible({
    timeout: 15_000,
  });

  const card = page.locator('[data-testid="explorar-list"] article', {
    hasText: name,
  });

  for (let i = 0; i < MAX_LOAD_MORE_ITERATIONS; i++) {
    if ((await card.count()) > 0) {
      break;
    }
    const loadMore = page.getByTestId("carregar-mais-button");
    if ((await loadMore.count()) === 0) {
      break;
    }
    const countBefore = (await renderedNames(page)).length;
    await loadMore.click();
    await expect
      .poll(async () => (await renderedNames(page)).length, { timeout: 15_000 })
      .toBeGreaterThan(countBefore);
  }

  await expect(card).toHaveCount(1, { timeout: 15_000 });
  return card;
}

// Conta organizadora compartilhada pelos testes em série.
let organizerEmail = "";
const names = { futsal: "", campo: "" };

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
  names.futsal = `Publica Futsal ${stamp}`;
  names.campo = `Publica Campo ${stamp}`;

  await seedMatchViaApi(context, accessToken, {
    name: names.futsal,
    sportCategoryId: "Futsal",
    startsAt: isoInDays(9, 19),
  });
  await seedMatchViaApi(context, accessToken, {
    name: names.campo,
    sportCategoryId: "Campo",
    startsAt: isoInDays(10, 19),
  });

  await context.close();
});

test.describe("listagem pública de /explorar (spec 0031)", () => {
  test.use({ storageState: { cookies: [], origins: [] } });

  test("visitante sem sessão abre /explorar sem redirect e vê os cartões semeados", async ({
    page,
  }) => {
    await page.goto("/explorar");

    await expect(page).toHaveURL(`${FRONT_ORIGIN}/explorar`);
    await loadUntilRendered(page, names.futsal);
    await loadUntilRendered(page, names.campo);
    await expect(page.getByTestId("explorar-minhas-partidas-link")).toHaveCount(
      0,
    );
    await expect(page.getByTestId("match-filters-from-my-groups")).toHaveCount(
      0,
    );
  });

  test("resposta de rede da listagem não contém latitude nem longitude, e o item tem as 16 chaves públicas", async ({
    page,
  }) => {
    const listResponse = page.waitForResponse(
      (response) =>
        new URL(response.url()).pathname === "/api/v1/matches" &&
        response.request().method() === "GET" &&
        response.status() === 200,
    );

    await page.goto("/explorar");
    const response = await listResponse;
    const raw = await response.text();

    expect(raw).not.toContain('"latitude"');
    expect(raw).not.toContain('"longitude"');

    const body = JSON.parse(raw) as { items: Record<string, unknown>[] };
    expect(body.items.length).toBeGreaterThan(0);
    for (const item of body.items) {
      expect(Object.keys(item).sort()).toEqual([...PUBLIC_ITEM_KEYS].sort());
    }
  });

  test("filtro por categoria funciona sem sessão (Campo esconde a partida de Futsal)", async ({
    page,
  }) => {
    await page.goto("/explorar");
    await loadUntilRendered(page, names.futsal);

    const filtered = page.waitForResponse(
      (response) =>
        response.url().includes("/api/v1/matches?") &&
        response.url().includes("sportCategoryId=Campo"),
    );
    await openFilters(page);
    await page.getByTestId("match-filters-category-Campo").click();
    await filtered;
    await closeFilters(page);

    await expect(
      page.getByTestId("match-filters-category-Campo"),
    ).toHaveAttribute("aria-pressed", "true");
    const card = await loadUntilRendered(page, names.campo);
    await expect(card).toHaveCount(1);
    await expect(
      page.locator('[data-testid="explorar-list"] article', {
        hasText: names.futsal,
      }),
    ).toHaveCount(0);
  });

  test("busca por endereço funciona sem sessão (search-location 200, cartões com distância)", async ({
    page,
  }) => {
    await page.goto("/explorar");
    await expect(page.getByTestId("explorar-list")).toBeVisible({
      timeout: 15_000,
    });

    const geocoded = page.waitForResponse(
      (response) =>
        response.url().includes("/api/v1/matches/search-location") &&
        response.request().method() === "POST",
    );
    await page.getByTestId("explorar-address-input").fill(ADDRESS);
    await page.getByTestId("explorar-address-submit").click();
    const geocodeResponse = await geocoded;
    expect(geocodeResponse.status()).toBe(200);

    await expect(page.getByTestId("explorar-radius-select")).toBeAttached({
      timeout: 15_000,
    });
    const card = await loadUntilRendered(page, names.futsal);
    await expect(card.getByTestId("match-card-distance")).toBeVisible();
  });

  test("?view=mapa mostra o convite sem mapa; o clique leva ao login e, após logar, volta ao mapa", async ({
    page,
  }) => {
    await page.goto("/explorar?view=mapa");

    await expect(page.getByTestId("explorar-mapa-convite")).toBeVisible({
      timeout: 15_000,
    });
    await expect(page.getByTestId("match-map")).toHaveCount(0);
    await expect(page.getByTestId(PIN_TESTID)).toHaveCount(0);

    await page.getByTestId("explorar-mapa-convite-link").click();
    await expect(page).toHaveURL(
      `${FRONT_ORIGIN}/login?redirect=%2Fexplorar%3Fview%3Dmapa`,
      { timeout: 15_000 },
    );

    await page.getByTestId("login-email-input").fill(organizerEmail);
    await page.getByTestId("login-password-input").fill(PASSWORD);
    await page.getByTestId("login-submit").click();

    await expect(page).toHaveURL(/\/explorar\?view=mapa$/, {
      timeout: 15_000,
    });
    await expect(page.getByTestId(PIN_TESTID)).toBeVisible({ timeout: 15_000 });
  });

  test("clicar num cartão leva ao login e, após logar, ao detalhe da partida", async ({
    page,
  }) => {
    await page.goto("/explorar");
    const card = await loadUntilRendered(page, names.futsal);

    // occurrenceId vem do data-testid do cartão; matchId do href do link.
    const cardTestId = await card.getAttribute("data-testid");
    const occurrenceId = cardTestId?.replace(/^match-card-/, "") ?? "";
    const cardHref = await card.getByRole("link").first().getAttribute("href");
    const matchId = cardHref?.match(/\/matches\/([0-9a-f-]+)/)?.[1] ?? "";
    expect(occurrenceId).toMatch(/^[0-9a-f-]{36}$/);
    expect(matchId).toMatch(/^[0-9a-f-]{36}$/);

    await card.getByRole("link").first().click();
    await expect(page).toHaveURL(/\/login\?redirect=/, { timeout: 15_000 });

    const redirect = new URL(page.url()).searchParams.get("redirect") ?? "";
    expect(redirect).toContain(`/matches/${matchId}`);
    expect(redirect).toContain(`occurrenceId=${occurrenceId}`);

    await page.getByTestId("login-email-input").fill(organizerEmail);
    await page.getByTestId("login-password-input").fill(PASSWORD);
    await page.getByTestId("login-submit").click();

    await expect
      .poll(() => new URL(page.url()).pathname, { timeout: 15_000 })
      .toBe(`/matches/${matchId}`);
    expect(new URL(page.url()).searchParams.get("occurrenceId")).toBe(
      occurrenceId,
    );
  });

  test("429 da listagem mostra a mensagem própria e 'Tentar de novo' refaz a busca", async ({
    page,
  }) => {
    let limited = true;
    await page.route(
      (url) => url.pathname === "/api/v1/matches",
      async (route) => {
        if (limited) {
          await route.fulfill({
            status: 429,
            contentType: "application/problem+json",
            headers: { "Access-Control-Allow-Origin": "*" },
            body: JSON.stringify({ title: "Too Many Requests", status: 429 }),
          });
          return;
        }
        await route.continue();
      },
    );

    await page.goto("/explorar");

    const alert = page.getByTestId("explorar-error");
    await expect(alert).toBeVisible({ timeout: 15_000 });
    await expect(alert).toContainText(
      "Muitas buscas em pouco tempo. Aguarde um instante e tente de novo.",
    );
    await expect(page.getByTestId("explorar-retry")).toHaveText(
      "Tentar de novo",
    );

    limited = false;
    await page.getByTestId("explorar-retry").click();
    await expect(page.getByTestId("explorar-error")).toHaveCount(0, {
      timeout: 15_000,
    });
    await expect(page.getByTestId("explorar-list")).toBeVisible({
      timeout: 15_000,
    });
  });

  test("a página pública traz meta robots noindex", async ({ page }) => {
    const response = await page.goto("/explorar");
    expect(response?.status()).toBe(200);

    const robots = page.locator('head meta[name="robots"]');
    await expect(robots).toHaveCount(1);
    await expect(robots).toHaveAttribute("content", /noindex/);
  });
});
