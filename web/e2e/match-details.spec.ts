import { randomUUID } from "node:crypto";
import { expect, test, type BrowserContext, type Page } from "@playwright/test";

/**
 * E2E da tela de detalhes da partida (Tester, Fatia 2a de
 * `.plans/0009-match-details-plan.md`): front real -> back real -> banco real,
 * igual a `e2e/match-listing.spec.ts` — nada mockado.
 *
 * Cobre: card de `/explorar` -> `/matches/{id}` com dados e bairro/cidade (sem
 * rua/CEP para visitante); visitante sem sessão -> login com retorno, sem dado na tela; Open
 * Graph público lido por bot (`WhatsApp/2`, sem cookie); 404 e 410 na tela
 * autenticada; metadados genéricos para id inexistente, sem 500.
 *
 * Partidas criadas via API direta (`POST /api/v1/matches`). Serial
 * (`mode: "serial"`) para não estourar os rate limits por IP. O banco de
 * desenvolvimento é persistente entre execuções, então cada execução usa
 * nomes/descrições únicos e não depende de estado vazio.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const FRONT_ORIGIN = `http://localhost:${process.env.E2E_WEB_PORT ?? "3000"}`;
const PASSWORD = "Senha@123";
const BOT_UA = "WhatsApp/2";
const ORGANIZER_FULL_NAME = "Organizador Detalhes";
// Formato de `DisplayNameFormatter`: primeiro nome + inicial da última palavra.
const ORGANIZER_DISPLAY_NAME = "Organizador D.";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";

test.describe.configure({ mode: "serial", timeout: 90_000 });

function uniqueEmail() {
  return `detalhes-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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
  await page.getByLabel("Nome completo").fill(ORGANIZER_FULL_NAME);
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

/** Cria uma partida via API e devolve o `id` (Guid) da resposta 201. */
async function seedMatchViaApi(
  context: BrowserContext,
  accessToken: string,
  name: string,
  description: string,
  startsAt: string,
): Promise<string> {
  const response = await context.request.post(`${API_URL}/api/v1/matches`, {
    headers: { Authorization: `Bearer ${accessToken}` },
    data: {
      name,
      description,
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

/** Extrai o conteúdo de `<meta {attr}="{key}" content="...">` dentro de `head`. */
function metaContent(head: string, attr: "name" | "property", key: string) {
  const tags = head.match(/<meta[^>]*>/g) ?? [];
  const tag = tags.find((candidate) =>
    new RegExp(`\\b${attr}="${key}"`).test(candidate),
  );
  if (!tag) {
    return null;
  }
  const content = tag.match(/\bcontent="([^"]*)"/);
  return content ? content[1] : null;
}

function headOf(html: string): string {
  const match = html.match(/<head[\s\S]*?<\/head>/i);
  return match ? match[0] : "";
}

let organizerEmail = "";
let organizerToken = "";
let matchName = "";
let matchDescription = "";
let matchId = "";
let cancelledMatchId = "";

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
  organizerToken = ((await loginResponse.json()) as { accessToken: string })
    .accessToken;

  const stamp = Date.now();
  matchName = `Detalhes E2E ${stamp}`;
  matchDescription = `Descrição secreta do E2E ${stamp}`;
  matchId = await seedMatchViaApi(
    context,
    organizerToken,
    matchName,
    matchDescription,
    isoInDays(10, 19),
  );
  cancelledMatchId = await seedMatchViaApi(
    context,
    organizerToken,
    `Detalhes cancelada ${stamp}`,
    "Partida que será cancelada no E2E.",
    isoInDays(12, 19),
  );

  await context.close();
});

test.describe("tela de detalhes — caminho feliz", () => {
  test("card de /explorar leva à partida, que mostra os dados e, para o organizador, o endereço completo", async ({
    page,
  }) => {
    await loginViaUi(page, organizerEmail);
    await page.getByTestId("explorar-link").click();
    await expect(page).toHaveURL("/explorar", { timeout: 15_000 });
    await expect(page.getByTestId("explorar-list")).toBeVisible({
      timeout: 15_000,
    });

    // A partida semeada pode estar em qualquer página do banco de dev: percorre
    // "Carregar mais" até o card aparecer.
    const card = page.getByRole("link").filter({ hasText: matchName }).first();
    while ((await card.count()) === 0) {
      const loadMore = page.getByTestId("carregar-mais-button");
      await expect(loadMore).toBeVisible({ timeout: 15_000 });
      await loadMore.click();
      await page.waitForLoadState("networkidle");
    }
    // Spec 0013 (A5): o card leva à data do card (`?occurrenceId=`).
    await expect(card).toHaveAttribute(
      "href",
      new RegExp(`^/matches/${matchId}\\?occurrenceId=[0-9a-f-]{36}$`),
    );

    await card.click();
    await expect(page).toHaveURL(
      new RegExp(`^${FRONT_ORIGIN}/matches/${matchId}\\?occurrenceId=`),
      {
        timeout: 15_000,
      },
    );

    await expect(page.getByTestId("match-details-name")).toHaveText(matchName);
    await expect(page.getByTestId("match-details-category")).toHaveText(
      "Futsal",
    );
    await expect(page.getByTestId("match-details-level")).toHaveText(
      "Recreativo",
    );
    await expect(page.getByTestId("match-details-organizer")).toHaveText(
      ORGANIZER_DISPLAY_NAME,
    );
    await expect(page.getByTestId("match-details-price")).toHaveText(
      "R$ 20,00",
    );
    // Spec 0010 (R10): o organizador tem reserva confirmada na própria partida
    // (criada junto com ela), então vê o endereço completo e "Vaga confirmada".
    // Teste desatualizado pelo contrato novo (antes: "Local aproximado" e botão
    // desabilitado com "Em breve").
    await expect(page.getByTestId("match-details-location")).toContainText(
      "Endereço: Rua das Flores, 100, Centro, São Paulo/SP.",
    );
    await expect(page.getByTestId("match-details-zipcode")).toHaveText(
      "CEP 01310100",
    );
    await expect(page.getByTestId("match-details-description")).toHaveText(
      matchDescription,
    );
    await expect(
      page.getByTestId("match-details-confirmed-banner"),
    ).toBeVisible();
    await expect(page.getByTestId("match-details-reserve")).toHaveText(
      "Vaga confirmada",
    );
    await expect(page.getByTestId("match-details-reserve")).toBeDisabled();
  });
});

test.describe("tela de detalhes — visitante e bots", () => {
  test("visitante sem sessão que abre o link direto vai para o login com retorno e não vê dados da partida", async ({
    browser,
  }) => {
    const context = await browser.newContext();
    const page = await context.newPage();

    await page.goto(`/matches/${matchId}`);

    await expect(page).toHaveURL(
      `${FRONT_ORIGIN}/login?redirect=${encodeURIComponent(`/matches/${matchId}`)}`,
      { timeout: 15_000 },
    );
    await expect(page.getByTestId("match-details-name")).toHaveCount(0);
    await expect(page.getByTestId("match-details-organizer")).toHaveCount(0);

    const bodyText = await page.locator("body").innerText();
    expect(bodyText).not.toContain(matchName);
    expect(bodyText).not.toContain(matchDescription);
    expect(bodyText).not.toContain(ORGANIZER_DISPLAY_NAME);
    expect(bodyText).not.toContain("Rua das Flores");

    await context.close();
  });

  test("bot de preview (sem cookie) recebe as meta tags Open Graph no <head>, sem descrição, organizador nem rua", async ({
    request,
  }) => {
    const response = await request.get(`${FRONT_ORIGIN}/matches/${matchId}`, {
      headers: { "User-Agent": BOT_UA },
    });
    expect(response.status()).toBe(200);
    const html = await response.text();
    const head = headOf(html);
    expect(head, "o HTML deveria ter um <head>").not.toBe("");

    expect(metaContent(head, "property", "og:title")).toBe(matchName);

    const description = metaContent(head, "property", "og:description");
    expect(description).not.toBeNull();
    expect(description).toMatch(/^Futsal · /);

    const image = metaContent(head, "property", "og:image");
    expect(image).toMatch(/^https?:\/\//);
    expect(image).toContain("/brand/match-cover-fallback.svg");

    expect(metaContent(head, "property", "og:url")).toBe(
      `${FRONT_ORIGIN}/matches/${matchId}`,
    );

    expect(metaContent(head, "name", "robots")).toContain("noindex");

    // Nada além do que R7 permite: descrição, organizador e rua ficam fora do head.
    expect(head).not.toContain(matchDescription);
    expect(head).not.toContain(ORGANIZER_DISPLAY_NAME);
    expect(head).not.toContain("Rua das Flores");
    expect(head).not.toContain("01310");
  });
});

test.describe("tela de detalhes — estados", () => {
  test('id inexistente, logado, mostra "Partida não encontrada"', async ({
    page,
  }) => {
    await loginViaUi(page, organizerEmail);

    await page.goto(`/matches/${randomUUID()}`);

    await expect(page.getByTestId("match-details-not-found")).toBeVisible({
      timeout: 15_000,
    });
    await expect(page.getByTestId("match-details-name")).toHaveCount(0);
  });

  test('partida cancelada, logado, mostra "Esta partida foi cancelada"', async ({
    page,
    request,
  }) => {
    const cancelResponse = await request.post(
      `${API_URL}/api/v1/matches/${cancelledMatchId}/cancel`,
      { headers: { Authorization: `Bearer ${organizerToken}` } },
    );
    expect(cancelResponse.status()).toBe(200);

    await loginViaUi(page, organizerEmail);
    await page.goto(`/matches/${cancelledMatchId}`);

    await expect(page.getByTestId("match-details-cancelled")).toBeVisible({
      timeout: 15_000,
    });
    await expect(page.getByTestId("match-details-name")).toHaveCount(0);
  });

  test("id inexistente com UA de bot devolve metadados genéricos da marca, sem 500", async ({
    request,
  }) => {
    const response = await request.get(
      `${FRONT_ORIGIN}/matches/${randomUUID()}`,
      { headers: { "User-Agent": BOT_UA } },
    );
    expect(response.status()).not.toBe(500);
    expect(response.status()).toBe(200);

    const head = headOf(await response.text());
    expect(head).toContain("<title>Fecha11</title>");
    expect(metaContent(head, "property", "og:title")).toBe("Fecha11");
  });
});
