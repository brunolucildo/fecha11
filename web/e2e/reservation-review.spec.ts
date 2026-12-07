import {
  expect,
  test,
  type Browser,
  type APIRequestContext,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E do ciclo de vida da reserva (Tester, spec 0011 Fatia 3,
 * `.plans/0011-reservation-manual-review-cancellation-plan.md`): front real ->
 * back real -> banco real (`fecha11_test0008`, dedicado), nada mockado.
 *
 * Cobre: organizador aprova e o solicitante vê "Vaga confirmada" e o endereço;
 * organizador rejeita e o solicitante vê o aviso; participante cancela e a vaga
 * volta (availableSlots +1); organizador remove e a vaga volta, e o removido vê
 * o aviso; aprovar com a partida cheia mostra "Time completo".
 *
 * Sequencial (`mode: "serial"`): um cenário depende do anterior (ordem fixa,
 * sem disputa concorrente pela UI). Disputa de duas aprovações simultâneas fica
 * no teste de integração (`ReviewReservationConcurrencyTests`).
 *
 * Nomes de exibição são "Primeiro U." (`DisplayNameFormatter`): cada solicitante
 * tem um primeiro nome próprio para o painel localizar a linha.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";
const ADDRESS_LINE = "Endereço: Rua das Flores, 100, Centro, São Paulo/SP.";
const ZIP_LINE = "CEP 01310100";
const PENDING_BANNER = "O organizador vai confirmar sua vaga.";
const CONFIRMED_BANNER = "Você tá dentro! Te vemos na quadra.";
const CANCEL_FEEDBACK =
  "Vaga cancelada. Você pode pedir de novo quando quiser.";
const REJECTED_NOTICE = "Seu pedido não foi aceito desta vez.";
const REMOVED_NOTICE = "Você foi removido desta partida.";
const APPROVED_FEEDBACK = "Pedido aprovado. A vaga foi confirmada.";
const REJECTED_FEEDBACK = "Pedido rejeitado.";
const REMOVED_FEEDBACK = "Jogador removido. A vaga voltou a ficar livre.";
const FULL_FEEDBACK =
  "Time completo. Não há vaga livre para aprovar esse pedido.";

test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string };

type MatchDetailsApi = {
  occurrenceId: string;
  confirmedCount: number;
  availableSlots: number;
  myReservationStatus: "Pending" | "Confirmed" | null;
  myReservationId: string | null;
  myLastOutcome: "Rejected" | "Removed" | null;
  isOrganizer: boolean;
  address: { street: string; zipCode: string } | null;
};

type Requester = {
  user: VerifiedUser;
  context: BrowserContext;
  page: Page;
};

