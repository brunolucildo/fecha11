import { randomUUID } from "node:crypto";
import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type Page,
} from "@playwright/test";

/**
 * E2E da edição e do cancelamento por data ou por série (Tester, spec 0014
 * Fatia 3, `.plans/0014-match-occurrence-independent-editing-plan.md`, A12):
 * front real -> back real -> banco real (`fecha11_test0008`, dedicado), nada
 * mockado.
 *
 * Cada teste cria a própria série semanal de 3 datas pela UI (aprovação
 * automática, capacidade 10, mínimo 5), com e-mails e partida próprios. Os
 * testes rodam em série (`mode: "serial"`) só para não estourar os rate limits
 * por IP; não dependem uns dos outros.
 *
 * Jornada:
 * - (0) criação pela UI (3 datas, mesma partida, 3 ocorrências na API);
 * - (i) edita só a 2ª data pela aba "Esta data": a 1ª e a 3ª não mudam;
 * - (ii) edita a série toda pela aba "Toda a série": resumo do dry-run, confirma,
 *   as 3 datas mudam (descrição e capacidade);
 * - (iii) série mista: outros dois jogadores confirmam a 3ª data (automática);
 *   trocar preço/nome dá `match-frozen` listando a 3ª e nada muda; trocar só a
 *   capacidade (e o mínimo) para 1 deixa a 3ª de fora com o motivo;
 * - (iv) cancela só a 2ª data: as outras seguem reserváveis e a cancelada mostra
 *   "Esta data foi cancelada" e "Data cancelada" no botão;
 * - (v) cancela a série inteira pelo resumo do dry-run: a partida fica cancelada.
 *
 * Fuso: `America/Sao_Paulo`. Datas calculadas no fuso de São Paulo.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const FRONT_ORIGIN = `http://localhost:${process.env.E2E_WEB_PORT ?? "3000"}`;
const PASSWORD = "Senha@123";
const SP_TIMEZONE = "America/Sao_Paulo";
const SERIES_DAYS_AHEAD = 30;
const SERIES_HOUR = 19;
const STREET = "Rua das Flores, 100";
const CONFIRMED_BANNER = "Você tá dentro! Te vemos na quadra.";
const ORIGINAL_CAPACITY = "10";
const ORIGINAL_MINIMUM = "5";
const ORIGINAL_PRICE = "20,00";

test.use({ timezoneId: SP_TIMEZONE });
test.describe.configure({ mode: "serial", timeout: 240_000 });

type VerifiedUser = { email: string };

/** Campos de uma data, lidos de `GET /api/v1/matches/{id}?occurrenceId=`. */
type OccurrenceSnapshot = {
  occurrenceId: string;
  name: string;
  description: string | null;
  pricePerParticipant: number | null;
  startsAt: string;
  totalCapacity: number;
  minimumPlayers: number;
  confirmedCount: number;
  occurrenceStatus: string;
  availableSlots: number;
};

type Series = {
  matchId: string;
  matchName: string;
  occ1: string;
  occ2: string;
  occ3: string;
};

