import {
  expect,
  test,
  type Browser,
  type APIRequestContext,
  type Page,
} from "@playwright/test";

/**
 * E2E do pedido de vaga (Tester, spec 0010 Fatia 2,
 * `.plans/0010-reservation-request-auto-approval-capacity-plan.md`): front
 * real -> back real -> banco real (`fecha11_test0008`, dedicado), nada mockado.
 *
 * Cobre: automático com vaga (confirma, faixa, rua/CEP); manual (pendente,
 * sem endereço completo); lotada automática ("Time completo", desabilitado);
 * fora da faixa de idade (422 com a faixa); sem data de nascimento com faixa
 * (422 com link para /perfil/dados); DOIS usuários em contextos de browser separados
 * disputando a última vaga (exatamente um confirmado; o outro vê o aviso de
 * time completo; conferido pela API e, depois, no banco).
 *
 * Partidas e usuários criados via API/UI com nomes únicos. Serial
 * (`mode: "serial"`) para não estourar os rate limits por IP.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";
const ADDRESS_LINE = "Endereço: Rua das Flores, 100, Centro, São Paulo/SP.";
const ZIP_LINE = "CEP 01310100";
const APPROX_LINE = "Local aproximado: Centro, São Paulo/SP.";
const TIME_FULL_FEEDBACK =
  "Time completo. A última vaga acabou de ser fechada.";
const AGE_FEEDBACK =
  "Essa partida é para jogadores de 18–45 anos. Você está fora da faixa.";
const BIRTH_FEEDBACK =
  "Informe sua data de nascimento no perfil para pedir vaga.";
const PENDING_BANNER = "O organizador vai confirmar sua vaga.";
const CONFIRMED_BANNER = "Você tá dentro! Te vemos na quadra.";

test.describe.configure({ mode: "serial", timeout: 120_000 });

type VerifiedUser = { email: string; token: string };

type MatchDetailsApi = {
  confirmedCount: number;
  availableSlots: number;
  myReservationStatus: "Pending" | "Confirmed" | null;
  address: { street: string; zipCode: string } | null;
};

function uniqueEmail() {
  return `reserva-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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

async function setBirthDate(
  request: APIRequestContext,
  token: string,
  birthDate: string,
) {
  const response = await request.put(`${API_URL}/api/v1/me/profile`, {
    headers: { Authorization: `Bearer ${token}` },
    data: {
      birthDate,
      phone: null,
      addressStreet: null,
      addressCity: null,
      addressState: null,
      addressZipCode: null,
    },
  });
  expect(response.status(), "PUT /me/profile deveria devolver 200").toBe(200);
}

/**
 * Confirma o e-mail chamando `POST /api/v1/auth/confirm-email` direto (mesmo
 * endpoint que `/confirmar-email` usa, com o `userId`/`token` do link de
 * `dev/last-email`). Motivo: a tela `/confirmar-email` em `next dev` (StrictMode)
 * dispara a confirmação duas vezes e a 2ª pode receber "link inválido" — flake
 * conhecido em `.docs/QA.md` ("Dívidas de QA"). Aqui o alvo é o pedido de vaga,
 * não a tela de confirmação, que já é coberta por `register.spec.ts`.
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

/** Cria usuário com e-mail verificado; `birthDate` null = sem data de nascimento. */
async function createVerifiedUser(
  browser: Browser,
  fullName: string,
  birthDate: string | null,
): Promise<VerifiedUser> {
  const email = uniqueEmail();
  const context = await browser.newContext();
  const page = await context.newPage();
  await registerViaUi(page, email, fullName);
  await confirmViaApi(context.request, email);
  const token = await loginToken(context.request, email);
  if (birthDate !== null) {
    await setBirthDate(context.request, token, birthDate);
  }
  await context.close();
  return { email, token };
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
    approvalMode: "Automatic" | "Manual";
    totalCapacity: number;
    minAge: number | null;
    maxAge: number | null;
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
      minAge: options.minAge,
      maxAge: options.maxAge,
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

function reserveButton(page: Page) {
  return page.getByTestId("match-details-reserve");
}

function feedback(page: Page) {
  return page.getByTestId("match-details-reserve-feedback");
}

let organizer: VerifiedUser;
let autoMatchId = "";
let manualMatchId = "";
let lotadaMatchId = "";
let raceMatchId = "";

test.beforeAll(async ({ browser }) => {
  const context = await browser.newContext();
  const page = await context.newPage();
  const email = uniqueEmail();
  await registerViaUi(page, email, "Organizador Reserva");
  await confirmViaLastEmail(page, email);
  const token = await loginToken(context.request, email);
  organizer = { email, token };

  const stamp = Date.now();
  const startsAt = isoInDays(10, 19);
  autoMatchId = await createMatchViaApi(context.request, token, {
    name: `Reserva automática ${stamp}`,
    approvalMode: "Automatic",
    totalCapacity: 10,
    minAge: 18,
    maxAge: 45,
    startsAt,
  });
  manualMatchId = await createMatchViaApi(context.request, token, {
    name: `Reserva manual ${stamp}`,
    approvalMode: "Manual",
    totalCapacity: 10,
    minAge: 18,
    maxAge: 45,
    startsAt,
  });
  // Capacidade 1: o organizador ocupa a única vaga (nasce lotada).
  lotadaMatchId = await createMatchViaApi(context.request, token, {
    name: `Reserva lotada ${stamp}`,
    approvalMode: "Automatic",
    totalCapacity: 1,
    minAge: null,
    maxAge: null,
    startsAt,
  });
  // Capacidade 2: organizador + 1 vaga, para a disputa.
  raceMatchId = await createMatchViaApi(context.request, token, {
    name: `Reserva disputa ${stamp}`,
    approvalMode: "Automatic",
    totalCapacity: 2,
    minAge: null,
    maxAge: null,
    startsAt,
  });

  await context.close();
});

test.describe("pedido de vaga — caminho feliz", () => {
  test("automático com vaga: confirma, mostra a faixa e o endereço completo com rua e CEP", async ({
    browser,
  }) => {
    const user = await createVerifiedUser(
      browser,
      "Jogador Automatico",
      "1995-05-10",
    );
    const context = await browser.newContext();
    const page = await context.newPage();
    await loginViaUi(page, user.email);
    await openMatch(page, autoMatchId);

    await expect(reserveButton(page)).toHaveText("Quero jogar");
    await expect(reserveButton(page)).toBeEnabled();

    await reserveButton(page).click();

    await expect(
      page.getByTestId("match-details-confirmed-banner"),
    ).toContainText(CONFIRMED_BANNER, { timeout: 15_000 });
    await expect(reserveButton(page)).toHaveText("Vaga confirmada");
    await expect(reserveButton(page)).toBeDisabled();
    await expect(page.getByTestId("match-details-location")).toContainText(
      ADDRESS_LINE,
    );
    await expect(page.getByTestId("match-details-zipcode")).toHaveText(
      ZIP_LINE,
    );
    await expect(feedback(page)).toHaveText("");

    const api = await getDetailsApi(context.request, user.token, autoMatchId);
    expect(api.myReservationStatus).toBe("Confirmed");
    expect(api.address?.street).toBe(STREET);
    await expect(page.getByTestId("match-details-confirmed-count")).toHaveText(
      `${api.confirmedCount} de 10 confirmados`,
    );

    await context.close();
  });

  test("manual: vira pendente, mostra a faixa de pedido e não mostra o endereço completo", async ({
    browser,
  }) => {
    const user = await createVerifiedUser(
      browser,
      "Jogador Manual",
      "1995-05-10",
    );
    const context = await browser.newContext();
    const page = await context.newPage();
    await loginViaUi(page, user.email);
    await openMatch(page, manualMatchId);

    await reserveButton(page).click();

    await expect(
      page.getByTestId("match-details-pending-banner"),
    ).toContainText(PENDING_BANNER, { timeout: 15_000 });
    await expect(reserveButton(page)).toHaveText("Aguardando o organizador");
    await expect(reserveButton(page)).toBeDisabled();
    await expect(page.getByTestId("match-details-location")).toContainText(
      APPROX_LINE,
    );
    await expect(page.getByTestId("match-details-zipcode")).toHaveCount(0);
    await expect(
      page.getByTestId("match-details-confirmed-banner"),
    ).toHaveCount(0);

    const api = await getDetailsApi(context.request, user.token, manualMatchId);
    expect(api.myReservationStatus).toBe("Pending");
    expect(api.address).toBeNull();
    // Pendente não consome vaga: só o organizador conta.
    expect(api.confirmedCount).toBe(1);

    await context.close();
  });

  test('lotada automática: mostra "Time completo" desabilitado, sem botão de pedido', async ({
    browser,
  }) => {
    const user = await createVerifiedUser(
      browser,
      "Jogador Lotado",
      "1995-05-10",
    );
    const context = await browser.newContext();
    const page = await context.newPage();
    await loginViaUi(page, user.email);
    await openMatch(page, lotadaMatchId);

    await expect(reserveButton(page)).toHaveText("Time completo");
    await expect(reserveButton(page)).toBeDisabled();
    await expect(page.getByTestId("match-details-slots")).toHaveText("0 vagas");

    await context.close();
  });
});

test.describe("pedido de vaga — recusas", () => {
  test("fora da faixa de idade: 422 mostra a faixa da partida e não cria reserva", async ({
    browser,
  }) => {
    const user = await createVerifiedUser(
      browser,
      "Jogador Veterano",
      "1960-03-03",
    );
    const context = await browser.newContext();
    const page = await context.newPage();
    await loginViaUi(page, user.email);
    await openMatch(page, autoMatchId);

    await reserveButton(page).click();

    await expect(feedback(page)).toContainText(AGE_FEEDBACK, {
      timeout: 15_000,
    });
    await expect(reserveButton(page)).toHaveText("Quero jogar");
    await expect(reserveButton(page)).toBeEnabled();

    const api = await getDetailsApi(context.request, user.token, autoMatchId);
    expect(api.myReservationStatus).toBeNull();

    await context.close();
  });

  test("sem data de nascimento com faixa de idade: orienta completar o perfil e o link leva a /perfil/dados", async ({
    browser,
  }) => {
    const user = await createVerifiedUser(
      browser,
      "Jogador Sem Nascimento",
      null,
    );
    const context = await browser.newContext();
    const page = await context.newPage();
    await loginViaUi(page, user.email);
    await openMatch(page, autoMatchId);

    await reserveButton(page).click();

    await expect(feedback(page)).toContainText(BIRTH_FEEDBACK, {
      timeout: 15_000,
    });
    const link = page.getByTestId("match-details-reserve-feedback-link");
    await expect(link).toHaveText("Completar perfil");
    await link.click();
    await expect(page).toHaveURL("/perfil/dados", { timeout: 15_000 });
    // /perfil/dados mostra o formulário só depois da leitura do perfil ("Carregando…").
    const form = page.getByTestId("perfil-dados-form");
    await expect(form).toBeVisible({ timeout: 15_000 });
    const birthDate = page.getByTestId("perfil-dados-birthdate-input");
    await birthDate.fill("1990-05-20");
    await expect(birthDate).toHaveValue("1990-05-20");

    await context.close();
  });
});

test.describe("pedido de vaga — disputa da última vaga", () => {
  test("dois usuários em navegadores separados disputam a última vaga: exatamente um confirma", async ({
    browser,
  }) => {
    const userA = await createVerifiedUser(
      browser,
      "Disputa Primeiro",
      "1995-05-10",
    );
    const userB = await createVerifiedUser(
      browser,
      "Disputa Segundo",
      "1995-05-10",
    );

    const contextA = await browser.newContext();
    const contextB = await browser.newContext();
    const pageA = await contextA.newPage();
    const pageB = await contextB.newPage();

    // Statuses HTTP do POST de cada página: só 201 ou 409 (occurrence-full) são
    // aceitáveis; qualquer 500 quebra o teste.
    const postStatuses: Record<string, number[]> = { a: [], b: [] };
    pageA.on("response", (response) => {
      if (
        response.request().method() === "POST" &&
        response.url().includes("/reservations")
      ) {
        postStatuses.a.push(response.status());
      }
    });
    pageB.on("response", (response) => {
      if (
        response.request().method() === "POST" &&
        response.url().includes("/reservations")
      ) {
        postStatuses.b.push(response.status());
      }
    });

    await loginViaUi(pageA, userA.email);
    await loginViaUi(pageB, userB.email);
    await openMatch(pageA, raceMatchId);
    await openMatch(pageB, raceMatchId);
    await expect(reserveButton(pageA)).toBeEnabled();
    await expect(reserveButton(pageB)).toBeEnabled();

    // Os dois cliques saem no mesmo instante, cada um no seu navegador.
    await Promise.all([
      reserveButton(pageA).click(),
      reserveButton(pageB).click(),
    ]);

    const confirmedBanner = (page: Page) =>
      page.getByTestId("match-details-confirmed-banner");
    const fullFeedback = (page: Page) => page.getByText(TIME_FULL_FEEDBACK);

    // Espera o desfecho de cada página: ou confirmou, ou recebeu o aviso.
    await expect(confirmedBanner(pageA).or(fullFeedback(pageA))).toBeVisible({
      timeout: 15_000,
    });
    await expect(confirmedBanner(pageB).or(fullFeedback(pageB))).toBeVisible({
      timeout: 15_000,
    });

    const aWon = (await confirmedBanner(pageA).count()) > 0;
    const bWon = (await confirmedBanner(pageB).count()) > 0;
    expect(
      Number(aWon) + Number(bWon),
      "exatamente um usuário deve confirmar a última vaga",
    ).toBe(1);

    const winner = aWon ? pageA : pageB;
    const loser = aWon ? pageB : pageA;
    await expect(reserveButton(winner)).toHaveText("Vaga confirmada");
    await expect(winner.getByTestId("match-details-location")).toContainText(
      ADDRESS_LINE,
    );

    await expect(feedback(loser)).toContainText(TIME_FULL_FEEDBACK);
    await expect(reserveButton(loser)).toHaveText("Time completo");
    await expect(reserveButton(loser)).toBeDisabled();

    // Nenhum 500: o perdedor recebeu 409 (occurrence-full), o vencedor 201.
    expect([...postStatuses.a, ...postStatuses.b].sort()).toEqual([201, 409]);

    // Conferência pela API: contador = organizador + vencedor; só o vencedor tem reserva.
    const apiContext = await browser.newContext();
    const organizerView = await getDetailsApi(
      apiContext.request,
      organizer.token,
      raceMatchId,
    );
    expect(organizerView.confirmedCount).toBe(2);
    expect(organizerView.availableSlots).toBe(0);

    const winnerToken = aWon ? userA.token : userB.token;
    const loserToken = aWon ? userB.token : userA.token;
    const winnerView = await getDetailsApi(
      apiContext.request,
      winnerToken,
      raceMatchId,
    );
    const loserView = await getDetailsApi(
      apiContext.request,
      loserToken,
      raceMatchId,
    );
    expect(winnerView.myReservationStatus).toBe("Confirmed");
    expect(loserView.myReservationStatus).toBeNull();
    await apiContext.close();

    await contextA.close();
    await contextB.close();
  });
});
