import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E da lista de espera (Tester, spec 0017 Fatia 2,
 * `.plans/0017-match-waitlist-plan.md`): front real -> back real -> banco real
 * (`fecha11_test0008`, dedicado), nada mockado.
 *
 * Cobre:
 * - fluxo completo: partida automática com capacidade 2 (o organizador ocupa
 *   1); jogador A reserva e lota; B vê "Time completo" e entra na espera; C
 *   entra depois (FIFO); o organizador vê a fila (#1 B, #2 C) com "Convidar"
 *   desabilitado; A cancela a vaga; o organizador convida C (o segundo da
 *   fila); C vê "Vaga confirmada" e a partida em Confirmadas; B segue na espera.
 * - sair da fila: B sai ("Você saiu da lista de espera."), aparece em
 *   Canceladas, e o contador de vagas não muda.
 * - partida MANUAL lotada: só "Entrar na lista de espera" (sem "Quero jogar").
 *
 * Cada teste cria seus próprios usuários e partidas. Serial no arquivo.
 * Fuso `America/Sao_Paulo`: as datas exibidas dependem dele.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";
const SP_TIMEZONE = "America/Sao_Paulo";
const CONFIRMED_BANNER = "Você tá dentro! Te vemos na quadra.";
const WAITLIST_BANNER = "Você está na lista de espera";
const JOIN_LABEL = "Entrar na lista de espera";
const FULL_LABEL = "Time completo";
const LEFT_FEEDBACK = "Você saiu da lista de espera.";
const INVITE_FEEDBACK = "Convite feito. A vaga foi confirmada.";
const CANCEL_FEEDBACK =
  "Vaga cancelada. Você pode pedir de novo quando quiser.";
const CANCELLED_REASON = "Cancelada por você";

test.use({ timezoneId: SP_TIMEZONE });
test.describe.configure({ mode: "serial", timeout: 180_000 });

type Player = {
  email: string;
  token: string;
  context: BrowserContext;
  page: Page;
};

function uniqueEmail() {
  return `espera-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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

/**
 * Confirma o e-mail via `POST /api/v1/auth/confirm-email` (mesmo endpoint da
 * tela `/confirmar-email`). Evita a flake `confirmar-email` (`.docs/QA.md`):
 * aqui o alvo é a lista de espera, não a tela de confirmação.
 */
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

async function loginViaUi(page: Page, email: string) {
  await page.goto("/login");
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(PASSWORD);
  await page.getByTestId("login-submit").click();
  await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
}

/**
 * Jogador novo com e-mail verificado, logado pela UI numa página própria
 * (contexto separado, como um usuário real em outro navegador).
 */
async function createPlayer(
  browser: Browser,
  fullName: string,
): Promise<Player> {
  const email = uniqueEmail();
  const context = await browser.newContext();
  const page = await context.newPage();
  await registerViaUi(page, email, fullName);
  await confirmViaApi(context.request, email);
  const token = await loginToken(context.request, email);
  await loginViaUi(page, email);
  openContexts.push(context);
  return { email, token, context, page };
}

async function createMatchViaApi(
  request: APIRequestContext,
  token: string,
  options: {
    name: string;
    approvalMode: "Automatic" | "Manual";
    totalCapacity: number;
    startsAt: string;
  },
): Promise<string> {
  const response = await request.post(`${API_URL}/api/v1/matches`, {
    headers: { Authorization: `Bearer ${token}` },
    data: {
      name: options.name,
      description: `Descrição ${options.name}`,
      sportCategoryId: "Futsal",
      competitionLevelId: "Recreativo",
      minAge: null,
      maxAge: null,
      isFree: false,
      pricePerParticipant: 20,
      approvalMode: options.approvalMode,
      additionalInstructions: null,
      startsAt: options.startsAt,
      endsAt: isoPlusHours(options.startsAt, 2),
      totalCapacity: options.totalCapacity,
      minimumPlayers: 1,
      addressStreet: STREET,
      addressNeighborhood: "Centro",
      addressCity: "São Paulo",
      addressState: "SP",
      addressZipCode: ZIP_DIGITS,
    },
  });
  expect(
    response.status(),
    `criação de "${options.name}" deveria devolver 201`,
  ).toBe(201);
  return ((await response.json()) as { id: string }).id;
}

type MatchDetailsApi = {
  occurrenceId: string;
  confirmedCount: number;
  availableSlots: number;
  myReservationStatus: "Pending" | "Confirmed" | "Waitlisted" | null;
};

async function getDetailsApi(
  request: APIRequestContext,
  token: string,
  matchId: string,
): Promise<MatchDetailsApi> {
  const response = await request.get(`${API_URL}/api/v1/matches/${matchId}`, {
    headers: { Authorization: `Bearer ${token}` },
  });
  expect(response.status(), "GET detalhes deveria devolver 200").toBe(200);
  return (await response.json()) as MatchDetailsApi;
}

async function openMatch(page: Page, matchId: string) {
  await page.goto(`/matches/${matchId}`);
  await expect(page.getByTestId("match-details-name")).toBeVisible({
    timeout: 15_000,
  });
}

/** Card de "Minhas partidas" da partida pelo nome dentro de uma seção. */
function cardIn(page: Page, sectionTestId: string, matchName: string) {
  return page
    .getByTestId(sectionTestId)
    .locator('[data-testid^="my-reservation-"], [data-testid^="my-organized-"]')
    .filter({ hasText: matchName });
}

/** Espera a seção sair do carregamento (itens ou estado vazio). */
async function expectSectionReady(page: Page, sectionTestId: string) {
  const section = page.getByTestId(sectionTestId);
  await expect(section.getByTestId("my-matches-skeleton")).toHaveCount(0, {
    timeout: 15_000,
  });
  await expect(
    section
      .locator(
        '[data-testid$="-empty"], [data-testid^="my-reservation-"], [data-testid^="my-organized-"]',
      )
      .first(),
  ).toBeVisible({ timeout: 15_000 });
}

/** Entra na fila pela tela da partida (botão da espera, banner de confirmação). */
async function joinWaitlistViaUi(player: Player, matchId: string) {
  await openMatch(player.page, matchId);
  await expect(player.page.getByTestId("match-details-reserve")).toHaveText(
    FULL_LABEL,
  );
  await player.page.getByTestId("match-details-join-waitlist").click();
  await expect(
    player.page.getByTestId("match-details-waitlist-banner"),
  ).toContainText(WAITLIST_BANNER, { timeout: 15_000 });
}

/** Reserva vaga pela tela (automático com vaga) e espera a confirmação. */
async function reserveViaUi(player: Player, matchId: string) {
  await openMatch(player.page, matchId);
  await player.page.getByTestId("match-details-reserve").click();
  await expect(
    player.page.getByTestId("match-details-confirmed-banner"),
  ).toContainText(CONFIRMED_BANNER, { timeout: 15_000 });
}

const openContexts: BrowserContext[] = [];

let organizerToken = "";
let organizerContext: BrowserContext;
let organizerPage: Page;
let organizerRequest: APIRequestContext;

test.beforeAll(async ({ browser }) => {
  organizerContext = await browser.newContext();
  openContexts.push(organizerContext);
  organizerPage = await organizerContext.newPage();
  organizerRequest = organizerContext.request;

  const email = uniqueEmail();
  await registerViaUi(organizerPage, email, "Organizador Espera");
  await confirmViaApi(organizerRequest, email);
  organizerToken = await loginToken(organizerRequest, email);
  await loginViaUi(organizerPage, email);
});

test.afterAll(async () => {
  for (const context of openContexts) {
    await context.close();
  }
});

test.describe("lista de espera (spec 0017)", () => {
  test("fluxo completo: lotar, entrar na fila em ordem, organizador vê e convida o segundo", async ({
    browser,
  }) => {
    const stamp = Date.now();
    // Capacidade 2: o organizador ocupa 1; sobra 1 vaga para o jogador A.
    const matchId = await createMatchViaApi(organizerRequest, organizerToken, {
      name: `Espera fluxo ${stamp}`,
      approvalMode: "Automatic",
      totalCapacity: 2,
      startsAt: isoInDays(10, 19),
    });

    const a = await createPlayer(browser, "Ana Lotada");
    const b = await createPlayer(browser, "Bruno Espera");
    const c = await createPlayer(browser, "Carla Espera");

    // A lota a partida.
    await reserveViaUi(a, matchId);

    // B vê "Time completo" desabilitado e entra na fila primeiro; C depois (FIFO).
    await joinWaitlistViaUi(b, matchId);
    await joinWaitlistViaUi(c, matchId);

    // Organizador: fila com posição, "Convidar" desabilitado (sem vaga).
    await openMatch(organizerPage, matchId);
    await organizerPage.getByTestId("organizer-tab-waitlisted").click();
    const rows = organizerPage.locator('[data-testid^="reservation-item-"]');
    await expect(rows).toHaveCount(2, { timeout: 15_000 });
    await expect(rows.nth(0)).toContainText("Bruno E.");
    await expect(rows.nth(1)).toContainText("Carla E.");
    // Sem número de posição na aba (decisão A1 do Advisor): a ordem FIFO é
    // verificada pela ordem das linhas acima (Bruno antes de Carla).
    await expect(
      organizerPage.locator('[data-testid^="reservation-position-"]'),
    ).toHaveCount(0);
    await expect(
      organizerPage.getByRole("button", {
        name: "Convidar Carla E. para a partida",
      }),
    ).toBeDisabled();
    await expect(
      organizerPage.getByTestId("organizer-invite-hint"),
    ).toContainText("Sem vaga livre agora");

    // A cancela a própria vaga: abre uma vaga.
    await openMatch(a.page, matchId);
    await a.page.getByTestId("match-details-cancel-reservation").click();
    await a.page
      .getByTestId("match-details-cancel-reservation-confirm")
      .click();
    await expect(
      a.page.getByTestId("match-details-reserve-feedback"),
    ).toContainText(CANCEL_FEEDBACK, { timeout: 15_000 });
    await expect(a.page.getByTestId("match-details-slots")).toHaveText(
      "1 vagas",
    );

    // Organizador convida C (o segundo da fila; a escolha é livre).
    await openMatch(organizerPage, matchId);
    await organizerPage.getByTestId("organizer-tab-waitlisted").click();
    const inviteC = organizerPage.getByRole("button", {
      name: "Convidar Carla E. para a partida",
    });
    await expect(inviteC).toBeEnabled({ timeout: 15_000 });
    await inviteC.click();
    await expect(
      organizerPage.getByTestId("organizer-panel-feedback"),
    ).toContainText(INVITE_FEEDBACK, { timeout: 15_000 });

    // C vê a vaga confirmada e a partida em Confirmadas (fora da fila).
    await openMatch(c.page, matchId);
    await expect(
      c.page.getByTestId("match-details-confirmed-banner"),
    ).toContainText(CONFIRMED_BANNER);
    await expect(c.page.getByTestId("match-details-reserve")).toHaveText(
      "Vaga confirmada",
    );
    await c.page.goto("/minhas-partidas");
    await expect(
      cardIn(c.page, "my-section-confirmed", `Espera fluxo ${stamp}`),
    ).toBeVisible({
      timeout: 15_000,
    });

    // B continua na espera (não foi convidado).
    await openMatch(b.page, matchId);
    await expect(
      b.page.getByTestId("match-details-waitlist-banner"),
    ).toContainText(WAITLIST_BANNER);
    const apiB = await getDetailsApi(b.context.request, b.token, matchId);
    expect(apiB.myReservationStatus).toBe("Waitlisted");
    // Organizador + A cancelado (saiu) + C confirmado = 2 confirmados.
    expect(apiB.confirmedCount).toBe(2);
  });

  test("sair da lista: some da fila, aparece em Canceladas e o contador de vagas não muda", async ({
    browser,
  }) => {
    const stamp = Date.now();
    const name = `Espera sair ${stamp}`;
    const matchId = await createMatchViaApi(organizerRequest, organizerToken, {
      name,
      approvalMode: "Automatic",
      totalCapacity: 2,
      startsAt: isoInDays(11, 19),
    });
    const a = await createPlayer(browser, "Aline Lotada");
    const b = await createPlayer(browser, "Beto Espera");
    await reserveViaUi(a, matchId);
    await joinWaitlistViaUi(b, matchId);

    await openMatch(b.page, matchId);
    const slotsBefore = await b.page
      .getByTestId("match-details-slots")
      .textContent();
    const before = await getDetailsApi(b.context.request, b.token, matchId);

    await b.page.getByTestId("match-details-leave-waitlist").click();
    await b.page.getByTestId("match-details-leave-waitlist-confirm").click();
    await expect(
      b.page.getByTestId("match-details-reserve-feedback"),
    ).toContainText(LEFT_FEEDBACK, { timeout: 15_000 });
    // Sem a espera, a tela volta a oferecer entrar na fila (partida lotada).
    await expect(
      b.page.getByTestId("match-details-join-waitlist"),
    ).toBeVisible();
    await expect(
      b.page.getByTestId("match-details-waitlist-banner"),
    ).toHaveCount(0);

    // O contador de vagas não muda ao sair.
    await expect(b.page.getByTestId("match-details-slots")).toHaveText(
      slotsBefore ?? "",
    );
    const after = await getDetailsApi(b.context.request, b.token, matchId);
    expect(after.availableSlots).toBe(before.availableSlots);
    expect(after.confirmedCount).toBe(before.confirmedCount);
    expect(after.myReservationStatus).toBeNull();

    // Minhas Participações: em Canceladas, fora de Confirmadas.
    await b.page.goto("/minhas-partidas");
    const card = cardIn(b.page, "my-section-cancelled", name);
    await expect(card).toBeVisible({ timeout: 15_000 });
    await expect(card.getByTestId("my-matches-reason")).toHaveText(
      CANCELLED_REASON,
    );
    await expectSectionReady(b.page, "my-section-confirmed");
    await expect(cardIn(b.page, "my-section-confirmed", name)).toHaveCount(0);
  });

  test("partida manual lotada: só 'Entrar na lista de espera', sem 'Quero jogar'", async ({
    browser,
  }) => {
    // Capacidade 1: o organizador ocupa a única vaga; a partida nasce lotada.
    const matchId = await createMatchViaApi(organizerRequest, organizerToken, {
      name: `Espera manual ${Date.now()}`,
      approvalMode: "Manual",
      totalCapacity: 1,
      startsAt: isoInDays(12, 19),
    });
    const d = await createPlayer(browser, "Diego Manual");

    await openMatch(d.page, matchId);
    await expect(d.page.getByTestId("match-details-slots")).toHaveText(
      "0 vagas",
    );
    await expect(d.page.getByText("Quero jogar")).toHaveCount(0);
    await expect(d.page.getByTestId("match-details-reserve")).toHaveCount(0);
    await expect(d.page.getByTestId("match-details-join-waitlist")).toHaveText(
      JOIN_LABEL,
    );

    await d.page.getByTestId("match-details-join-waitlist").click();
    await expect(
      d.page.getByTestId("match-details-waitlist-banner"),
    ).toContainText(WAITLIST_BANNER, { timeout: 15_000 });
  });
});