function uniqueEmail(prefix: string) {
  return `${prefix}-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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

/** Confirma o e-mail pela API (mesmo endpoint de `/confirmar-email`; ver match-series.spec.ts). */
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
  fullName: string,
): Promise<VerifiedUser> {
  const email = uniqueEmail("edicao");
  const context = await browser.newContext();
  const page = await context.newPage();
  await registerViaUi(page, email, fullName);
  await confirmViaApi(context.request, email);
  await context.close();
  return { email };
}

async function loginViaUi(page: Page, email: string) {
  await page.goto("/login");
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(PASSWORD);
  await page.getByTestId("login-submit").click();
  await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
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

/** Snapshot de uma data pela API (detalhes do organizador/participante). */
async function snapshot(
  request: APIRequestContext,
  token: string,
  matchId: string,
  occurrenceId: string,
): Promise<OccurrenceSnapshot> {
  const response = await request.get(
    `${API_URL}/api/v1/matches/${matchId}?occurrenceId=${occurrenceId}`,
    { headers: { Authorization: `Bearer ${token}` } },
  );
  expect(response.status(), "GET detalhes da data deveria dar 200").toBe(200);
  const body = (await response.json()) as {
    occurrenceId: string;
    name: string;
    description: string | null;
    pricePerParticipant: number | null;
    startsAt: string;
    totalCapacity: number;
    minimumPlayers: number;
    confirmedCount: number;
    occurrenceStatus: string;
    availableSlots: number;
  };
  expect(body.occurrenceId).toBe(occurrenceId);
  return {
    occurrenceId: body.occurrenceId,
    name: body.name,
    description: body.description,
    pricePerParticipant: body.pricePerParticipant,
    startsAt: body.startsAt,
    totalCapacity: body.totalCapacity,
    minimumPlayers: body.minimumPlayers,
    confirmedCount: body.confirmedCount,
    occurrenceStatus: body.occurrenceStatus,
    availableSlots: body.availableSlots,
  };
}

/** Ids das ocorrências da tela de sucesso, lidos dos links `?occurrenceId=`. */
async function occurrenceIdsFromSuccess(page: Page) {
  const links = page.locator(
    '[data-testid="criar-partida-success-occurrences"] a',
  );
  await expect(links).toHaveCount(3);
  const hrefs = await links.evaluateAll((elements) =>
    elements.map((element) => element.getAttribute("href") ?? ""),
  );
  const matchIds = new Set<string>();
  const occurrenceIds: string[] = [];
  for (const href of hrefs) {
    const url = new URL(href, FRONT_ORIGIN);
    const [, , matchId] = url.pathname.split("/");
    matchIds.add(matchId);
    const occurrenceId = url.searchParams.get("occurrenceId");
    expect(occurrenceId, `link ${href} sem occurrenceId`).toBeTruthy();
    occurrenceIds.push(occurrenceId!);
  }
  expect(matchIds.size, "os 3 links deveriam ser da mesma partida").toBe(1);
  return { matchId: [...matchIds][0], occurrenceIds };
}

/** Cria, pela UI, uma série semanal de 3 datas com nome único (organizador já logado). */
async function createSeriesViaUi(page: Page): Promise<Series> {
  await loginViaUi(page, organizer.email);
  await page.getByTestId("criar-partida-link").click();
  await expect(page).toHaveURL("/partidas/criar", { timeout: 15_000 });

  const matchName = `Edição E2E ${randomUUID().slice(0, 8)}`;
  const day = spDateInDays(SERIES_DAYS_AHEAD);
  await page.getByTestId("criar-partida-name-input").fill(matchName);
  await page
    .getByTestId("criar-partida-sport-category-select")
    .selectOption("Futsal");
  await page
    .getByTestId("criar-partida-competition-level-select")
    .selectOption("Recreativo");
  await page.getByTestId("criar-partida-price-input").fill(ORIGINAL_PRICE);
  await page
    .getByTestId("criar-partida-approval-mode-select")
    .selectOption("Automatic");
  await page
    .getByTestId("criar-partida-start-date-input")
    .fill(`${day}T${SERIES_HOUR}:00`.slice(0, 10));
  await page
    .getByTestId("criar-partida-start-time-input")
    .fill(`${day}T${SERIES_HOUR}:00`.slice(11, 16));
  await page.getByTestId("criar-partida-duration-select").selectOption("60");
  await page
    .getByTestId("criar-partida-total-capacity-input")
    .fill(ORIGINAL_CAPACITY);
  await page
    .getByTestId("criar-partida-minimum-players-input")
    .fill(ORIGINAL_MINIMUM);
  await page.getByTestId("criar-partida-address-street-input").fill(STREET);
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
  await page
    .getByTestId("criar-partida-recurrence-type")
    .selectOption("Weekly");
  await page
    .getByTestId("criar-partida-recurrence-limit-kind")
    .selectOption("count");
  await page.getByTestId("criar-partida-recurrence-count").fill("3");
  await expect(
    page.getByTestId("criar-partida-recurrence-preview"),
  ).toContainText("3 datas");

  await page.getByTestId("criar-partida-submit").click();
  await expect(page.getByTestId("criar-partida-success")).toContainText(
    "Série criada com 3 datas",
    { timeout: 15_000 },
  );
  const ids = await occurrenceIdsFromSuccess(page);
  const [occ1, occ2, occ3] = ids.occurrenceIds;
  return { matchId: ids.matchId, matchName, occ1, occ2, occ3 };
}

/** Participante reserva uma data pela UI (aprovação automática: confirma na hora). */
async function reserveViaUi(
  browser: Browser,
  email: string,
  series: Series,
  occurrenceId: string,
) {
  const context = await browser.newContext();
  const page = await context.newPage();
  await loginViaUi(page, email);
  await page.goto(`/matches/${series.matchId}?occurrenceId=${occurrenceId}`);
  await expect(page.getByTestId("match-details-name")).toBeVisible({
    timeout: 15_000,
  });
  await page.getByTestId("match-details-reserve").click();
  await expect(
    page.getByTestId("match-details-confirmed-banner"),
  ).toContainText(CONFIRMED_BANNER, { timeout: 15_000 });
  await context.close();
}

let organizer: VerifiedUser;
let participantA: VerifiedUser;
let participantB: VerifiedUser;

test.beforeAll(async ({ browser }) => {
  organizer = await createVerifiedUser(browser, "Organizador Edição");
  participantA = await createVerifiedUser(browser, "Participante A Edição");
  participantB = await createVerifiedUser(browser, "Participante B Edição");
});

test.describe("edição por data e por série — criação", () => {
  test("organizador cria série semanal de 3 datas pela UI e a API vê 3 datas da mesma partida", async ({
    page,
    request,
  }) => {
    const series = await createSeriesViaUi(page);
    const token = await loginToken(request, organizer.email);

    for (const occurrenceId of [series.occ1, series.occ2, series.occ3]) {
      const data = await snapshot(request, token, series.matchId, occurrenceId);
      expect(data.name).toBe(series.matchName);
      expect(data.totalCapacity).toBe(Number(ORIGINAL_CAPACITY));
      expect(data.minimumPlayers).toBe(Number(ORIGINAL_MINIMUM));
      expect(data.occurrenceStatus).toBe("Active");
    }
  });
});

test.describe("edição por data e por série — jornada", () => {
  test("(i) edita só a 2ª data: a 1ª e a 3ª não mudam em nenhum campo", async ({
    page,
    request,
  }) => {
    const series = await createSeriesViaUi(page);
    const token = await loginToken(request, organizer.email);
    const before1 = await snapshot(request, token, series.matchId, series.occ1);
    const before2 = await snapshot(request, token, series.matchId, series.occ2);
    const before3 = await snapshot(request, token, series.matchId, series.occ3);

    // Caminho da UI: detalhe da 2ª data -> "Editar" -> aba "Esta data".
    await page.goto(`/matches/${series.matchId}?occurrenceId=${series.occ2}`);
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });
    await page.getByTestId("organizer-edit-link").click();
    await expect(page).toHaveURL(
      new RegExp(
        `/matches/${series.matchId}/editar\\?occurrenceId=${series.occ2}$`,
      ),
      { timeout: 15_000 },
    );
    await expect(
      page.getByTestId("editar-partida-tab-occurrence"),
    ).toHaveAttribute("aria-selected", "true");

    await page.getByTestId("editar-partida-total-capacity-input").fill("8");
    await page.getByTestId("editar-partida-submit").click();
    await expect(page.getByTestId("editar-partida-success")).toContainText(
      "Pronto! Data atualizada.",
      { timeout: 15_000 },
    );

    const after1 = await snapshot(request, token, series.matchId, series.occ1);
    const after2 = await snapshot(request, token, series.matchId, series.occ2);
    const after3 = await snapshot(request, token, series.matchId, series.occ3);

    expect(after2.totalCapacity).toBe(8);
    expect(after2.minimumPlayers).toBe(before2.minimumPlayers);
    expect(after2.startsAt).toBe(before2.startsAt);
    expect(after1).toEqual(before1);
    expect(after3).toEqual(before3);
  });

  test("(i-b) edita a duração de uma data: o término no detalhe reflete a nova duração", async ({
    page,
  }) => {
    const series = await createSeriesViaUi(page);

    await page.goto(
      `/matches/${series.matchId}/editar?occurrenceId=${series.occ2}`,
    );
    await expect(
      page.getByTestId("editar-partida-tab-occurrence"),
    ).toHaveAttribute("aria-selected", "true", { timeout: 15_000 });

    // Criada às 19:00 com 1:00 de duração.
    await expect(
      page.getByTestId("editar-partida-start-date-input"),
    ).toHaveValue(spDateInDays(SERIES_DAYS_AHEAD + 7));
    await expect(
      page.getByTestId("editar-partida-occurrence-start-time-input"),
    ).toHaveValue(`${SERIES_HOUR}:00`);
    await expect(
      page.getByTestId("editar-partida-occurrence-duration-select"),
    ).toHaveValue("60");
    await expect(page.getByTestId("editar-partida-end-time")).toContainText(
      "Termina às 20:00",
    );

    await page
      .getByTestId("editar-partida-occurrence-duration-select")
      .selectOption("120");
    await expect(page.getByTestId("editar-partida-end-time")).toContainText(
      "Termina às 21:00",
    );
    await page.getByTestId("editar-partida-submit").click();
    await expect(page.getByTestId("editar-partida-success")).toContainText(
      "Pronto! Data atualizada.",
      { timeout: 15_000 },
    );

    await page.goto(`/matches/${series.matchId}?occurrenceId=${series.occ2}`);
    await expect(page.getByTestId("match-details-endtime")).toHaveText(
      "–21:00",
      { timeout: 15_000 },
    );
    // A 1ª data segue com 1:00.
    await page.goto(`/matches/${series.matchId}?occurrenceId=${series.occ1}`);
    await expect(page.getByTestId("match-details-endtime")).toHaveText(
      "–20:00",
      { timeout: 15_000 },
    );
  });

  test("(ii) edita a série toda: resumo do dry-run, confirma e as 3 datas mudam", async ({
    page,
    request,
  }) => {
    const series = await createSeriesViaUi(page);
    const token = await loginToken(request, organizer.email);

    await page.goto(`/matches/${series.matchId}/editar?aba=serie`);
    await expect(page.getByTestId("editar-partida-tab-series")).toHaveAttribute(
      "aria-selected",
      "true",
      { timeout: 15_000 },
    );

    await page
      .getByTestId("editar-partida-description-textarea")
      .fill("Descrição E2E da série");
    await page.getByTestId("editar-partida-total-capacity-input").fill("8");
    await page.getByTestId("editar-partida-submit").click();

    const summary = page.getByTestId("editar-partida-series-dryrun-summary");
    await expect(summary).toContainText(
      "3 datas serão atualizadas; 0 ficam de fora.",
      { timeout: 15_000 },
    );
    // Nada aplicado ainda.
    expect(
      (await snapshot(request, token, series.matchId, series.occ1))
        .totalCapacity,
    ).toBe(Number(ORIGINAL_CAPACITY));

    await page.getByTestId("editar-partida-series-confirm").click();
    await expect(
      page.getByTestId("editar-partida-series-result"),
    ).toContainText("Pronto! 3 datas atualizadas; 0 ficaram de fora.", {
      timeout: 15_000,
    });

    for (const occurrenceId of [series.occ1, series.occ2, series.occ3]) {
      const data = await snapshot(request, token, series.matchId, occurrenceId);
      expect(data.description).toBe("Descrição E2E da série");
      expect(data.totalCapacity).toBe(8);
      expect(data.name).toBe(series.matchName);
    }
  });

  test("(iii) série mista: campo congelado vira match-frozen sem mudar nada; capacidade abaixo dos confirmados deixa a 3ª de fora", async ({
    page,
    request,
    browser,
  }) => {
    const series = await createSeriesViaUi(page);
    const token = await loginToken(request, organizer.email);

    // Dois jogadores confirmam a 3ª data (aprovação automática), além do organizador.
    await reserveViaUi(browser, participantA.email, series, series.occ3);
    await reserveViaUi(browser, participantB.email, series, series.occ3);
    const frozenBefore = await snapshot(
      request,
      token,
      series.matchId,
      series.occ3,
    );
    // O organizador ocupa a vaga na criação (ConfirmedCount nasce 1): 3 = organizador + 2.
    expect(frozenBefore.confirmedCount).toBe(3);

    // Trocar nome e preço da série com jogadores na 3ª -> match-frozen.
    await page.goto(`/matches/${series.matchId}/editar?aba=serie`);
    await expect(page.getByTestId("editar-partida-series-form")).toBeVisible({
      timeout: 15_000,
    });
    await page
      .getByTestId("editar-partida-name-input")
      .fill("Nome novo bloqueado");
    await page.getByTestId("editar-partida-price-input").fill("25,00");
    await page.getByTestId("editar-partida-submit").click();

    const frozen = page.getByTestId("editar-partida-frozen-error");
    await expect(frozen).toContainText("Há jogadores confirmados em 1 data", {
      timeout: 15_000,
    });
    await expect(
      page.getByTestId(`editar-partida-frozen-date-${series.occ3}`),
    ).toBeVisible();
    await expect(
      page.getByTestId("editar-partida-frozen-dates").locator("li"),
    ).toHaveCount(1);
    // Nada foi aplicado: nome e preço continuam os de antes em todas as datas.
    for (const occurrenceId of [series.occ1, series.occ2, series.occ3]) {
      const data = await snapshot(request, token, series.matchId, occurrenceId);
      expect(data.name).toBe(series.matchName);
      expect(data.pricePerParticipant).toBe(20);
    }

    // Recarrega (volta ao valor original) e muda só capacidade e mínimo para 1:
    // as datas 1 e 2 (sem jogadores) mudam; a 3ª fica de fora com o motivo.
    await page.goto(`/matches/${series.matchId}/editar?aba=serie`);
    await expect(page.getByTestId("editar-partida-series-form")).toBeVisible({
      timeout: 15_000,
    });
    await page.getByTestId("editar-partida-total-capacity-input").fill("1");
    await page.getByTestId("editar-partida-minimum-players-input").fill("1");
    await page.getByTestId("editar-partida-submit").click();

    await expect(
      page.getByTestId("editar-partida-series-dryrun-summary"),
    ).toContainText("2 datas serão atualizadas; 1 fica de fora.", {
      timeout: 15_000,
    });
    await page.getByTestId("editar-partida-series-confirm").click();

    const result = page.getByTestId("editar-partida-series-result");
    await expect(result).toContainText(
      "Pronto! 2 datas atualizadas; 1 ficou de fora.",
      { timeout: 15_000 },
    );
    const leftOut = page.getByTestId(
      `editar-partida-series-left-out-${series.occ3}`,
    );
    await expect(leftOut).toContainText(
      "capacidade não mudou: capacidade menor que os confirmados.",
    );

    const after1 = await snapshot(request, token, series.matchId, series.occ1);
    const after2 = await snapshot(request, token, series.matchId, series.occ2);
    const after3 = await snapshot(request, token, series.matchId, series.occ3);
    expect(after1.totalCapacity).toBe(1);
    expect(after2.totalCapacity).toBe(1);
    expect(after3.totalCapacity).toBe(Number(ORIGINAL_CAPACITY));
    expect(after3.confirmedCount).toBe(3);
    expect(after3.name).toBe(series.matchName);
  });

  test("(iv) cancela só a 2ª data: as outras seguem reserváveis; a cancelada mostra 'Data cancelada'", async ({
    page,
    request,
    browser,
  }) => {
    const series = await createSeriesViaUi(page);
    const token = await loginToken(request, organizer.email);

    await page.goto(`/matches/${series.matchId}?occurrenceId=${series.occ2}`);
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });
    await page.getByTestId("organizer-cancel-button").click();
    // Escopo padrão com várias datas: "Só esta data".
    await expect(
      page.getByTestId("organizer-cancel-scope-occurrence"),
    ).toBeChecked();
    await page.getByTestId("organizer-cancel-confirm").click();

    await expect(
      page.getByTestId("match-details-occurrence-cancelled"),
    ).toContainText("Esta data foi cancelada.", { timeout: 15_000 });
    // O organizador tem a vaga confirmada na data (P-6: cancelar não mexe em
    // reservas). Pelo plano A10, "Data cancelada" tem prioridade sobre "Vaga
    // confirmada" no rótulo do botão: o organizador vê o rótulo exato e o
    // botão desabilitado, e o banner de vaga confirmada continua na tela.
    const organizerReserve = page.getByTestId("match-details-reserve");
    await expect(organizerReserve).toHaveText("Data cancelada");
    await expect(organizerReserve).toBeDisabled();
    await expect(
      page.getByTestId("match-details-confirmed-banner"),
    ).toContainText(CONFIRMED_BANNER);
    await expect(page.getByTestId("organizer-actions")).toHaveCount(0);

    const cancelled = await snapshot(
      request,
      token,
      series.matchId,
      series.occ2,
    );
    expect(cancelled.occurrenceStatus).toBe("Cancelled");
    const first = await snapshot(request, token, series.matchId, series.occ1);
    const third = await snapshot(request, token, series.matchId, series.occ3);
    expect(first.occurrenceStatus).toBe("Active");
    expect(third.occurrenceStatus).toBe("Active");

    // Outro jogador vê as datas 1 e 3 reserváveis e a 2 encerrada.
    const context = await browser.newContext();
    const viewer = await context.newPage();
    await loginViaUi(viewer, participantA.email);
    await viewer.goto(`/matches/${series.matchId}?occurrenceId=${series.occ1}`);
    await expect(viewer.getByTestId("match-details-reserve")).toHaveText(
      "Quero jogar",
      { timeout: 15_000 },
    );
    await expect(viewer.getByTestId("match-details-reserve")).toBeEnabled();
    await viewer.goto(`/matches/${series.matchId}?occurrenceId=${series.occ3}`);
    await expect(viewer.getByTestId("match-details-reserve")).toHaveText(
      "Quero jogar",
      { timeout: 15_000 },
    );
    await viewer.goto(`/matches/${series.matchId}?occurrenceId=${series.occ2}`);
    await expect(
      viewer.getByTestId("match-details-occurrence-cancelled"),
    ).toBeVisible({ timeout: 15_000 });
    await expect(viewer.getByTestId("match-details-reserve")).toHaveText(
      "Data cancelada",
    );
    await context.close();
  });

  test("(v) cancela a série inteira pelo resumo do dry-run: a partida fica cancelada", async ({
    page,
    request,
  }) => {
    const series = await createSeriesViaUi(page);
    const token = await loginToken(request, organizer.email);

    await page.goto(`/matches/${series.matchId}?occurrenceId=${series.occ1}`);
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });
    await page.getByTestId("organizer-cancel-button").click();
    await page.getByTestId("organizer-cancel-scope-series").click();

    await expect(page.getByTestId("organizer-cancel-summary")).toContainText(
      "3 datas futuras serão canceladas; datas já realizadas não mudam.",
      { timeout: 15_000 },
    );
    await page.getByTestId("organizer-cancel-confirm").click();

    await expect(page.getByTestId("match-details-cancelled")).toContainText(
      "Esta partida foi cancelada",
      { timeout: 15_000 },
    );

    for (const occurrenceId of [series.occ1, series.occ2, series.occ3]) {
      const response = await request.get(
        `${API_URL}/api/v1/matches/${series.matchId}?occurrenceId=${occurrenceId}`,
        { headers: { Authorization: `Bearer ${token}` } },
      );
      expect(response.status(), "partida cancelada devolve 410").toBe(410);
    }
  });
});
