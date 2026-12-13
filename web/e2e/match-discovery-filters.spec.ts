import { expect, test, type BrowserContext, type Page } from "@playwright/test";
import { closeFilters, openFilters } from "./explorar-filters";

/**
 * E2E dos filtros de descoberta (Tester, Fatia 2b de
 * `.plans/0008-location-discovery-filters-plan.md`): front real → back real →
 * banco real, igual a `e2e/match-listing.spec.ts` — nada mockado.
 *
 * Cenários (plano, Fatia 2b):
 *  1. Caminho feliz: busca manual por endereço → lista com `distanceKm` nos
 *     cards → aplica dois filtros não geográficos (categoria + vaga) e a
 *     ordenação "Mais recentes" → a lista reflete os filtros e a ordem.
 *  2. Estado vazio com combinação garantidamente vazia (data muito no futuro),
 *     mensagem sugerindo "ampliar o raio" (localização conhecida) e o botão
 *     "Limpar filtros", que devolve a lista.
 *
 * Premissas de ambiente (verificadas, não assumidas):
 *  - Em Development o geocodificador é `FakeAddressGeocoder`: TODO endereço
 *    (criação de partida e busca manual) cai no mesmo ponto fixo
 *    (-23.5505, -46.6333). Portanto toda partida semeada tem `distanceKm = 0`
 *    em relação à busca, e fica dentro do raio default de 10 km. Este E2E
 *    não prova exclusão por raio nem ordenação por distância real — isso é
 *    coberto pelos testes de integração (fatia 1b).
 *  - O banco de desenvolvimento acumula partidas entre execuções: nada aqui
 *    assume banco limpo. A lista é lida por nomes com um stamp único, e a
 *    ordem só é conferida entre partidas deste teste.
 *  - O painel de filtros NÃO tem filtro por nome. Por isso o "stamp" de nome
 *    não torna o vazio garantido: quem garante o vazio é a data (2099), que
 *    nenhuma outra execução semeia.
 *
 * Serial (`mode: "serial"`) para não estourar o rate limit de login/busca
 * manual por IP/usuário.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const ADDRESS = "Av. Paulista, 1000";

test.describe.configure({ mode: "serial", timeout: 120_000 });

function uniqueEmail() {
  return `filtros-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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
  await page.getByLabel("Nome completo").fill("Jogador Filtros");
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
      description: "Partida semeada pelo E2E de filtros.",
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

/** Nomes das partidas renderizadas em `explorar-list`, na ordem da tela. */
async function renderedNames(page: Page): Promise<string[]> {
  return page
    .locator(
      '[data-testid="explorar-list"] article [data-testid="match-card-name"]',
    )
    .allTextContents();
}

/**
 * Limite de cliques em "Carregar mais" ao procurar um card específico. Com
 * `pageSize` 20 isso cobre 400 partidas no banco de desenvolvimento, que
 * acumula entre execuções — suficiente sem deixar o teste rodando para sempre.
 */
const MAX_LOAD_MORE_ITERATIONS = 20;

/**
 * Garante que o card com `name` esteja renderizado, clicando em "Carregar
 * mais" até encontrá-lo (ou até não haver mais páginas). Não assume que a
 * partida semeada está na 1ª página: o banco acumula partidas entre execuções
 * e a ordenação default ("Em breve") pode empurrá-la para as páginas seguintes.
 */
async function loadUntilRendered(page: Page, name: string) {
  // Espera a lista estabilizar (sem "Carregando…") antes de decidir se clica.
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

  await expect(
    card,
    `"${name}" não apareceu após carregar mais páginas`,
  ).toBeVisible({
    timeout: 15_000,
  });
}

// Conta organizadora compartilhada pelos testes em série (criada uma vez).
let organizerEmail = "";
// Nomes únicos (com stamp) das partidas semeadas neste arquivo.
const names = {
  futsalFirst: "",
  futsalSecond: "",
  society: "",
};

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
  names.futsalFirst = `Filtro Futsal A ${stamp}`;
  names.futsalSecond = `Filtro Futsal B ${stamp}`;
  names.society = `Filtro Society ${stamp}`;

  // Ordem de criação: futsalFirst, futsalSecond (mais recente entre os Futsal),
  // society. "Mais recentes" (`Match.CreatedAt` desc) deve pôr futsalSecond
  // antes de futsalFirst.
  await seedMatchViaApi(context, accessToken, {
    name: names.futsalFirst,
    sportCategoryId: "Futsal",
    startsAt: isoInDays(7, 19),
  });
  await seedMatchViaApi(context, accessToken, {
    name: names.futsalSecond,
    sportCategoryId: "Futsal",
    startsAt: isoInDays(8, 19),
  });
  await seedMatchViaApi(context, accessToken, {
    name: names.society,
    sportCategoryId: "Society",
    startsAt: isoInDays(9, 19),
  });

  await context.close();
});

