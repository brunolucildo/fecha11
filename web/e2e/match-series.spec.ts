import { randomUUID } from "node:crypto";
import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type Page,
} from "@playwright/test";
import { closeFilters, openFilters } from "./explorar-filters";

/**
 * E2E da série de partidas (Tester, spec 0013 Fatia 3,
 * `.plans/0013-match-recurrence-creation-plan.md`, O4/O5): front real -> back
 * real -> banco real (`fecha11_test0008`, dedicado), nada mockado.
 *
 * Jornada: organizador cria pela UI uma série semanal de 3 datas (aprovação
 * automática, capacidade 10, mínimo 5); a tela de sucesso lista uma data por
 * link `/matches/{id}?occurrenceId=…` e os ids saem dali. A listagem
 * `/explorar` mostra os 3 cards (`match-card-{occurrenceId}`), filtrando pela
 * data de cada ocorrência. O organizador abre a 2ª data, outro usuário solicita
 * vaga só nela e as outras datas não mudam. Recarregar a 2ª mantém
 * `?occurrenceId=` e o estado "confirmado". Anônimo com id de ocorrência
 * inexistente é mandado para o login com o retorno preservado.
 *
 * Fuso: `America/Sao_Paulo` (O4). Datas calculadas no fuso de São Paulo.
 * Serial (`mode: "serial"`) para não estourar os rate limits por IP.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const FRONT_ORIGIN = `http://localhost:${process.env.E2E_WEB_PORT ?? "3000"}`;
const PASSWORD = "Senha@123";
const SP_TIMEZONE = "America/Sao_Paulo";
const CONFIRMED_BANNER = "Você tá dentro! Te vemos na quadra.";
const SERIES_SUCCESS = "Série criada com 3 datas";
const SERIES_DAYS_AHEAD = 30;
const SERIES_HOUR = 19;

test.use({ timezoneId: SP_TIMEZONE });
test.describe.configure({ mode: "serial", timeout: 150_000 });

type VerifiedUser = { email: string };
type OccurrenceApi = {
  occurrenceId: string;
  availableSlots: number;
  confirmedCount: number;
  myReservationStatus: "Pending" | "Confirmed" | null;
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

/** Confirma o e-mail pela API (mesmo endpoint de `/confirmar-email`; ver reservation-request.spec.ts). */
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
  const email = uniqueEmail("serie");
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

