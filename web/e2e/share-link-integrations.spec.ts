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
 * E2E das integrações do link curto (spec 0038, R10, R11, R18; Tester da
 * Fatia 7): front real -> API real -> banco real, sem mocks.
 *
 * (a) criação pela UI mostra "Divulgar sua pelada" com `/p/<código>` e
 *     "Copiar link" mostra "Link copiado";
 * (b) o link da tela de sucesso, em contexto anônimo, abre a pelada pública;
 * (c) "Compartilhar" em "Organizadas" abre o painel com o link da data;
 * (d) "Gerar novo link" pede confirmação, troca o link na tela e o antigo vira
 *     "Essa pelada não está mais disponível" em contexto anônimo, enquanto o novo abre a pelada;
 * (e) participante não vê "Gerar novo link" no painel do detalhe;
 * (f) data e partida canceladas não têm "Compartilhar" em "Passadas".
 *
 * Premissa de cache: a página pública usa `'use cache'` por código (minutos).
 * Por isso o link revogado em (d) é de uma partida que nenhum teste abriu
 * antes da troca. Serial, `--workers=1`. Limpa as partidas criadas em afterAll.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const SP_TIMEZONE = "America/Sao_Paulo";
const CODE_REGEX = /\/p\/([abcdefghjkmnpqrstuvwxyz23456789]{8})(?:\?|$)/;
const SCREENSHOT_DIR =
  process.env.E2E_SHARE_SCREENSHOT_DIR ??
  "C:\\Users\\User\\AppData\\Local\\Temp\\claude\\s\\606490650041\\scratchpad";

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