test.describe("filtros de descoberta — caminho feliz (busca manual por endereço)", () => {
  test("busca por endereço aplica localização, mostra distanceKm, e filtros + 'Mais recentes' refletem na lista", async ({
    page,
  }) => {
    await loginViaUi(page, organizerEmail);

    await page.getByTestId("explorar-link").click();
    await expect(page).toHaveURL("/explorar", { timeout: 15_000 });
    await expect(page.getByTestId("explorar-list")).toBeVisible({
      timeout: 15_000,
    });

    // 1) Busca manual por endereço → localização conhecida (seletor de raio aparece).
    const searchResponse = page.waitForResponse(
      (response) =>
        response.url().includes("/api/v1/matches?") &&
        response.url().includes("lat=") &&
        response.url().includes("radiusKm=10"),
    );
    await page.getByTestId("explorar-address-input").fill(ADDRESS);
    await page.getByTestId("explorar-address-submit").click();
    await searchResponse;

    await expect(page.getByTestId("explorar-radius-select")).toHaveValue("10", {
      timeout: 15_000,
    });

    // 2) Distância aparece no card da partida semeada (localização conhecida → distanceKm != null).
    // Procura o card em todas as páginas (não só na 1ª) — ver loadUntilRendered.
    await loadUntilRendered(page, names.futsalFirst);
    const futsalFirstCard = page.locator(
      '[data-testid="explorar-list"] article',
      {
        hasText: names.futsalFirst,
      },
    );
    await expect(
      futsalFirstCard.getByTestId("match-card-distance"),
    ).toBeVisible({
      timeout: 15_000,
    });
    await expect(futsalFirstCard.getByTestId("match-card-distance")).toHaveText(
      /km$/,
    );

    // 3) Filtro de categoria "Futsal" → Society some da lista; Futsal permanece.
    const categoryResponse = page.waitForResponse(
      (response) =>
        response.url().includes("sportCategoryId=Futsal") &&
        !response.url().includes("sportCategoryId=Futsal,"),
    );
    await openFilters(page);
    await page.getByTestId("match-filters-category-Futsal").click();
    await closeFilters(page);
    await categoryResponse;

    await loadUntilRendered(page, names.futsalFirst);
    await expect(
      page.locator('[data-testid="explorar-list"] article', {
        hasText: names.society,
      }),
    ).toHaveCount(0);
    await expect(
      page.getByTestId("match-filters-category-Futsal"),
    ).toHaveAttribute("aria-pressed", "true");

    // 4) Segundo filtro não geográfico: "Com vaga disponível" (combinado com categoria).
    const slotsResponse = page.waitForResponse(
      (response) =>
        response.url().includes("sportCategoryId=Futsal") &&
        response.url().includes("hasAvailableSlots=true"),
    );
    await openFilters(page);
    await page.getByTestId("match-filters-has-available-slots").click();
    await closeFilters(page);
    await slotsResponse;
    await expect(
      page.getByTestId("match-filters-has-available-slots"),
    ).toHaveAttribute("aria-pressed", "true");

    // 5) Ordenação "Mais recentes": a partida criada por último (futsalSecond) vem antes da primeira.
    const recentResponse = page.waitForResponse((response) =>
      response.url().includes("sortBy=Recent"),
    );
    await openFilters(page);
    await page.getByTestId("explorar-sort-select").selectOption("Recent");
    await closeFilters(page);
    await recentResponse;

    await loadUntilRendered(page, names.futsalSecond);
    await loadUntilRendered(page, names.futsalFirst);
    const ordered = (await renderedNames(page)).filter((name) =>
      [names.futsalFirst, names.futsalSecond].includes(name),
    );
    expect(ordered).toEqual([names.futsalSecond, names.futsalFirst]);

    // Nenhuma partida de Society aparece com o filtro de Futsal ativo.
    expect(await renderedNames(page)).not.toContain(names.society);
  });
});

test.describe("filtros de descoberta — estado vazio", () => {
  test("combinação garantidamente vazia (data muito no futuro) mostra o vazio com localização e 'Limpar filtros' devolve a lista", async ({
    page,
  }) => {
    await loginViaUi(page, organizerEmail);

    await page.getByTestId("explorar-link").click();
    await expect(page).toHaveURL("/explorar", { timeout: 15_000 });
    await expect(page.getByTestId("explorar-list")).toBeVisible({
      timeout: 15_000,
    });

    // Localização conhecida via busca manual (o vazio deve sugerir ampliar o raio).
    const searchResponse = page.waitForResponse(
      (response) =>
        response.url().includes("/api/v1/matches?") &&
        response.url().includes("lat="),
    );
    await page.getByTestId("explorar-address-input").fill(ADDRESS);
    await page.getByTestId("explorar-address-submit").click();
    await searchResponse;
    await expect(page.getByTestId("explorar-radius-select")).toBeAttached({
      timeout: 15_000,
    });

    // Data muito no futuro: nenhuma partida semeada cai nela.
    const emptyResponse = page.waitForResponse(
      (response) =>
        response.url().includes("startsOnDate=2099-12-31") &&
        response.url().includes("sportCategoryId=Campo"),
    );
    await openFilters(page);
    await page.getByTestId("match-filters-starts-on-date").fill("2099-12-31");
    await page.getByTestId("match-filters-category-Campo").click();
    await closeFilters(page);
    await emptyResponse;

    const empty = page.getByTestId("explorar-empty");
    await expect(empty).toBeVisible({ timeout: 15_000 });
    await expect(empty).toContainText(
      "Nenhuma partida encontrada. Tente ampliar o raio ou remover alguns filtros.",
    );
    await expect(page.getByTestId("explorar-list")).toHaveCount(0);

    // "Limpar filtros" (botão do estado vazio) devolve a lista e reseta os filtros.
    const clearResponse = page.waitForResponse(
      (response) =>
        response.url().includes("/api/v1/matches?") &&
        !response.url().includes("startsOnDate") &&
        !response.url().includes("sportCategoryId"),
    );
    await page.getByTestId("explorar-empty-clear").click();
    await clearResponse;

    await expect(page.getByTestId("explorar-empty")).toHaveCount(0, {
      timeout: 15_000,
    });
    await expect(page.getByTestId("explorar-list")).toBeVisible({
      timeout: 15_000,
    });
    await expect(page.getByTestId("match-filters-starts-on-date")).toHaveValue(
      "",
    );
    await expect(
      page.getByTestId("match-filters-category-Campo"),
    ).toHaveAttribute("aria-pressed", "false");
    // Localização preservada após "Limpar filtros".
    await expect(page.getByTestId("explorar-radius-select")).toHaveValue("10");
  });
});