async function getOccurrenceApi(
  request: APIRequestContext,
  token: string,
  matchId: string,
  occurrenceId: string,
): Promise<OccurrenceApi> {
  const response = await request.get(
    `${API_URL}/api/v1/matches/${matchId}?occurrenceId=${occurrenceId}`,
    { headers: { Authorization: `Bearer ${token}` } },
  );
  expect(response.status(), "GET detalhes da ocorrência deveria dar 200").toBe(
    200,
  );
  const body = (await response.json()) as {
    occurrenceId: string;
    availableSlots: number;
    confirmedCount: number;
    myReservationStatus: "Pending" | "Confirmed" | null;
  };
  expect(body.occurrenceId).toBe(occurrenceId);
  return {
    occurrenceId: body.occurrenceId,
    availableSlots: body.availableSlots,
    confirmedCount: body.confirmedCount,
    myReservationStatus: body.myReservationStatus,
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

let organizer: VerifiedUser;
let participant: VerifiedUser;
let matchId = "";
let occ1 = "";
let occ2 = "";
let occ3 = "";
let matchName = "";
/** Vagas/confirmados de cada data antes da solicitação do participante. */
const baseline: Record<string, OccurrenceApi> = {};

test.beforeAll(async ({ browser }) => {
  organizer = await createVerifiedUser(browser, "Organizador Série");
  participant = await createVerifiedUser(browser, "Participante Série");
});

test.describe("série de partidas — criação e listagem", () => {
  test("organizador cria série semanal de 3 datas pela UI e vê a tela de sucesso com 3 links", async ({
    page,
  }) => {
    await loginViaUi(page, organizer.email);
    await page.getByTestId("criar-partida-link").click();
    await expect(page).toHaveURL("/partidas/criar", { timeout: 15_000 });

    matchName = `Série E2E ${Date.now()}`;
    await page.getByTestId("criar-partida-name-input").fill(matchName);
    await page
      .getByTestId("criar-partida-sport-category-select")
      .selectOption("Futsal");
    await page
      .getByTestId("criar-partida-competition-level-select")
      .selectOption("Recreativo");
    await page.getByTestId("criar-partida-price-input").fill("20,00");
    await page
      .getByTestId("criar-partida-approval-mode-select")
      .selectOption("Automatic");
    await page
      .getByTestId("criar-partida-start-date-input")
      .fill(
        `${spDateInDays(SERIES_DAYS_AHEAD)}T${SERIES_HOUR}:00`.slice(0, 10),
      );
    await page
      .getByTestId("criar-partida-start-time-input")
      .fill(
        `${spDateInDays(SERIES_DAYS_AHEAD)}T${SERIES_HOUR}:00`.slice(11, 16),
      );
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
      SERIES_SUCCESS,
      { timeout: 15_000 },
    );
    const ids = await occurrenceIdsFromSuccess(page);
    matchId = ids.matchId;
    [occ1, occ2, occ3] = ids.occurrenceIds;
    expect(new Set([occ1, occ2, occ3]).size).toBe(3);
  });

  test("/explorar mostra um card por data da série, cada um com o próprio occurrenceId", async ({
    page,
  }) => {
    await loginViaUi(page, organizer.email);

    const expected = [
      { occurrenceId: occ1, days: SERIES_DAYS_AHEAD },
      { occurrenceId: occ2, days: SERIES_DAYS_AHEAD + 7 },
      { occurrenceId: occ3, days: SERIES_DAYS_AHEAD + 14 },
    ];
    for (const { occurrenceId, days } of expected) {
      await page.goto("/explorar");
      await openFilters(page);
      await page
        .getByTestId("match-filters-starts-on-date")
        .fill(spDateInDays(days));
      await closeFilters(page);
      const card = page.getByTestId(`match-card-${occurrenceId}`);
      await expect(card).toBeVisible({ timeout: 15_000 });
      await expect(card.getByTestId("match-card-name")).toHaveText(matchName);
      await expect(card.locator("a").first()).toHaveAttribute(
        "href",
        `/matches/${matchId}?occurrenceId=${occurrenceId}`,
      );
    }
  });
});

/** Rótulo de vagas do seletor "Datas da partida" (singular com 1 vaga). */
function vagasDoSeletor(slots: number): string {
  return slots === 1 ? "1 vaga" : `${slots} vagas`;
}

test.describe("série de partidas — uma data não mexe nas outras", () => {
  test("organizador abre a 2ª data pelo card e vê o seletor com a data atual marcada", async ({
    page,
  }) => {
    await loginViaUi(page, organizer.email);
    await page.goto("/explorar");
    await openFilters(page);
    await page
      .getByTestId("match-filters-starts-on-date")
      .fill(spDateInDays(SERIES_DAYS_AHEAD + 7));
    await closeFilters(page);
    await page.getByTestId(`match-card-${occ2}`).locator("a").first().click();

    await expect(page).toHaveURL(
      new RegExp(`/matches/${matchId}\\?occurrenceId=${occ2}$`),
      { timeout: 15_000 },
    );
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });
    const picker = page.getByTestId("match-occurrence-picker");
    await expect(picker).toBeVisible();
    await expect(picker).toContainText("Datas da partida");
    await expect(
      page.getByTestId(`match-occurrence-link-${occ2}`),
    ).toHaveAttribute("aria-current", "date");
    await expect(
      page.getByTestId(`match-occurrence-link-${occ1}`),
    ).not.toHaveAttribute("aria-current");
    await expect(
      page.getByTestId(`match-occurrence-link-${occ3}`),
    ).not.toHaveAttribute("aria-current");

    // Snapshot das três datas antes da solicitação do outro usuário.
    const token = await loginToken(page.request, organizer.email);
    for (const occurrenceId of [occ1, occ2, occ3]) {
      baseline[occurrenceId] = await getOccurrenceApi(
        page.request,
        token,
        matchId,
        occurrenceId,
      );
    }
  });

  test("outro usuário solicita vaga só na 2ª data: confirmado nela", async ({
    browser,
  }) => {
    const context = await browser.newContext();
    const page = await context.newPage();
    await loginViaUi(page, participant.email);

    await page.goto(`/matches/${matchId}?occurrenceId=${occ2}`);
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });
    await page.getByTestId("match-details-reserve").click();
    await expect(
      page.getByTestId("match-details-confirmed-banner"),
    ).toContainText(CONFIRMED_BANNER, { timeout: 15_000 });

    const token = await loginToken(context.request, participant.email);
    const second = await getOccurrenceApi(
      context.request,
      token,
      matchId,
      occ2,
    );
    expect(second.myReservationStatus).toBe("Confirmed");
    expect(second.confirmedCount).toBe(baseline[occ2].confirmedCount + 1);
    expect(second.availableSlots).toBe(baseline[occ2].availableSlots - 1);

    await context.close();
  });

  test("as datas 1 e 3 continuam com as mesmas vagas e confirmados", async ({
    page,
  }) => {
    await loginViaUi(page, organizer.email);
    const token = await loginToken(page.request, organizer.email);

    for (const occurrenceId of [occ1, occ3]) {
      const now = await getOccurrenceApi(
        page.request,
        token,
        matchId,
        occurrenceId,
      );
      expect(now.availableSlots).toBe(baseline[occurrenceId].availableSlots);
      expect(now.confirmedCount).toBe(baseline[occurrenceId].confirmedCount);
    }

    // Na tela também: o seletor mostra as vagas de cada data.
    await page.goto(`/matches/${matchId}?occurrenceId=${occ1}`);
    await expect(page.getByTestId("match-details-slots")).toHaveText(
      `${baseline[occ1].availableSlots} vagas`,
      { timeout: 15_000 },
    );
    await expect(
      page.getByTestId(`match-occurrence-link-${occ1}`),
    ).toContainText(vagasDoSeletor(baseline[occ1].availableSlots));
    await expect(
      page.getByTestId(`match-occurrence-link-${occ3}`),
    ).toContainText(vagasDoSeletor(baseline[occ3].availableSlots));
  });

  test("recarregar a 2ª data mantém ?occurrenceId= e o estado confirmado", async ({
    browser,
  }) => {
    const context = await browser.newContext();
    const page = await context.newPage();
    await loginViaUi(page, participant.email);

    await page.goto(`/matches/${matchId}?occurrenceId=${occ2}`);
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });
    await page.reload();

    await expect(page).toHaveURL(new RegExp(`occurrenceId=${occ2}$`), {
      timeout: 15_000,
    });
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });
    await expect(
      page.getByTestId("match-details-cancel-reservation"),
    ).toBeVisible({ timeout: 15_000 });
    // Botão de reservar fica desabilitado com "Vaga confirmada" (como em reservation-request.spec.ts).
    await expect(page.getByTestId("match-details-reserve")).toHaveText(
      "Vaga confirmada",
    );
    await expect(page.getByTestId("match-details-reserve")).toBeDisabled();
    await expect(
      page.getByTestId(`match-occurrence-link-${occ2}`),
    ).toHaveAttribute("aria-current", "date");

    // A 1ª data continua sem reserva para o participante.
    await page.goto(`/matches/${matchId}?occurrenceId=${occ1}`);
    await expect(page.getByTestId("match-details-reserve")).toBeVisible({
      timeout: 15_000,
    });
    await expect(
      page.getByTestId("match-details-cancel-reservation"),
    ).toHaveCount(0);

    await context.close();
  });
});