/** Data/hora local (formato de `<input type="datetime-local">`) a N dias. */
function localDateTimeInDays(days: number, hour: number): string {
  const date = new Date();
  date.setDate(date.getDate() + days);
  date.setHours(hour, 0, 0, 0);
  const pad = (value: number) => String(value).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

/** Início/fim em horário de Brasília (sem horário de verão desde 2019: -03:00). */
function spWindow(days: number, startHour: number, endHour: number) {
  const now = new Date(Date.now() + days * 24 * 60 * 60 * 1000);
  const date = new Intl.DateTimeFormat("en-CA", {
    timeZone: SP_TIMEZONE,
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
  }).format(now);
  const pad = (n: number) => String(n).padStart(2, "0");
  return {
    startsAt: `${date}T${pad(startHour)}:00:00-03:00`,
    endsAt: `${date}T${pad(endHour)}:00:00-03:00`,
  };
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

async function loginViaUi(page: Page, email: string) {
  await page.goto("/login");
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(PASSWORD);
  await page.getByTestId("login-submit").click();
  await expect(page).not.toHaveURL(/\/login/, { timeout: 15_000 });
}

/** Cria partida (ou série) pela API autenticada; devolve id, código e datas. */
async function createMatchViaApi(
  request: APIRequestContext,
  token: string,
  name: string,
  days: number,
  recurrenceCount?: number,
): Promise<CreatedMatch> {
  const window = spWindow(days, 19, 21);
  const response = await request.post(`${API_URL}/api/v1/matches`, {
    headers: { Authorization: `Bearer ${token}` },
    data: {
      name,
      description: "Partida para o E2E do link curto",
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
      addressStreet: "Rua das Flores, 100",
      addressNeighborhood: "Centro",
      addressCity: "São Paulo",
      addressState: "SP",
      addressZipCode: "01310100",
      ...(recurrenceCount ? { recurrenceType: "Weekly", recurrenceCount } : {}),
    },
  });
  expect(response.status(), `criação de "${name}" deveria dar 201`).toBe(201);
  const body = (await response.json()) as CreatedMatch;
  return {
    id: body.id,
    shareCode: body.shareCode,
    occurrences: [...body.occurrences].sort((a, b) =>
      a.startsAt.localeCompare(b.startsAt),
    ),
  };
}

async function cancelMatchViaApi(
  request: APIRequestContext,
  token: string,
  matchId: string,
) {
  const response = await request.post(
    `${API_URL}/api/v1/matches/${matchId}/cancel`,
    { headers: { Authorization: `Bearer ${token}` } },
  );
  expect(response.status(), "cancelar partida deveria dar 200").toBe(200);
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

/** Abre o painel de uma data de "Organizadas" pelo botão "Compartilhar". */
async function openOrganizedShare(page: Page, occurrenceId: string) {
  await page.goto("/minhas-partidas?aba=organizadas");
  const button = page.getByTestId(`my-organized-share-${occurrenceId}`);
  await expect(button).toBeVisible({ timeout: 15_000 });
  await button.click();
  await expect(page.getByTestId("share-panel")).toBeVisible();
}

function codeFromUrl(value: string): string {
  const match = value.match(CODE_REGEX);
  expect(
    match,
    `link deveria ter /p/<código de 8 caracteres>: ${value}`,
  ).not.toBeNull();
  return match![1];
}

/** Partida e data do organizador pelo nome, em "Organizadas" (ativas). */
async function ownerMatchByName(
  request: APIRequestContext,
  name: string,
): Promise<{ matchId: string; occurrenceId: string }> {
  const response = await request.get(
    `${API_URL}/api/v1/me/matches?section=Active&pageSize=50`,
    { headers: { Authorization: `Bearer ${organizerToken}` } },
  );
  expect(response.ok(), "listar Organizadas deveria dar 200").toBeTruthy();
  const body = (await response.json()) as {
    items: { name: string; matchId: string; occurrenceId: string }[];
  };
  const found = body.items.find((item) => item.name === name);
  expect(found, `partida "${name}" deveria estar em Organizadas`).toBeDefined();
  return { matchId: found!.matchId, occurrenceId: found!.occurrenceId };
}

const stamp = uniqueStamp();
const uiMatchName = `Pelada Share UI ${stamp}`;
const regenMatchName = `Pelada Share Regen ${stamp}`;
const pastMatchName = `Pelada Share Passada ${stamp}`;
const seriesMatchName = `Pelada Share Serie ${stamp}`;

let organizerEmail = "";
let playerEmail = "";
let organizerToken = "";
let uiMatch: {
  matchId: string;
  shareCode: string;
  occurrenceId: string;
} | null = null;
let regenMatch: CreatedMatch | null = null;
let cancelledMatch: CreatedMatch | null = null;
let seriesMatch: CreatedMatch | null = null;
const createdForCleanup: CreatedMatch[] = [];

test.beforeAll(async ({ browser, request }) => {
  const organizer = await createVerifiedUser(
    browser,
    "organizador-share",
    "Organizador Share",
  );
  const player = await createVerifiedUser(
    browser,
    "jogador-share",
    "Jogador Share",
  );
  organizerEmail = organizer.email;
  playerEmail = player.email;
  organizerToken = await loginToken(request, organizer.email);
});

test.afterAll(async ({ request }) => {
  for (const created of createdForCleanup) {
    await request.post(`${API_URL}/api/v1/matches/${created.id}/cancel`, {
      headers: { Authorization: `Bearer ${organizerToken}` },
    });
  }
});

test.describe("criação e divulgação pelo organizador", () => {
  test("(a) tela de sucesso mostra 'Divulgar sua pelada' com link curto e 'Link copiado'", async ({
    browser,
    request,
  }) => {
    const context = await browser.newContext();
    await context.grantPermissions(["clipboard-read", "clipboard-write"], {
      origin: `http://localhost:${process.env.E2E_WEB_PORT ?? "3000"}`,
    });
    const page = await context.newPage();
    await loginViaUi(page, organizerEmail);

    await page.goto("/partidas/criar");
    await expect(page.getByTestId("criar-partida-form")).toBeVisible();
    await page.getByTestId("criar-partida-name-input").fill(uiMatchName);
    await page
      .getByTestId("criar-partida-description-textarea")
      .fill("Partida criada pela UI no E2E do link curto.");
    await page
      .getByTestId("criar-partida-sport-category-select")
      .selectOption("Futsal");
    await page
      .getByTestId("criar-partida-competition-level-select")
      .selectOption("Recreativo");
    await page.getByTestId("criar-partida-min-age-input").fill("18");
    await page.getByTestId("criar-partida-max-age-input").fill("45");
    await page.getByTestId("criar-partida-price-input").fill("25.50");
    await page
      .getByTestId("criar-partida-approval-mode-select")
      .selectOption("Automatic");
    await page
      .getByTestId("criar-partida-start-date-input")
      .fill(localDateTimeInDays(35, 19).slice(0, 10));
    await page
      .getByTestId("criar-partida-start-time-input")
      .fill(localDateTimeInDays(35, 19).slice(11, 16));
    await page.getByTestId("criar-partida-duration-select").selectOption("60");
    await page.getByTestId("criar-partida-total-capacity-input").fill("10");
    await page.getByTestId("criar-partida-minimum-players-input").fill("5");
    await page
      .getByTestId("criar-partida-address-street-input")
      .fill("Rua das Flores, 100");
    await page
      .getByTestId("criar-partida-address-neighborhood-input")
      .fill("Centro");
    await page
      .getByTestId("criar-partida-address-city-input")
      .fill("São Paulo");
    await page.getByTestId("criar-partida-address-state-select").click();
    await page
      .getByTestId("criar-partida-address-state-select-option-SP")
      .click();
    await page
      .getByTestId("criar-partida-address-zip-code-input")
      .fill("01310-100");
    await page.getByTestId("criar-partida-submit").click();

    await expect(page.getByTestId("criar-partida-success")).toBeVisible({
      timeout: 15_000,
    });
    const divulgar = page.getByTestId("criar-partida-divulgar");
    await expect(
      divulgar.getByRole("heading", { name: "Divulgar sua pelada" }),
    ).toBeVisible();
    const linkText =
      (await page.getByTestId("criar-partida-divulgar-link").textContent()) ??
      "";
    const shareCode = codeFromUrl(linkText.trim());
    await page.getByTestId("criar-partida-divulgar-copy").click();
    await expect(
      page.getByTestId("criar-partida-divulgar-feedback"),
    ).toHaveText("Link copiado");
    const clipboard = await page.evaluate(() => navigator.clipboard.readText());
    expect(clipboard).toContain(`/p/${shareCode}`);
    // Partida única: o link não leva occurrenceId (só série leva).
    expect(clipboard).not.toContain("occurrenceId");
    await context.close();

    const owned = await ownerMatchByName(request, uiMatchName);
    const { matchId, occurrenceId } = owned;
    uiMatch = { matchId, shareCode, occurrenceId };
    createdForCleanup.push({ id: matchId, shareCode, occurrences: [] });
  });

  test("(b) o link da tela de sucesso, anônimo, abre a pelada pública", async ({
    browser,
  }) => {
    expect(uiMatch, "passo (a) deveria ter criado a partida").not.toBeNull();
    const anon = await browser.newContext();
    const page = await anon.newPage();
    await page.goto(`/p/${uiMatch!.shareCode}`);
    const main = page.getByTestId("public-match");
    await expect(main).toHaveCount(1, { timeout: 15_000 });
    await expect(
      page.getByRole("heading", { level: 1, name: uiMatchName }),
    ).toBeVisible();
    await anon.close();
  });

  test("(c) 'Compartilhar' em Organizadas de partida única usa o link sem occurrenceId e o texto leva o bairro", async ({
    page,
  }) => {
    expect(uiMatch).not.toBeNull();
    await loginViaUi(page, organizerEmail);
    await openOrganizedShare(page, uiMatch!.occurrenceId);

    const url = await page.getByTestId("share-panel-url").inputValue();
    expect(url).toMatch(new RegExp(`/p/${uiMatch!.shareCode}$`));
    expect(url).not.toContain("occurrenceId");

    const whatsapp =
      (await page.getByTestId("share-panel-whatsapp").getAttribute("href")) ??
      "";
    const text = decodeURIComponent(whatsapp);
    expect(text).toContain("Centro, São Paulo");
    expect(text).toContain(`/p/${uiMatch!.shareCode}`);
    expect(text).not.toContain("Rua das Flores");
    expect(text).not.toContain("01310");
    await page.keyboard.press("Escape");
  });

  test("(c2) 'Compartilhar' em Organizadas de série usa o link com occurrenceId da data do cartão", async ({
    page,
    request,
  }) => {
    const series = await createMatchViaApi(
      request,
      organizerToken,
      `Pelada Share Serie Org ${stamp}`,
      46,
      2,
    );
    createdForCleanup.push(series);
    const occurrenceId = series.occurrences[1].occurrenceId;

    await loginViaUi(page, organizerEmail);
    await openOrganizedShare(page, occurrenceId);

    const url = await page.getByTestId("share-panel-url").inputValue();
    expect(url).toContain(`/p/${series.shareCode}`);
    expect(url).toContain(`occurrenceId=${occurrenceId}`);
    const whatsapp =
      (await page.getByTestId("share-panel-whatsapp").getAttribute("href")) ??
      "";
    expect(decodeURIComponent(whatsapp)).toContain("Centro, São Paulo");
    await page.keyboard.press("Escape");
  });

  test("(d) 'Gerar novo link' troca o link; o antigo some para anônimo e o novo abre", async ({
    browser,
    request,
    page,
  }) => {
    regenMatch = await createMatchViaApi(
      request,
      organizerToken,
      regenMatchName,
      42,
      2,
    );
    createdForCleanup.push(regenMatch);
    const occurrenceId = regenMatch.occurrences[0].occurrenceId;
    const oldUrl = `/p/${regenMatch.shareCode}?occurrenceId=${occurrenceId}`;

    await loginViaUi(page, organizerEmail);
    await openOrganizedShare(page, occurrenceId);
    const urlInput = page.getByTestId("share-panel-url");
    await expect(urlInput).toHaveValue(
      new RegExp(`/p/${regenMatch.shareCode}`),
    );
    const before = await urlInput.inputValue();

    await page.getByTestId("share-panel-regenerate").click();
    await expect(
      page.getByText("Quem já recebeu o link antigo não vai conseguir abrir."),
    ).toBeVisible();
    await page.getByTestId("share-panel-regenerate-cancel").click();
    await expect(
      page.getByTestId("share-panel-regenerate-confirm"),
    ).toHaveCount(0);
    await expect(urlInput).toHaveValue(before);

    await page.getByTestId("share-panel-regenerate").click();
    await page.getByTestId("share-panel-regenerate-confirm").click();
    await expect(page.getByTestId("share-panel-feedback")).toContainText(
      "Novo link gerado",
    );
    await expect(urlInput).not.toHaveValue(before);
    const after = await urlInput.inputValue();
    const newCode = codeFromUrl(after);
    expect(newCode).not.toBe(regenMatch.shareCode);
    expect(after).toContain(`occurrenceId=${occurrenceId}`);

    const anon = await browser.newContext();
    const anonPage = await anon.newPage();
    await anonPage.goto(oldUrl);
    await expect(
      anonPage.getByRole("heading", {
        name: "Essa pelada não está mais disponível",
      }),
    ).toBeVisible({ timeout: 15_000 });
    await anonPage.goto(new URL(after).pathname + new URL(after).search);
    await expect(anonPage.getByTestId("public-match")).toHaveCount(1, {
      timeout: 15_000,
    });
    await expect(
      anonPage.getByRole("heading", { level: 1, name: regenMatchName }),
    ).toBeVisible();
    await anon.close();
  });

  test("(e) participante não vê 'Gerar novo link' no painel do detalhe", async ({
    page,
  }) => {
    expect(uiMatch).not.toBeNull();
    await loginViaUi(page, playerEmail);
    // Partida única: detalhe sem occurrenceId na URL.
    await page.goto(`/matches/${uiMatch!.matchId}`);
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });
    await page.getByTestId("match-details-share").click();
    await expect(page.getByTestId("share-panel")).toBeVisible();
    await expect(page.getByTestId("share-panel-url")).toHaveValue(
      new RegExp(`/p/${uiMatch!.shareCode}`),
    );
    await expect(page.getByTestId("share-panel-regenerate")).toHaveCount(0);
    // Partida única: detalhe usa effectiveOccurrenceId, sem data no link.
    expect(
      await page.getByTestId("share-panel-url").inputValue(),
    ).not.toContain("occurrenceId");
    await page.keyboard.press("Escape");
  });

  test("(f) data e partida canceladas não têm 'Compartilhar' em Passadas", async ({
    page,
    request,
  }) => {
    cancelledMatch = await createMatchViaApi(
      request,
      organizerToken,
      pastMatchName,
      44,
    );
    createdForCleanup.push(cancelledMatch);
    await cancelMatchViaApi(request, organizerToken, cancelledMatch.id);

    seriesMatch = await createMatchViaApi(
      request,
      organizerToken,
      seriesMatchName,
      46,
      2,
    );
    createdForCleanup.push(seriesMatch);
    const [cancelledDate, activeDate] = seriesMatch.occurrences;
    await cancelOccurrenceViaApi(
      request,
      organizerToken,
      seriesMatch.id,
      cancelledDate.occurrenceId,
    );

    await loginViaUi(page, organizerEmail);
    await page.goto("/minhas-partidas?aba=organizadas");
    const passadas = page.getByTestId("my-section-past");
    await expect(
      passadas.getByTestId(
        `my-organized-${cancelledMatch.occurrences[0].occurrenceId}`,
      ),
    ).toBeVisible({ timeout: 15_000 });
    await expect(
      page.getByTestId(
        `my-organized-share-${cancelledMatch.occurrences[0].occurrenceId}`,
      ),
    ).toHaveCount(0);
    await expect(
      passadas.getByTestId(`my-organized-${cancelledDate.occurrenceId}`),
    ).toBeVisible();
    await expect(
      page.getByTestId(`my-organized-share-${cancelledDate.occurrenceId}`),
    ).toHaveCount(0);
    // contraste: a data ativa da mesma série mantém o botão
    await expect(
      page.getByTestId(`my-organized-share-${activeDate.occurrenceId}`),
    ).toBeVisible();
  });
});

test.describe("layout do painel", () => {
  for (const viewport of [
    { name: "390", width: 390, height: 844 },
    { name: "1280", width: 1280, height: 800 },
  ]) {
    test(`${viewport.width}x${viewport.height}: painel sem rolagem horizontal e captura`, async ({
      page,
    }) => {
      expect(uiMatch).not.toBeNull();
      await page.setViewportSize({
        width: viewport.width,
        height: viewport.height,
      });
      await loginViaUi(page, organizerEmail);
      await openOrganizedShare(page, uiMatch!.occurrenceId);
      await expect(page.getByTestId("share-panel-regenerate")).toBeVisible();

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
        path: path.join(SCREENSHOT_DIR, `share-panel-${viewport.name}.png`),
        fullPage: true,
      });
    });
  }
});