function uniqueEmail() {
  return `revisao-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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
 * tela `/confirmar-email`). Evita a flake `confirmar-email` ("link inválido",
 * `.docs/QA.md`): aqui o alvo é o ciclo da reserva, não a tela de confirmação.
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

/** Cria usuário com e-mail verificado e devolve o token (sem data de nascimento). */
async function createVerifiedUser(
  browser: Browser,
  fullName: string,
): Promise<{ user: VerifiedUser; context: BrowserContext }> {
  const email = uniqueEmail();
  const context = await browser.newContext();
  const page = await context.newPage();
  await registerViaUi(page, email, fullName);
  await confirmViaApi(context.request, email);
  const token = await loginToken(context.request, email);
  await page.close();
  return { user: { email, token }, context };
}

async function loginViaUi(page: Page, email: string) {
  await page.goto("/login");
  await page.getByTestId("login-email-input").fill(email);
  await page.getByTestId("login-password-input").fill(PASSWORD);
  await page.getByTestId("login-submit").click();
  await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
}

async function createMatchViaApi(
  request: APIRequestContext,
  token: string,
  options: {
    name: string;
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
      approvalMode: "Manual",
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

/** Linha do painel do organizador pelo nome de exibição ("Primeiro U."). */
function panelRow(page: Page, displayName: string) {
  return page
    .locator('[data-testid^="reservation-item-"]')
    .filter({ hasText: displayName });
}

let organizer: VerifiedUser;
let organizerContext: BrowserContext;
let organizerPage: Page;
let mainMatchId = "";
let fullMatchId = "";
const openContexts: BrowserContext[] = [];

/** Solicitante: cria usuário, entra pela UI, pede vaga na partida e fica com a página aberta. */
async function requestSeat(
  browser: Browser,
  matchId: string,
  fullName: string,
): Promise<Requester> {
  const { user, context } = await createVerifiedUser(browser, fullName);
  openContexts.push(context);
  const page = await context.newPage();
  await loginViaUi(page, user.email);
  await openMatch(page, matchId);
  await page.getByTestId("match-details-reserve").click();
  await expect(page.getByTestId("match-details-pending-banner")).toContainText(
    PENDING_BANNER,
    { timeout: 15_000 },
  );
  return { user, context, page };
}

test.beforeAll(async ({ browser }) => {
  const { user, context } = await createVerifiedUser(
    browser,
    "Organizador Revisao",
  );
  organizer = user;
  openContexts.push(context);
  organizerContext = await browser.newContext();
  openContexts.push(organizerContext);
  organizerPage = await organizerContext.newPage();
  await loginViaUi(organizerPage, organizer.email);

  const stamp = Date.now();
  const startsAt = isoInDays(10, 19);
  mainMatchId = await createMatchViaApi(context.request, organizer.token, {
    name: `Revisao manual ${stamp}`,
    totalCapacity: 10,
    startsAt,
  });
  // Capacidade 2: organizador ocupa 1; sobra 1 vaga para a aprovação que lota.
  fullMatchId = await createMatchViaApi(context.request, organizer.token, {
    name: `Revisao lotada ${stamp}`,
    totalCapacity: 2,
    startsAt,
  });
});

test.afterAll(async () => {
  for (const context of openContexts) {
    await context.close();
  }
});

test.describe("ciclo de vida da reserva (organizador x participante)", () => {
  // Estado compartilhado entre os passos seriais.
  let approvedRequester: Requester;

  test("organizador aprova e o solicitante vê 'Vaga confirmada' com o endereço", async ({
    browser,
  }) => {
    approvedRequester = await requestSeat(
      browser,
      mainMatchId,
      "Aprovado Teste",
    );
    openContexts.push(approvedRequester.context);

    await openMatch(organizerPage, mainMatchId);
    const row = panelRow(organizerPage, "Aprovado T.");
    await expect(row).toBeVisible({ timeout: 15_000 });
    await row
      .getByRole("button", { name: "Aprovar pedido de Aprovado T." })
      .click();

    await expect(
      organizerPage.getByTestId("organizer-panel-feedback"),
    ).toContainText(APPROVED_FEEDBACK, { timeout: 15_000 });
    await expect(panelRow(organizerPage, "Aprovado T.")).toHaveCount(0);

    const page = approvedRequester.page;
    await openMatch(page, mainMatchId);
    await expect(
      page.getByTestId("match-details-confirmed-banner"),
    ).toContainText(CONFIRMED_BANNER);
    await expect(page.getByTestId("match-details-reserve")).toHaveText(
      "Vaga confirmada",
    );
    await expect(page.getByTestId("match-details-location")).toContainText(
      ADDRESS_LINE,
    );
    await expect(page.getByTestId("match-details-zipcode")).toHaveText(
      ZIP_LINE,
    );

    const api = await getDetailsApi(
      approvedRequester.context.request,
      approvedRequester.user.token,
      mainMatchId,
    );
    expect(api.myReservationStatus).toBe("Confirmed");
    expect(api.myReservationId).not.toBeNull();
    expect(api.address?.street).toBe(STREET);
    // Organizador (1) + solicitante aprovado (1).
    expect(api.confirmedCount).toBe(2);
    expect(api.availableSlots).toBe(8);
  });

  test("organizador rejeita e o solicitante vê o aviso de pedido não aceito", async ({
    browser,
  }) => {
    const rejected = await requestSeat(browser, mainMatchId, "Rejeitado Teste");
    openContexts.push(rejected.context);

    await openMatch(organizerPage, mainMatchId);
    const row = panelRow(organizerPage, "Rejeitado T.");
    await expect(row).toBeVisible({ timeout: 15_000 });
    await row
      .getByRole("button", { name: "Rejeitar pedido de Rejeitado T." })
      .click();

    await expect(
      organizerPage.getByTestId("organizer-panel-feedback"),
    ).toContainText(REJECTED_FEEDBACK, { timeout: 15_000 });

    await openMatch(rejected.page, mainMatchId);
    await expect(
      rejected.page.getByTestId("match-details-outcome-notice"),
    ).toContainText(REJECTED_NOTICE);
    await expect(rejected.page.getByTestId("match-details-reserve")).toHaveText(
      "Quero jogar",
    );
    await expect(
      rejected.page.getByTestId("match-details-reserve"),
    ).toBeEnabled();
    await expect(
      rejected.page.getByTestId("match-details-pending-banner"),
    ).toHaveCount(0);

    const api = await getDetailsApi(
      rejected.context.request,
      rejected.user.token,
      mainMatchId,
    );
    expect(api.myReservationStatus).toBeNull();
    expect(api.myLastOutcome).toBe("Rejected");
    expect(api.address).toBeNull();
  });

  test("participante cancela a própria vaga e ela reaparece em availableSlots", async () => {
    const page = approvedRequester.page;
    const before = await getDetailsApi(
      approvedRequester.context.request,
      approvedRequester.user.token,
      mainMatchId,
    );
    expect(before.myReservationStatus).toBe("Confirmed");

    await openMatch(page, mainMatchId);
    await page.getByTestId("match-details-cancel-reservation").click();
    await page.getByTestId("match-details-cancel-reservation-confirm").click();

    await expect(
      page.getByTestId("match-details-reserve-feedback"),
    ).toContainText(CANCEL_FEEDBACK, { timeout: 15_000 });
    await expect(page.getByTestId("match-details-reserve")).toHaveText(
      "Quero jogar",
    );
    await expect(page.getByTestId("match-details-slots")).toHaveText(
      `${before.availableSlots + 1} vagas`,
    );

    const after = await getDetailsApi(
      approvedRequester.context.request,
      approvedRequester.user.token,
      mainMatchId,
    );
    expect(after.myReservationStatus).toBeNull();
    expect(after.availableSlots).toBe(before.availableSlots + 1);
    expect(after.confirmedCount).toBe(before.confirmedCount - 1);
    expect(after.address).toBeNull();
  });

  test("organizador remove um confirmado, a vaga volta e o removido vê o aviso", async ({
    browser,
  }) => {
    const removed = await requestSeat(browser, mainMatchId, "Removido Teste");
    openContexts.push(removed.context);

    await openMatch(organizerPage, mainMatchId);
    const pendingRow = panelRow(organizerPage, "Removido T.");
    await expect(pendingRow).toBeVisible({ timeout: 15_000 });
    await pendingRow
      .getByRole("button", { name: "Aprovar pedido de Removido T." })
      .click();
    await expect(
      organizerPage.getByTestId("organizer-panel-feedback"),
    ).toContainText(APPROVED_FEEDBACK, { timeout: 15_000 });

    const beforeRemove = await getDetailsApi(
      organizerContext.request,
      organizer.token,
      mainMatchId,
    );

    await organizerPage.getByTestId("organizer-tab-confirmed").click();
    const confirmedRow = panelRow(organizerPage, "Removido T.");
    await expect(confirmedRow).toBeVisible({ timeout: 15_000 });
    await confirmedRow
      .getByRole("button", { name: "Remover Removido T. da partida" })
      .click();
    await organizerPage.getByTestId(/^reservation-remove-confirm-/).click();

    await expect(
      organizerPage.getByTestId("organizer-panel-feedback"),
    ).toContainText(REMOVED_FEEDBACK, { timeout: 15_000 });
    await expect(panelRow(organizerPage, "Removido T.")).toHaveCount(0);

    const afterRemove = await getDetailsApi(
      organizerContext.request,
      organizer.token,
      mainMatchId,
    );
    expect(afterRemove.availableSlots).toBe(beforeRemove.availableSlots + 1);
    expect(afterRemove.confirmedCount).toBe(beforeRemove.confirmedCount - 1);

    await openMatch(removed.page, mainMatchId);
    await expect(
      removed.page.getByTestId("match-details-outcome-notice"),
    ).toContainText(REMOVED_NOTICE);
    await expect(removed.page.getByTestId("match-details-zipcode")).toHaveCount(
      0,
    );
    const api = await getDetailsApi(
      removed.context.request,
      removed.user.token,
      mainMatchId,
    );
    expect(api.myLastOutcome).toBe("Removed");
    expect(api.address).toBeNull();
  });

  test('aprovar com a partida cheia mostra "Time completo" e mantém o pedido pendente', async ({
    browser,
  }) => {
    const first = await requestSeat(browser, fullMatchId, "Lotado Um");
    openContexts.push(first.context);
    const second = await requestSeat(browser, fullMatchId, "Lotado Dois");
    openContexts.push(second.context);

    await openMatch(organizerPage, fullMatchId);
    await expect(panelRow(organizerPage, "Lotado U.")).toBeVisible({
      timeout: 15_000,
    });
    await panelRow(organizerPage, "Lotado U.")
      .getByRole("button", { name: "Aprovar pedido de Lotado U." })
      .click();
    await expect(
      organizerPage.getByTestId("organizer-panel-feedback"),
    ).toContainText(APPROVED_FEEDBACK, { timeout: 15_000 });

    // Agora a partida está cheia: a segunda aprovação não cabe.
    await expect(panelRow(organizerPage, "Lotado D.")).toBeVisible({
      timeout: 15_000,
    });
    await panelRow(organizerPage, "Lotado D.")
      .getByRole("button", { name: "Aprovar pedido de Lotado D." })
      .click();
    await expect(
      organizerPage.getByTestId("organizer-panel-feedback"),
    ).toContainText(FULL_FEEDBACK, { timeout: 15_000 });

    // O pedido continua pendente (não foi aprovado nem removido).
    await expect(panelRow(organizerPage, "Lotado D.")).toBeVisible();

    const api = await getDetailsApi(
      organizerContext.request,
      organizer.token,
      fullMatchId,
    );
    expect(api.availableSlots).toBe(0);
    expect(api.confirmedCount).toBe(2);

    await openMatch(second.page, fullMatchId);
    await expect(
      second.page.getByTestId("match-details-pending-banner"),
    ).toContainText(PENDING_BANNER);
  });
});