test.describe("série de partidas — acesso sem sessão e id inexistente", () => {
  test("anônimo com occurrenceId inexistente vai para o login com o retorno preservado, sem dados da partida", async ({
    browser,
  }) => {
    const bogusOccurrence = randomUUID();
    const context = await browser.newContext();
    const page = await context.newPage();
    const target = `/matches/${matchId}?occurrenceId=${bogusOccurrence}`;

    await page.goto(target);
    await expect(page).toHaveURL(
      `${FRONT_ORIGIN}/login?redirect=${encodeURIComponent(target)}`,
      { timeout: 15_000 },
    );
    await expect(page.getByTestId("match-details-name")).toHaveCount(0);

    // O HTML do servidor (bots de preview) tem só os metadados genéricos da marca.
    const head = await (
      await page.request.get(`${FRONT_ORIGIN}${target}`)
    ).text();
    expect(head).not.toContain(matchName);

    await context.close();
  });

  test("logado, occurrenceId inexistente mostra 'Partida não encontrada'", async ({
    page,
  }) => {
    await loginViaUi(page, organizer.email);

    await page.goto(`/matches/${matchId}?occurrenceId=${randomUUID()}`);

    await expect(page.getByTestId("match-details-not-found")).toBeVisible({
      timeout: 15_000,
    });
    await expect(page.getByTestId("match-details-name")).toHaveCount(0);
  });
});
