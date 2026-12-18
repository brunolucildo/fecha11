import { mkdirSync } from "node:fs";
import path from "node:path";
import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type Page,
} from "@playwright/test";

/**
 * E2E da página pública da pelada por link curto `/p/[code]` (spec 0038,
 * Tester da Fatia 6): front real -> API real -> banco real, sem mocks.
 *
 * Cobre: visitante anônimo (sem cookies) vê o resumo público e não vê rua/CEP/
 * descrição; "Entrar para pedir vaga" leva ao login com retorno e, após login
 * com conta verificada, ao detalhe; logado é levado automaticamente de
 * `/p/<code>` ao detalhe da data e não vê o conteúdo público; código
 * inexistente e de formato inválido mostram "Essa pelada não está mais disponível" (HTTP 200,
 * sem dado privado); série (`?occurrenceId=`) mostra a data pedida e data
 * cancelada tem aviso + "Ver próxima data"; `<head>` (og:*, robots noindex);
 * layout sem rolagem horizontal em 390x844 e 1280x800.
 *
 * Não força 429 (coberto no xUnit). Premissa de cache: a página usa
 * `'use cache'` por código + data (janela de minutos), então cada cenário de
 * cancelamento usa uma data que o teste ainda não abriu antes de cancelar.
 *
 * Serial (`mode: "serial"`) para não estourar os limites por IP. Limpa as
 * partidas criadas em `afterAll` (cancelamento pela API).
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const SP_TIMEZONE = "America/Sao_Paulo";
const PRIVATE_STREET = "Rua das Flores, 100";
const PRIVATE_ZIP = "01310100";
const PRIVATE_DESCRIPTION = "Descricao-privada-E2E-publica-0038";
const SCREENSHOT_DIR =
  process.env.E2E_SCREENSHOT_DIR ?? path.join("test-results", "public-match");

test.use({ timezoneId: SP_TIMEZONE });
test.describe.configure({ mode: "serial", timeout: 150_000 });

type VerifiedUser = { email: string; fullName: string };
type CreatedMatch = {
  id: string;
  shareCode: string;
  occurrences: { occurrenceId: string; startsAt: string }[];
};

function uniqueEmail(prefix: string) {
  return `${prefix}-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

function uniqueStamp() {
  return `${Date.now()}${Math.random().toString(36).slice(2, 6)}`;
}

/** Data `YYYY-MM-DD` no fuso de São Paulo, `days` dias à frente de hoje. */
function spDateInDays(days: number): string {
  const now = new Date(Date.now() + days * 24 * 60 * 60 * 1000);
  return new Intl.DateTimeFormat("en-CA", {
    timeZone: SP_TIMEZONE,
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
  }).format(now);
}

/** Início/fim em horário de Brasília (sem horário de verão desde 2019: -03:00). */
function spWindow(days: number, startHour: number, endHour: number) {
  const date = spDateInDays(days);
  const pad = (n: number) => String(n).padStart(2, "0");
  return {
    startsAt: `${date}T${pad(startHour)}:00:00-03:00`,
    endsAt: `${date}T${pad(endHour)}:00:00-03:00`,
  };
}

/** `dd/mm` e `HH:mm` como aparecem na página, em São Paulo. */
function spDayMonth(iso: string): string {
  return new Intl.DateTimeFormat("pt-BR", {
    timeZone: SP_TIMEZONE,
    day: "2-digit",
    month: "2-digit",
  }).format(new Date(iso));
}

/**
 * Bloco principal da página pública. Durante o streaming do Suspense o DOM
 * tem, por alguns instantes, uma cópia oculta (`<div hidden id="S:1">`) do
 * mesmo `<main>`, além do conteúdo visível; o strict mode do locator falha
 * nessa janela. Espera até restar uma única cópia (observado: ~1,5 s).
 */
async function publicMatch(page: Page) {
  const main = page.getByTestId("public-match");
  await expect(main).toHaveCount(1, { timeout: 15_000 });
  return main;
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

/** Confirma o e-mail pela API (mesmo endpoint de `/confirmar-email`). */
async function confirmViaApi(request: APIRequestContext, email: string) {
  let link = "";
  await expect(async () => {
    const response = await request.get(
      `${API_URL}/api/v1/dev/last-email?to=${encodeURIComponent(email)}`,
    );
    expect(response.ok()).toBeTruthy();
    link = ((await response.json()) as { confirmationLink: string })
      .confirmationLink;
    expect(link).toBeTruthy();
  }).toPass({ timeout: 30_000 });

  const url = new URL(link);
  const response = await request.post(`${API_URL}/api/v1/auth/confirm-email`, {
    data: {
      userId: url.searchParams.get("userId"),
      token: url.searchParams.get("token"),
    },
  });
  expect(response.status(), "confirm-email deveria devolver 200").toBe(200);
}

async function createVerifiedUser(
  browser: Browser,
  prefix: string,
  fullName: string,
): Promise<VerifiedUser> {
  const email = uniqueEmail(prefix);
  const context = await browser.newContext();
  const page = await context.newPage();
  await registerViaUi(page, email, fullName);
  await confirmViaApi(context.request, email);
  await context.close();
  return { email, fullName };
}

async function loginToken(
  request: APIRequestContext,
  email: string,
): Promise<string> {
  const response = await request.post(`${API_URL}/api/v1/auth/login`, {
    data: { email, password: PASSWORD },
  });
  expect(response.ok(), `login via API de ${email}`).toBeTruthy();
  return ((await response.json()) as { accessToken: string }).accessToken;
}

async function loginViaUi(page: Page, email: string, redirectTo?: string) {
  const target = redirectTo
    ? `/login?redirect=${encodeURIComponent(redirectTo)}`
    : "/login";
  await page.goto(target);
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(PASSWORD);
  await page.getByTestId("login-submit").click();
}

/** Cria partida (ou série) pela API autenticada; devolve id, código e datas. */
async function createMatchViaApi(
  request: APIRequestContext,
  token: string,
  opts: {
    name: string;
    days: number;
    recurrence?: { type: "Weekly"; count: number };
  },
): Promise<CreatedMatch> {
  const window = spWindow(opts.days, 19, 21);
  const response = await request.post(`${API_URL}/api/v1/matches`, {
    headers: { Authorization: `Bearer ${token}` },
    data: {
      name: opts.name,
      description: PRIVATE_DESCRIPTION,
      sportCategoryId: "Futsal",
      competitionLevelId: "Recreativo",
      minAge: 18,
      maxAge: 45,
      isFree: false,
      pricePerParticipant: 20,
      approvalMode: "Automatic",
      additionalInstructions: "Chegar 10 minutos antes.",
      startsAt: window.startsAt,
      endsAt: window.endsAt,
      totalCapacity: 10,
      minimumPlayers: 5,
      addressStreet: PRIVATE_STREET,
      addressNeighborhood: "Centro",
      addressCity: "São Paulo",
      addressState: "SP",
      addressZipCode: PRIVATE_ZIP,
      ...(opts.recurrence
        ? {
            recurrenceType: opts.recurrence.type,
            recurrenceCount: opts.recurrence.count,
          }
        : {}),
    },
  });
  expect(response.status(), `criação de "${opts.name}" deveria dar 201`).toBe(
    201,
  );
  const body = (await response.json()) as {
    id: string;
    shareCode: string;
    occurrences: { occurrenceId: string; startsAt: string }[];
  };
  expect(body.shareCode, "criação autenticada devolve shareCode").toMatch(
    /^[abcdefghjkmnpqrstuvwxyz23456789]{8}$/,
  );
  return {
    id: body.id,
    shareCode: body.shareCode,
    occurrences: [...body.occurrences].sort((a, b) =>
      a.startsAt.localeCompare(b.startsAt),
    ),
  };
}

async function cancelOccurrenceViaApi(
  request: APIRequestContext,
  token: string,
  matchId: string,
  occurrenceId: string,
) {
  const response = await request.post(
    `${API_URL}/api/v1/matches/${matchId}/occurrences/${occurrenceId}/cancel`,
    { headers: { Authorization: `Bearer ${token}` } },
  );
  expect(response.status(), "cancelar data deveria dar 200").toBe(200);
}

/** Lê uma `<meta>` do HTML bruto (sem JS), por `property` ou `name`. */
function metaContent(html: string, key: string): string | null {
  const tags = html.match(/<meta\b[^>]*>/gi) ?? [];
  for (const tag of tags) {
    const attr = new RegExp(`(?:property|name)=["']${key}["']`, "i");
    if (!attr.test(tag)) continue;
    const content = tag.match(/content=["']([^"']*)["']/i);
    if (content) return content[1];
  }
  return null;
}

/** Texto do `<title>` do HTML bruto (sem JS). */
function titleOf(html: string): string | null {
  const match = html.match(/<title[^>]*>([^<]*)<\/title>/i);
  return match ? match[1] : null;
}

const stamp = uniqueStamp();
const matchName = `Pelada Publica ${stamp}`;
const seriesName = `Pelada Serie ${stamp}`;

let organizerToken = "";
let player: VerifiedUser;
let matchA: CreatedMatch;
let seriesMatch: CreatedMatch;

test.beforeAll(async ({ browser, request }) => {
  const organizer = await createVerifiedUser(
    browser,
    "organizador-publico",
    "Organizador Publico",
  );
  player = await createVerifiedUser(
    browser,
    "jogador-publico",
    "Jogador Publico",
  );
  organizerToken = await loginToken(request, organizer.email);
  matchA = await createMatchViaApi(request, organizerToken, {
    name: matchName,
    days: 30,
  });
  seriesMatch = await createMatchViaApi(request, organizerToken, {
    name: seriesName,
    days: 40,
    recurrence: { type: "Weekly", count: 3 },
  });
});

test.afterAll(async ({ request }) => {
  for (const created of [matchA, seriesMatch]) {
    if (!created) continue;
    await request.post(`${API_URL}/api/v1/matches/${created.id}/cancel`, {
      headers: { Authorization: `Bearer ${organizerToken}` },
    });
  }
});

test.describe("visitante anônimo", () => {
  test("vê o resumo público, sem rua, CEP nem descrição, e 'Entrar para pedir vaga' leva ao login com retorno", async ({
    page,
  }) => {
    await page.goto(`/p/${matchA.shareCode}`);

    const main = await publicMatch(page);
    await expect(main).toBeVisible();
    await expect(page.getByRole("heading", { level: 1 })).toHaveCount(1);
    await expect(
      page.getByRole("heading", { level: 1, name: matchName }),
    ).toBeVisible();
    await expect(main).toContainText("Centro · São Paulo/SP");
    await expect(main).toContainText(/\d+ vagas disponíveis de 10/);
    await expect(main).toContainText(/R\$\s20,00/);

    const body = (await page.locator("body").textContent()) ?? "";
    expect(body).not.toContain("Rua das Flores");
    expect(body).not.toContain(PRIVATE_ZIP);
    expect(body).not.toContain("01310-100");
    expect(body).not.toContain(PRIVATE_DESCRIPTION);

    const cta = page.getByRole("link", { name: "Entrar para pedir vaga" });
    await expect(cta).toBeVisible();
    await cta.click();

    const expectedReturn = `/matches/${matchA.id}?occurrenceId=${matchA.occurrences[0].occurrenceId}`;
    await expect(page).toHaveURL(
      (url) =>
        url.pathname === "/login" &&
        url.searchParams.get("redirect") === expectedReturn,
      { timeout: 15_000 },
    );
  });

  test("após login com conta verificada, volta ao detalhe da partida", async ({
    page,
  }) => {
    await loginViaUi(
      page,
      player.email,
      `/matches/${matchA.id}?occurrenceId=${matchA.occurrences[0].occurrenceId}`,
    );
    await expect(page).toHaveURL(
      new RegExp(`/matches/${matchA.id}\\?occurrenceId=`),
      { timeout: 15_000 },
    );
    await expect(page.getByText(matchName).first()).toBeVisible();
  });
});

test.describe("visitante logado", () => {
  test("com sessão, /p/<code> termina automaticamente no detalhe da data, sem conteúdo público", async ({
    page,
    context,
  }) => {
    await loginViaUi(page, player.email);
    await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
    const cookies = await context.cookies();
    expect(
      cookies.some((cookie) => cookie.name === "fecha11_refresh"),
      "login deveria gravar o cookie fecha11_refresh",
    ).toBe(true);

    // Sem occurrenceId na URL, o redirecionamento não inventa um.
    const bareDetailPath = `/matches/${matchA.id}`;
    await page.goto(`/p/${matchA.shareCode}`);
    await expect(page).toHaveURL(
      (url) => url.pathname + url.search === bareDetailPath,
      { timeout: 15_000 },
    );
    await expect(page.getByTestId("public-match")).toHaveCount(0);
    await expect(
      page.getByRole("link", { name: "Entrar para pedir vaga" }),
    ).toHaveCount(0);
    await expect(
      page.getByRole("link", { name: "Ver pelada e reservar" }),
    ).toHaveCount(0);

    // Com occurrenceId na URL, repassa só esse.
    const dateId = matchA.occurrences[0].occurrenceId;
    const dateDetailPath = `/matches/${matchA.id}?occurrenceId=${dateId}`;
    await page.goto(`/p/${matchA.shareCode}?occurrenceId=${dateId}`);
    await expect(page).toHaveURL(
      (url) => url.pathname + url.search === dateDetailPath,
      { timeout: 15_000 },
    );
    await expect(page.getByTestId("public-match")).toHaveCount(0);
  });

  test("com sessão, código inexistente mostra 'Essa pelada não está mais disponível' sem redirecionar", async ({
    page,
  }) => {
    await loginViaUi(page, player.email);
    await expect(page).toHaveURL("/perfil", { timeout: 15_000 });

    await page.goto("/p/zzzzzzzz");
    await expect(
      page.getByRole("heading", {
        level: 1,
        name: "Essa pelada não está mais disponível",
      }),
    ).toBeVisible({ timeout: 15_000 });
    expect(new URL(page.url()).pathname).toBe("/p/zzzzzzzz");
  });
});

test.describe("códigos que não existem", () => {
  test("código inexistente: página 200 com 'Essa pelada não está mais disponível' e link para /explorar", async ({
    page,
  }) => {
    const response = await page.goto("/p/zzzzzzzz");
    expect(response?.status()).toBe(200);
    await expect(
      page.getByRole("heading", {
        level: 1,
        name: "Essa pelada não está mais disponível",
      }),
    ).toBeVisible();
    await expect(
      page.getByRole("link", { name: "Ver peladas perto de você" }),
    ).toHaveAttribute("href", "/explorar");
    await expect(page.getByText(matchName)).toHaveCount(0);
  });

  test("?occurrenceId= inválido na página: 'Essa pelada não está mais disponível', sem dado da partida", async ({
    page,
  }) => {
    const response = await page.goto(
      `/p/${matchA.shareCode}?occurrenceId=nao-e-uma-data`,
    );
    expect(response?.status()).toBe(200);
    await expect(
      page.getByRole("heading", {
        level: 1,
        name: "Essa pelada não está mais disponível",
      }),
    ).toBeVisible();
    await expect(page.getByText(matchName)).toHaveCount(0);
  });

  test("código de formato inválido: página 200 com 'Essa pelada não está mais disponível', sem chamar a API", async ({
    page,
  }) => {
    const response = await page.goto("/p/abcdefgi");
    expect(response?.status()).toBe(200);
    await expect(
      page.getByRole("heading", {
        level: 1,
        name: "Essa pelada não está mais disponível",
      }),
    ).toBeVisible();
    await expect(
      page.getByRole("link", { name: "Ver peladas perto de você" }),
    ).toHaveAttribute("href", "/explorar");
  });
});

test.describe("série de partidas", () => {
  test("?occurrenceId= da 2ª data mostra a 2ª data", async ({ page }) => {
    const second = seriesMatch.occurrences[1];
    await page.goto(
      `/p/${seriesMatch.shareCode}?occurrenceId=${second.occurrenceId}`,
    );
    const main = await publicMatch(page);
    await expect(main).toBeVisible();
    await expect(main).toContainText(spDayMonth(second.startsAt));
    expect(spDayMonth(second.startsAt)).not.toBe(
      spDayMonth(seriesMatch.occurrences[0].startsAt),
    );
    await expect(main).not.toContainText(
      spDayMonth(seriesMatch.occurrences[0].startsAt),
    );
  });

  test("data cancelada mostra aviso e 'Ver próxima data' leva à próxima ativa", async ({
    page,
    request,
  }) => {
    // 1ª data: cancelada agora, nunca aberta antes (sem cache de página).
    const cancelled = seriesMatch.occurrences[0];
    const next = seriesMatch.occurrences[1];
    await cancelOccurrenceViaApi(
      request,
      organizerToken,
      seriesMatch.id,
      cancelled.occurrenceId,
    );

    await page.goto(
      `/p/${seriesMatch.shareCode}?occurrenceId=${cancelled.occurrenceId}`,
    );
    await expect(page.getByText("Essa data foi cancelada")).toBeVisible({
      timeout: 15_000,
    });
    await expect(
      page.getByRole("button", { name: /Compartilhar/ }),
    ).toHaveCount(0);
    await expect(
      page.getByRole("link", { name: "Entrar para pedir vaga" }),
    ).toHaveCount(0);

    const nextLink = page.getByRole("link", { name: "Ver próxima data" });
    await expect(nextLink).toHaveAttribute(
      "href",
      `/p/${seriesMatch.shareCode}?occurrenceId=${next.occurrenceId}`,
    );
    await nextLink.click();
    await expect(page).toHaveURL(
      new RegExp(`occurrenceId=${next.occurrenceId}`),
      { timeout: 15_000 },
    );
    await expect(await publicMatch(page)).toContainText(
      spDayMonth(next.startsAt),
    );
    await expect(page.getByText("Essa data foi cancelada")).toHaveCount(0);
  });
});

test.describe("metadados de compartilhamento (HTML bruto, sem JS)", () => {
  test("og:title com o nome, og:description com bairro e cidade, sem rua/CEP, og:image e noindex", async ({
    request,
  }) => {
    const response = await request.get(`/p/${matchA.shareCode}`);
    expect(response.status()).toBe(200);
    const html = await response.text();

    expect(metaContent(html, "og:title")).toBe(matchName);
    const description = metaContent(html, "og:description") ?? "";
    expect(description).toContain("Futsal");
    expect(description).toContain("Centro");
    expect(description).toContain("São Paulo");
    expect(description).not.toContain("Rua das Flores");
    expect(description).not.toContain(PRIVATE_ZIP);
    expect(description).not.toContain("01310-100");
    expect(description).not.toContain(PRIVATE_DESCRIPTION);
    expect(metaContent(html, "og:url") ?? "").toContain(
      `/p/${matchA.shareCode}`,
    );
    expect(metaContent(html, "og:image") ?? "").toMatch(/^https?:\/\//);
    expect(metaContent(html, "robots") ?? "").toContain("noindex");
    expect(html).not.toContain(PRIVATE_STREET);
  });

  test("código inexistente: og:title genérico da marca e noindex", async ({
    request,
  }) => {
    const response = await request.get("/p/zzzzzzzz");
    expect(response.status()).toBe(200);
    const html = await response.text();

    expect(metaContent(html, "og:title")).toBe("Fecha11");
    expect(titleOf(html)).toContain("Fecha11");
    expect(html).not.toContain(matchName);
    expect(metaContent(html, "robots") ?? "").toContain("noindex");
  });

  test("?occurrenceId= inválido: og:title genérico e noindex, sem dado da partida", async ({
    request,
  }) => {
    const response = await request.get(
      `/p/${matchA.shareCode}?occurrenceId=nao-e-uma-data`,
    );
    expect(response.status()).toBe(200);
    const html = await response.text();

    expect(metaContent(html, "og:title")).toBe("Fecha11");
    expect(html).not.toContain(matchName);
    expect(metaContent(html, "robots") ?? "").toContain("noindex");
  });

  test("?occurrenceId= repetido: og:title genérico, sem dado da partida", async ({
    request,
  }) => {
    const response = await request.get(
      `/p/${matchA.shareCode}?occurrenceId=${matchA.occurrences[0].occurrenceId}&occurrenceId=${matchA.occurrences[0].occurrenceId}`,
    );
    expect(response.status()).toBe(200);
    const html = await response.text();

    expect(metaContent(html, "og:title")).toBe("Fecha11");
    expect(html).not.toContain(matchName);
  });

  test("GET /p/<código> não devolve Set-Cookie (R17: nenhum cookie para quem abre)", async ({
    request,
  }) => {
    const response = await request.get(`/p/${matchA.shareCode}`);
    expect(response.status()).toBe(200);
    expect(response.headers()["set-cookie"]).toBeUndefined();
    const missing = await request.get("/p/zzzzzzzz");
    expect(missing.headers()["set-cookie"]).toBeUndefined();
  });
});

test.describe("layout e capturas", () => {
  for (const viewport of [
    { name: "390", width: 390, height: 844 },
    { name: "1280", width: 1280, height: 800 },
  ]) {
    test(`${viewport.width}x${viewport.height}: sem rolagem horizontal e captura salva`, async ({
      page,
    }) => {
      await page.setViewportSize({
        width: viewport.width,
        height: viewport.height,
      });
      await page.goto(`/p/${matchA.shareCode}`);
      await expect(await publicMatch(page)).toBeVisible();
      await expect(
        page.getByRole("link", { name: "Entrar para pedir vaga" }),
      ).toBeVisible();

      const overflow = await page.evaluate(() => ({
        scrollWidth: document.documentElement.scrollWidth,
        innerWidth: window.innerWidth,
      }));
      expect(
        overflow.scrollWidth,
        `scrollWidth ${overflow.scrollWidth} > innerWidth ${overflow.innerWidth}`,
      ).toBeLessThanOrEqual(overflow.innerWidth);

      mkdirSync(SCREENSHOT_DIR, { recursive: true });
      await page.screenshot({
        path: path.join(SCREENSHOT_DIR, `p-${viewport.name}.png`),
        fullPage: true,
      });
    });
  }
});
