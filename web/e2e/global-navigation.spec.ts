import {
  expect,
  test,
  type Browser,
  type APIRequestContext,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E da navegação global (spec 0030, Fatia 1,
 * `.plans/0030-global-navigation-home-plan.md`): front real -> back real ->
 * banco real, nada mockado.
 *
 * Cobre R2, R3, R4, R5, R8, R9, R10, R12 e R15 em dois viewports:
 * celular 390x844 (barra inferior, cabeçalho fino) e desktop 1280x800 (barra
 * superior). Os dois viewports usam `test.use({ viewport })` em blocos separados.
 *
 * Asserções em `getByTestId` (modo estrito): onde o teste espera um elemento
 * único, um duplicado quebra o teste. `toBeVisible`/`toBeHidden` medem o CSS
 * real (Tailwind), o que o Vitest (jsdom) não faz.
 *
 * Os testes de rota anônima e de rota logada usam `page` (contexto novo por
 * teste). O login da conta logada é feito pela UI, como em `my-matches.spec.ts`.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";

const MOBILE = { width: 390, height: 844 };
const DESKTOP = { width: 1280, height: 800 };

const LOGGED_ROUTES = [
  { path: "/explorar", item: "explorar" },
  { path: "/minhas-partidas", item: "minhas-partidas" },
  { path: "/partidas/criar", item: "criar-partida" },
  { path: "/perfil", item: "perfil" },
] as const;

type VerifiedUser = { email: string; token: string };

let organizer: VerifiedUser;
let player: VerifiedUser;
let matchId = "";
const openContexts: BrowserContext[] = [];

// Timeout do arquivo. O modo serial fica só nos grupos antigos (abaixo): serial propagado
// do topo fazia uma falha derrubar também os grupos novos (teclado, temas, console).
test.describe.configure({ timeout: 180_000 });

function uniqueEmail() {
  return `nav-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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

/** Confirma o e-mail pelo endpoint da API (mesmo fluxo de `my-matches.spec.ts`). */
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

/** Usuário com e-mail verificado (cadastro pela UI, confirmação e token pela API). */
async function createVerifiedUser(
  browser: Browser,
  fullName: string,
): Promise<VerifiedUser> {
  const email = uniqueEmail();
  const context = await browser.newContext();
  openContexts.push(context);
  const page = await context.newPage();
  await registerViaUi(page, email, fullName);
  await confirmViaApi(context.request, email);
  const token = await loginToken(context.request, email);
  await page.close();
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
  name: string,
  startsAt: string,
): Promise<string> {
  const response = await request.post(`${API_URL}/api/v1/matches`, {
    headers: { Authorization: `Bearer ${token}` },
    data: {
      name,
      description: `Descrição ${name}`,
      sportCategoryId: "Futsal",
      competitionLevelId: "Recreativo",
      minAge: null,
      maxAge: null,
      isFree: false,
      pricePerParticipant: 20,
      approvalMode: "Manual",
      additionalInstructions: null,
      startsAt,
      endsAt: isoPlusHours(startsAt, 2),
      totalCapacity: 10,
      minimumPlayers: 1,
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
  return ((await response.json()) as { id: string }).id;
}

/** Caixa de um locator em px do viewport (para medir sobreposição). */
async function boxOf(page: Page, testId: string) {
  const box = await page.getByTestId(testId).boundingBox();
  expect(box, `${testId} deveria ter caixa renderizada`).not.toBeNull();
  return box!;
}

test.beforeAll(async ({ browser }) => {
  organizer = await createVerifiedUser(browser, "Organizador Nav");
  player = await createVerifiedUser(browser, "Jogador Nav");
  const apiContext = await browser.newContext();
  openContexts.push(apiContext);
  matchId = await createMatchViaApi(
    apiContext.request,
    organizer.token,
    `Navegação ${Date.now()}`,
    isoInDays(7, 20),
  );
});

test.afterAll(async () => {
  for (const context of openContexts) {
    await context.close();
  }
});

test.describe("celular 390x844", () => {
  test.describe.configure({ mode: "serial" });
  test.use({ viewport: MOBILE });

  test("anônimo na home: barra inferior com Explorar, Entrar e Criar conta nessa ordem (spec 0031 R14); cabeçalho fino sem links", async ({
    page,
  }) => {
    await page.goto("/");

    await expect(page.getByTestId("nav-bottom")).toBeVisible();
    await expect(page.getByTestId("nav-bottom-item-explorar")).toBeVisible();
    await expect(page.getByTestId("nav-bottom-item-entrar")).toBeVisible();
    await expect(page.getByTestId("nav-bottom-item-criar-conta")).toBeVisible();
    const order = await page
      .getByTestId("nav-bottom")
      .locator("a[data-testid^='nav-bottom-item-']")
      .evaluateAll((links) =>
        links.map((link) => link.getAttribute("data-testid")),
      );
    expect(order).toEqual([
      "nav-bottom-item-explorar",
      "nav-bottom-item-entrar",
      "nav-bottom-item-criar-conta",
    ]);
    await expect(page.getByTestId("nav-top")).toBeHidden();
    await expect(page.getByTestId("nav-logo")).toHaveAttribute("href", "/");
    await expect(page.getByTestId("notification-bell")).toHaveCount(0);
  });

  test("anônimo em /login: sem barra inferior, logo leva a /", async ({
    page,
  }) => {
    await page.goto("/login");

    await expect(page.getByTestId("app-header")).toBeVisible();
    await expect(page.getByTestId("nav-bottom")).toHaveCount(0);
    await expect(page.getByTestId("nav-logo")).toHaveAttribute("href", "/");
  });

  test("R8: as 6 rotas de autenticação em 390x844 não têm barra inferior nem esqueleto; o logo leva a /", async ({
    page,
  }) => {
    const AUTH_ROUTES = [
      "/login",
      "/cadastro",
      "/verifique-seu-email",
      "/confirmar-email",
      "/esqueci-minha-senha",
      "/redefinir-senha",
    ];

    for (const path of AUTH_ROUTES) {
      await test.step(`anônimo em ${path}`, async () => {
        await page.goto(path);

        await expect(page.getByTestId("app-header")).toBeVisible({
          timeout: 15_000,
        });
        await expect(page.getByTestId("nav-bottom")).toHaveCount(0);
        await expect(page.getByTestId("nav-bottom-skeleton")).toHaveCount(0);
        await expect(page.getByTestId("nav-logo")).toHaveAttribute("href", "/");
      });
    }
  });

  test("logado nas telas protegidas: barra inferior, item ativo, 1 sino, sem barra superior", async ({
    page,
  }) => {
    await loginViaUi(page, player.email);

    for (const { path, item } of LOGGED_ROUTES) {
      await test.step(`logado em ${path}`, async () => {
        await page.goto(path);

        await expect(page.getByTestId("nav-bottom")).toBeVisible({
          timeout: 15_000,
        });
        await expect(page.getByTestId("nav-top")).toBeHidden();
        await expect(
          page.getByTestId(`nav-bottom-item-${item}`),
        ).toHaveAttribute("aria-current", "page");
        await expect(page.getByTestId("notification-bell")).toHaveCount(1);
        await expect(page.getByTestId("nav-bottom-item-entrar")).toHaveCount(0);
      });
    }
  });

  test("/grupos no celular: sem item próprio na barra inferior, Perfil fica marcado (R5)", async ({
    page,
  }) => {
    await loginViaUi(page, player.email);

    // Grupos não está na barra inferior; a rota marca Perfil via bottomAlsoActive.
    await page.goto("/grupos");
    await expect(page.getByTestId("nav-bottom-item-perfil")).toHaveAttribute(
      "aria-current",
      "page",
      { timeout: 15_000 },
    );
  });

  test("em página longa (/perfil) o último elemento fica acima da barra inferior (R12)", async ({
    page,
  }) => {
    await loginViaUi(page, player.email);
    await page.goto("/perfil");
    await expect(page.getByTestId("nav-bottom")).toBeVisible({
      timeout: 15_000,
    });
    // Página carregada: o cabeçalho (nome de exibição) só aparece depois da
    // leitura do perfil. Antes (spec 0030) esperava `perfil-preferencias-form`,
    // que saiu de /perfil com a spec 0037 (fatia 2) e agora vive em
    // /perfil/preferencias.
    await expect(page.getByTestId("perfil-display-name")).toBeVisible({
      timeout: 15_000,
    });

    await page.evaluate(() =>
      window.scrollTo(0, document.documentElement.scrollHeight),
    );

    // Mede o último filho de <main> contra o topo da barra; a mensagem da
    // asserção leva a geometria medida para diagnóstico se falhar.
    const geometry = await page.evaluate(() => {
      const nav = document.querySelector<HTMLElement>(
        '[data-testid="nav-bottom"]',
      );
      const last = document.querySelector("main")?.lastElementChild;
      if (!nav || !last) {
        return {
          gap: null,
          navTop: null,
          lastBottom: null,
          scrollY: window.scrollY,
        };
      }
      const navTop = nav.getBoundingClientRect().top;
      const lastBottom = last.getBoundingClientRect().bottom;
      return {
        gap: navTop - lastBottom,
        navTop,
        lastBottom,
        scrollY: window.scrollY,
        scrollHeight: document.documentElement.scrollHeight,
        innerHeight: window.innerHeight,
      };
    });
    expect(geometry.gap, JSON.stringify(geometry)).not.toBeNull();
    expect(geometry.gap!, JSON.stringify(geometry)).toBeGreaterThanOrEqual(-1);
  });

  test("detalhe da partida: barra de reserva logo acima da barra global, sem sobreposição; reserva clicável; 1 sino", async ({
    page,
  }) => {
    await loginViaUi(page, player.email);
    await page.goto(`/matches/${matchId}`);
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });

    // Cabeçalho fino global não aparece no detalhe (R15).
    await expect(page.getByTestId("app-header")).toBeHidden();
    await expect(page.getByTestId("notification-bell")).toHaveCount(1);
    await expect(page.getByTestId("match-details-back")).toBeVisible();

    const nav = await boxOf(page, "nav-bottom");
    const reserve = page.getByTestId("match-details-reserve");
    await expect(reserve).toBeVisible();
    const button = await boxOf(page, "match-details-reserve");

    // A barra global fica no rodapé do viewport (bottom-0).
    expect(nav.y + nav.height).toBeCloseTo(MOBILE.height, 0);
    // O botão de reserva termina acima do topo da barra global: sem sobreposição.
    expect(button.y + button.height).toBeLessThanOrEqual(nav.y + 1);

    // Clicável: o Playwright confere que o alvo recebe o ponteiro (sem clicar de fato).
    await expect(reserve).toBeEnabled();
    await reserve.click({ trial: true });
  });

  test("detalhe da partida em página longa: o último elemento do conteúdo fica acima da barra de reserva e da barra global (R12)", async ({
    page,
  }) => {
    await loginViaUi(page, player.email);
    await page.goto(`/matches/${matchId}`);
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });
    await expect(page.getByTestId("match-details-reserve")).toBeVisible();

    await page.evaluate(() =>
      window.scrollTo(0, document.documentElement.scrollHeight),
    );

    // Barra de reserva = container `fixed` pai do feedback; o conteúdo é o
    // irmão anterior dentro de <main> (o último filho dele é o último elemento).
    const geometry = await page.evaluate(() => {
      const feedback = document.querySelector<HTMLElement>(
        '[data-testid="match-details-reserve-feedback"]',
      );
      const bar = feedback?.parentElement ?? null;
      const content = bar?.previousElementSibling ?? null;
      const last = content?.lastElementChild ?? null;
      const nav = document.querySelector<HTMLElement>(
        '[data-testid="nav-bottom"]',
      );
      if (!bar || !content || !last || !nav) {
        return { found: false, scrollY: window.scrollY };
      }
      const barRect = bar.getBoundingClientRect();
      const navTop = nav.getBoundingClientRect().top;
      const lastBottom = last.getBoundingClientRect().bottom;
      return {
        found: true,
        barPosition: getComputedStyle(bar).position,
        lastTag: last.tagName,
        lastTestId: last.getAttribute("data-testid"),
        reserveBarTop: barRect.top,
        reserveBarBottom: barRect.bottom,
        navTop,
        lastBottom,
        gapToReserveBar: barRect.top - lastBottom,
        gapToNav: navTop - lastBottom,
        scrollY: window.scrollY,
        scrollHeight: document.documentElement.scrollHeight,
        innerHeight: window.innerHeight,
      };
    });

    const msg = `geometria medida: ${JSON.stringify(geometry)}`;
    expect(geometry.found, msg).toBe(true);
    expect(geometry.barPosition, msg).toBe("fixed");
    expect(geometry.gapToReserveBar as number, msg).toBeGreaterThanOrEqual(-1);
    expect(geometry.gapToNav as number, msg).toBeGreaterThanOrEqual(-1);
  });

  test("anônimo na home: CTAs Entrar e Criar conta com destino certo; sem CTA de Explorar nem Minhas partidas (R1)", async ({
    page,
  }) => {
    await page.goto("/");

    await expect(page.getByTestId("home-cta-entrar")).toBeVisible();
    await expect(page.getByTestId("home-cta-entrar")).toHaveAttribute(
      "href",
      "/login",
    );
    await expect(page.getByTestId("home-cta-cadastro")).toBeVisible();
    await expect(page.getByTestId("home-cta-cadastro")).toHaveAttribute(
      "href",
      "/cadastro",
    );
    await expect(page.getByTestId("home-cta-explorar")).toHaveCount(0);
    await expect(page.getByTestId("home-cta-minhas-partidas")).toHaveCount(0);
    await expect(page.getByTestId("home-health-link")).toHaveAttribute(
      "href",
      "/health",
    );
  });

  test("logado na home: CTAs Explorar partidas e Minhas partidas levam às rotas (R1)", async ({
    page,
  }) => {
    await loginViaUi(page, player.email);
    await page.goto("/");

    await expect(page.getByTestId("home-cta-entrar")).toHaveCount(0, {
      timeout: 15_000,
    });
    await expect(page.getByTestId("home-cta-cadastro")).toHaveCount(0);

    await page.getByTestId("home-cta-explorar").click();
    await expect(page).toHaveURL("/explorar", { timeout: 15_000 });

    await page.goto("/");
    await page.getByTestId("home-cta-minhas-partidas").click();
    await expect(page).toHaveURL("/minhas-partidas", { timeout: 15_000 });
  });

  test("Sair no Perfil (celular) termina em / como anônimo: CTAs de anônimo e sem itens de logado (R7)", async ({
    page,
  }) => {
    await loginViaUi(page, player.email);

    await page.getByTestId("logout-button").click();

    await expect(page).toHaveURL("/", { timeout: 15_000 });
    await expect(page.getByTestId("home-cta-entrar")).toBeVisible({
      timeout: 15_000,
    });
    await expect(page.getByTestId("home-cta-explorar")).toHaveCount(0);
    await expect(page.getByTestId("nav-bottom-item-explorar")).toBeVisible();
  });
});

test.describe("desktop 1280x800", () => {
  test.describe.configure({ mode: "serial" });
  test.use({ viewport: DESKTOP });

  test("anônimo na home: barra superior com Explorar, Entrar e Criar conta; barra inferior oculta", async ({
    page,
  }) => {
    await page.goto("/");

    await expect(page.getByTestId("nav-top")).toBeVisible();
    await expect(page.getByTestId("nav-top-item-entrar")).toBeVisible();
    await expect(page.getByTestId("nav-top-item-criar-conta")).toBeVisible();
    await expect(page.getByTestId("nav-top-item-explorar")).toBeVisible();
    await expect(page.getByTestId("nav-bottom")).toBeHidden();
  });

  test("logado nas telas protegidas: barra superior com Sair, item ativo, 1 sino, barra inferior oculta", async ({
    page,
  }) => {
    await loginViaUi(page, player.email);

    for (const { path, item } of LOGGED_ROUTES) {
      await test.step(`logado em ${path}`, async () => {
        await page.goto(path);

        await expect(page.getByTestId("nav-top")).toBeVisible({
          timeout: 15_000,
        });
        await expect(page.getByTestId("nav-bottom")).toBeHidden();
        await expect(page.getByTestId("nav-top-logout")).toBeVisible();
        await expect(page.getByTestId(`nav-top-item-${item}`)).toHaveAttribute(
          "aria-current",
          "page",
        );
        await expect(page.getByTestId("notification-bell")).toHaveCount(1);
      });
    }
  });

  test("detalhe da partida: barra superior sem sino, controles da capa, 1 sino", async ({
    page,
  }) => {
    await loginViaUi(page, player.email);
    await page.goto(`/matches/${matchId}`);
    await expect(page.getByTestId("match-details-name")).toBeVisible({
      timeout: 15_000,
    });

    await expect(page.getByTestId("nav-top")).toBeVisible();
    await expect(page.getByTestId("nav-bottom")).toBeHidden();
    await expect(page.getByTestId("notification-bell")).toHaveCount(1);
    await expect(page.getByTestId("match-details-back")).toBeVisible();
    await expect(page.getByTestId("match-details-share")).toBeVisible();
    await expect(page.getByTestId("match-details-reserve")).toBeVisible();
  });

  test("anônimo na home: CTAs Entrar e Criar conta apontam para /login e /cadastro (R1)", async ({
    page,
  }) => {
    await page.goto("/");

    await expect(page.getByTestId("home-cta-entrar")).toHaveAttribute(
      "href",
      "/login",
    );
    await expect(page.getByTestId("home-cta-cadastro")).toHaveAttribute(
      "href",
      "/cadastro",
    );
    await expect(page.getByTestId("home-cta-explorar")).toHaveCount(0);
  });

  for (const path of [
    "/minhas-partidas",
    "/grupos",
    "/explorar",
    "/partidas/criar",
  ]) {
    test(`Sair da barra superior em ${path} termina em / como anônimo, sem /login?redirect= (R7)`, async ({
      page,
    }) => {
      await loginViaUi(page, player.email);
      await page.goto(path);
      await expect(page.getByTestId("nav-top-logout")).toBeVisible({
        timeout: 15_000,
      });

      await page.getByTestId("nav-top-logout").click();

      await expect(page).toHaveURL("/", { timeout: 15_000 });
      // A tela protegida não pode empurrar /login?redirect= depois da recarga.
      await page.waitForLoadState("networkidle");
      await expect(page).toHaveURL("/");
      await expect(page.getByTestId("home-cta-entrar")).toBeVisible();
    });
  }
});

/* ------------------------------------------------------------------------ */
/* Fatia 3 (R11, R13): teclado, foco visível, alvos de toque, temas e console. */
/* ------------------------------------------------------------------------ */

type ConsoleEntry = {
  kind: "console" | "pageerror" | "http";
  type?: string;
  text: string;
};

/**
 * Exceção documentada (única): `POST /api/v1/auth/refresh` responde 401 para um
 * visitante anônimo. A renovação silenciosa de sessão do `AuthProvider`
 * (`web/lib/session.ts`, `refreshSession`, comportamento pré-existente e por
 * desenho da spec 0030) tenta renovar mesmo sem sessão; o 401 é esperado e o
 * navegador o registra como "console error" e como resposta >= 400. Não é
 * exceção para nenhum outro endpoint, status ou mensagem.
 */
const EXPECTED_REFRESH_PATH = "/api/v1/auth/refresh";

function isExpectedRefresh401(status: number, url: string): boolean {
  return status === 401 && new URL(url).pathname === EXPECTED_REFRESH_PATH;
}

/**
 * Coleta erros e avisos de console, exceções não tratadas da página e
 * respostas HTTP 4xx/5xx (com URL, para dizer qual chamada falhou).
 * Ignora apenas o 401 esperado de `EXPECTED_REFRESH_PATH` (ver acima).
 */
function watchConsole(page: Page): ConsoleEntry[] {
  const entries: ConsoleEntry[] = [];
  page.on("console", (msg) => {
    if (msg.type() === "error" || msg.type() === "warning") {
      const resourceUrl = msg.location().url ?? "";
      const isRefresh401 =
        /status of 401/.test(msg.text()) &&
        resourceUrl !== "" &&
        isExpectedRefresh401(401, resourceUrl);
      if (isRefresh401) {
        return;
      }
      entries.push({ kind: "console", type: msg.type(), text: msg.text() });
    }
  });
  page.on("pageerror", (error) => {
    entries.push({ kind: "pageerror", text: error.message });
  });
  page.on("response", (response) => {
    if (
      response.status() >= 400 &&
      !isExpectedRefresh401(response.status(), response.url())
    ) {
      entries.push({
        kind: "http",
        text: `${response.status()} ${response.request().method()} ${response.url()}`,
      });
    }
  });
  return entries;
}

/** Remove apenas o aviso de React DevTools (lembrete de instalação, não é erro do app). */
function unexpectedConsole(entries: ConsoleEntry[]): ConsoleEntry[] {
  return entries.filter((entry) => !/React DevTools/i.test(entry.text));
}

/** Pressiona Tab a partir do foco atual até `testId` receber foco. Devolve o número de toques. */
async function tabUntilFocused(
  page: Page,
  testId: string,
  max = 300,
): Promise<number> {
  for (let presses = 1; presses <= max; presses++) {
    await page.keyboard.press("Tab");
    const focused = await page.evaluate(
      () => document.activeElement?.getAttribute("data-testid") ?? null,
    );
    if (focused === testId) {
      return presses;
    }
  }
  throw new Error(`Tab não alcançou ${testId} em ${max} toques`);
}

/** Estado de foco do elemento: foco-visível e anel/contorno computado. */
async function focusIndicator(page: Page, testId: string) {
  return page.getByTestId(testId).evaluate((el) => {
    const cs = getComputedStyle(el);
    return {
      focusVisible: el.matches(":focus-visible"),
      outlineStyle: cs.outlineStyle,
      outlineWidth: cs.outlineWidth,
      boxShadow: cs.boxShadow,
    };
  });
}

function hasVisibleIndicator(state: {
  outlineStyle: string;
  outlineWidth: string;
  boxShadow: string;
}): boolean {
  const outline = state.outlineStyle !== "none" && state.outlineWidth !== "0px";
  const shadow = state.boxShadow !== "none" && state.boxShadow !== "";
  return outline || shadow;
}

/**
 * Razão de contraste WCAG entre o `color` do elemento e o fundo efetivo
 * (sobe pelos ancestrais até achar `background-color` não transparente;
 * camadas semitransparentes são compostas, com branco como base).
 * Cores são normalizadas pelo canvas (sRGB), então `oklch()` também vale.
 */
async function measureContrast(page: Page, testId: string) {
  return page.getByTestId(testId).evaluate((el) => {
    const SENTINEL = "#010203";
    const canvas = document.createElement("canvas");
    canvas.width = 1;
    canvas.height = 1;
    const ctx = canvas.getContext("2d", { willReadFrequently: true });
    if (!ctx) {
      throw new Error("canvas 2d indisponível");
    }
    const toRgba = (css: string): [number, number, number, number] => {
      ctx.clearRect(0, 0, 1, 1);
      ctx.fillStyle = SENTINEL;
      ctx.fillStyle = css;
      if (css !== SENTINEL && ctx.fillStyle === SENTINEL) {
        throw new Error(`cor não reconhecida: ${css}`);
      }
      ctx.fillRect(0, 0, 1, 1);
      const d = ctx.getImageData(0, 0, 1, 1).data;
      return [d[0], d[1], d[2], d[3] / 255];
    };
    const compose = (
      top: [number, number, number, number],
      below: [number, number, number],
    ): [number, number, number] => [
      top[0] * top[3] + below[0] * (1 - top[3]),
      top[1] * top[3] + below[1] * (1 - top[3]),
      top[2] * top[3] + below[2] * (1 - top[3]),
    ];
    const luminance = ([r, g, b]: [number, number, number]) => {
      const lin = (c: number) => {
        const s = c / 255;
        return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4);
      };
      return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
    };

    // Fundo efetivo: camadas da mais próxima para a mais distante, até opaca.
    const layers: {
      css: string;
      rgba: [number, number, number, number];
      tag: string;
    }[] = [];
    let node: HTMLElement | null = el as HTMLElement;
    let opaque = false;
    while (node) {
      const css = getComputedStyle(node).backgroundColor;
      const rgba = toRgba(css);
      if (rgba[3] > 0) {
        layers.push({
          css,
          rgba,
          tag: `${node.tagName.toLowerCase()}${node.dataset.testid ? `[data-testid=${node.dataset.testid}]` : ""}`,
        });
        if (rgba[3] >= 1) {
          opaque = true;
          break;
        }
      }
      node = node.parentElement;
    }
    let bg: [number, number, number] = [255, 255, 255];
    for (let i = layers.length - 1; i >= 0; i--) {
      bg = compose(layers[i].rgba, bg);
    }

    const fgRaw = toRgba(getComputedStyle(el).color);
    const fg = compose(fgRaw, bg);
    const l1 = luminance(fg);
    const l2 = luminance(bg);
    const ratio = (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05);

    return {
      ratio: Math.round(ratio * 100) / 100,
      color: getComputedStyle(el).color,
      background: layers.length
        ? `${layers[0].css} (de ${layers[0].tag}${opaque ? "" : "; sem fundo opaco, base branca"})`
        : "sem fundo declarado (base branca)",
      fgRgb: fg.map((v) => Math.round(v)),
      bgRgb: bg.map((v) => Math.round(v)),
    };
  });
}

const CONTRAST_MIN = 4.5;

test.describe("teclado e foco (R11): celular 390x844", () => {
  // Modo `default` (não serial): uma falha aqui não derruba os demais testes do grupo.
  test.describe.configure({ mode: "default" });

  // Usuário próprio do grupo: /perfil consome o limite por usuário de
  // /statistics e /me/badges (30/min); o usuário compartilhado `player` estoura esse limite.
  let groupUser: VerifiedUser;
  test.beforeAll(async ({ browser }) => {
    groupUser = await createVerifiedUser(browser, "Grupo Nav");
  });
  test.use({ viewport: MOBILE });

  test("Tab percorre a barra inferior com foco visível e Enter navega", async ({
    page,
  }) => {
    const consoleEntries = watchConsole(page);
    await loginViaUi(page, groupUser.email);
    await page.goto("/perfil");
    await expect(page.getByTestId("nav-bottom")).toBeVisible({
      timeout: 15_000,
    });

    const ids = await page
      .locator('[data-testid^="nav-bottom-item-"]')
      .evaluateAll((els) =>
        els.map((el) => el.getAttribute("data-testid") ?? ""),
      );
    expect(ids).toEqual([
      "nav-bottom-item-explorar",
      "nav-bottom-item-minhas-partidas",
      "nav-bottom-item-criar-partida",
      "nav-bottom-item-mensagens",
      "nav-bottom-item-perfil",
    ]);

    // Do início da página (body) até o primeiro item, só com Tab.
    const toFirst = await tabUntilFocused(page, ids[0]);
    test.info().annotations.push({
      type: "tab-presses-to-first-item",
      description: String(toFirst),
    });

    for (let i = 0; i < ids.length; i++) {
      if (i > 0) {
        await page.keyboard.press("Tab");
      }
      await expect(page.getByTestId(ids[i]), `foco em ${ids[i]}`).toBeFocused();
      const state = await focusIndicator(page, ids[i]);
      expect(state.focusVisible, `${ids[i]} deveria ter :focus-visible`).toBe(
        true,
      );
      expect(
        hasVisibleIndicator(state),
        `${ids[i]} sem anel/contorno: ${JSON.stringify(state)}`,
      ).toBe(true);
    }

    // Enter no item Explorar (acionado por teclado) leva a /explorar.
    await page.goto("/perfil");
    await expect(page.getByTestId("nav-bottom")).toBeVisible({
      timeout: 15_000,
    });
    await tabUntilFocused(page, "nav-bottom-item-explorar");
    await page.keyboard.press("Enter");
    await expect(page).toHaveURL("/explorar", { timeout: 15_000 });

    expect(
      unexpectedConsole(consoleEntries),
      JSON.stringify(consoleEntries),
    ).toEqual([]);
  });

  test("alvos de toque da barra inferior e do Criar têm pelo menos 44x44 px", async ({
    page,
  }) => {
    await loginViaUi(page, groupUser.email);
    await page.goto("/explorar");
    await expect(page.getByTestId("nav-bottom")).toBeVisible({
      timeout: 15_000,
    });

    for (const id of [
      "explorar",
      "minhas-partidas",
      "criar-partida",
      "mensagens",
      "perfil",
    ]) {
      const box = await boxOf(page, `nav-bottom-item-${id}`);
      expect.soft(box.height, `altura de ${id}`).toBeGreaterThanOrEqual(44);
      expect.soft(box.width, `largura de ${id}`).toBeGreaterThanOrEqual(44);
    }
  });
});

test.describe("teclado e foco (R11): desktop 1280x800", () => {
  test.describe.configure({ mode: "default" });

  // Usuário próprio do grupo: /perfil consome o limite por usuário de
  // /statistics e /me/badges (30/min); o usuário compartilhado `player` estoura esse limite.
  let groupUser: VerifiedUser;
  test.beforeAll(async ({ browser }) => {
    groupUser = await createVerifiedUser(browser, "Grupo Nav");
  });
  test.use({ viewport: DESKTOP });

  test("Tab percorre a barra superior e o Sair com foco visível; Enter navega", async ({
    page,
  }) => {
    const consoleEntries = watchConsole(page);
    await loginViaUi(page, groupUser.email);
    await page.goto("/minhas-partidas");
    await expect(page.getByTestId("nav-top")).toBeVisible({ timeout: 15_000 });

    const ids = await page
      .locator('[data-testid^="nav-top-item-"]')
      .evaluateAll((els) =>
        els.map((el) => el.getAttribute("data-testid") ?? ""),
      );
    expect(ids.length, "itens da barra superior").toBeGreaterThanOrEqual(5);

    await tabUntilFocused(page, ids[0]);
    for (let i = 0; i < ids.length; i++) {
      if (i > 0) {
        await page.keyboard.press("Tab");
      }
      await expect(page.getByTestId(ids[i]), `foco em ${ids[i]}`).toBeFocused();
      const state = await focusIndicator(page, ids[i]);
      expect(state.focusVisible, `${ids[i]} deveria ter :focus-visible`).toBe(
        true,
      );
      expect(
        hasVisibleIndicator(state),
        `${ids[i]} sem anel/contorno: ${JSON.stringify(state)}`,
      ).toBe(true);
    }

    // Depois do último item, Tab chega ao botão Sair (passando pelo sino e pelo tema).
    const logoutPresses = await tabUntilFocused(page, "nav-top-logout", 12);
    test.info().annotations.push({
      type: "tab-presses-to-logout",
      description: String(logoutPresses),
    });
    const logoutState = await focusIndicator(page, "nav-top-logout");
    expect(
      hasVisibleIndicator(logoutState),
      `Sair sem anel: ${JSON.stringify(logoutState)}`,
    ).toBe(true);

    await page.goto("/minhas-partidas");
    await expect(page.getByTestId("nav-top")).toBeVisible({ timeout: 15_000 });
    await tabUntilFocused(page, "nav-top-item-explorar");
    await page.keyboard.press("Enter");
    await expect(page).toHaveURL("/explorar", { timeout: 15_000 });

    expect(
      unexpectedConsole(consoleEntries),
      JSON.stringify(consoleEntries),
    ).toEqual([]);
  });

  test("alvos de toque da barra superior têm pelo menos 44 px de altura", async ({
    page,
  }) => {
    await loginViaUi(page, groupUser.email);
    await page.goto("/explorar");
    await expect(page.getByTestId("nav-top")).toBeVisible({ timeout: 15_000 });

    const ids = await page
      .locator('[data-testid^="nav-top-item-"]')
      .evaluateAll((els) =>
        els.map((el) => el.getAttribute("data-testid") ?? ""),
      );
    for (const id of ids) {
      const box = await boxOf(page, id);
      expect.soft(box.height, `altura de ${id}`).toBeGreaterThanOrEqual(44);
    }
  });
});

test.describe("tema claro e escuro (R11, R13)", () => {
  // Modo `default` (não serial): isolado dos grupos seriais acima. Usa o usuário
  // compartilhado `player`: estes testes só carregam /explorar (sem o limite
  // por usuário de /statistics), e cada usuário extra gasta o limite de auth por IP.
  test.describe.configure({ mode: "default" });

  for (const theme of ["light", "dark"] as const) {
    test.describe(`tema ${theme} (R11, R13): celular 390x844`, () => {
      test.use({ viewport: MOBILE, colorScheme: theme });

      test(`barra inferior visível, tema ${theme} aplicado, contraste AA dos rótulos e do Criar`, async ({
        page,
      }) => {
        await page.emulateMedia({ colorScheme: theme });
        const consoleEntries = watchConsole(page);
        await loginViaUi(page, player.email);
        await page.goto("/explorar");

        await expect(page.getByTestId("nav-bottom")).toBeVisible({
          timeout: 15_000,
        });
        await expect(page.getByTestId("nav-top")).toBeHidden();
        const isDark = await page.evaluate(() =>
          document.documentElement.classList.contains("dark"),
        );
        expect(isDark, `classe dark no <html> para tema ${theme}`).toBe(
          theme === "dark",
        );

        const active = await measureContrast(page, "nav-bottom-item-explorar");
        const inactive = await measureContrast(
          page,
          "nav-bottom-item-minhas-partidas",
        );
        const criar = await measureContrast(
          page,
          "nav-bottom-item-criar-partida",
        );
        console.log(
          `[contraste celular ${theme}]`,
          JSON.stringify({ active, inactive, criar }, null, 2),
        );

        expect
          .soft(active.ratio, `ativo: ${JSON.stringify(active)}`)
          .toBeGreaterThanOrEqual(CONTRAST_MIN);
        expect
          .soft(inactive.ratio, `inativo: ${JSON.stringify(inactive)}`)
          .toBeGreaterThanOrEqual(CONTRAST_MIN);
        expect
          .soft(criar.ratio, `Criar: ${JSON.stringify(criar)}`)
          .toBeGreaterThanOrEqual(CONTRAST_MIN);

        expect(
          unexpectedConsole(consoleEntries),
          JSON.stringify(consoleEntries),
        ).toEqual([]);
      });
    });

    test.describe(`tema ${theme} (R11, R13): desktop 1280x800`, () => {
      test.use({ viewport: DESKTOP, colorScheme: theme });

      test(`barra superior visível, tema ${theme} aplicado, contraste AA dos rótulos`, async ({
        page,
      }) => {
        await page.emulateMedia({ colorScheme: theme });
        const consoleEntries = watchConsole(page);
        await loginViaUi(page, player.email);
        await page.goto("/explorar");

        await expect(page.getByTestId("nav-top")).toBeVisible({
          timeout: 15_000,
        });
        await expect(page.getByTestId("nav-bottom")).toBeHidden();
        const isDark = await page.evaluate(() =>
          document.documentElement.classList.contains("dark"),
        );
        expect(isDark, `classe dark no <html> para tema ${theme}`).toBe(
          theme === "dark",
        );

        const active = await measureContrast(page, "nav-top-item-explorar");
        const inactive = await measureContrast(
          page,
          "nav-top-item-minhas-partidas",
        );
        const criar = await measureContrast(page, "nav-top-item-criar-partida");
        console.log(
          `[contraste desktop ${theme}]`,
          JSON.stringify({ active, inactive, criar }, null, 2),
        );

        expect
          .soft(active.ratio, `ativo: ${JSON.stringify(active)}`)
          .toBeGreaterThanOrEqual(CONTRAST_MIN);
        expect
          .soft(inactive.ratio, `inativo: ${JSON.stringify(inactive)}`)
          .toBeGreaterThanOrEqual(CONTRAST_MIN);
        expect
          .soft(criar.ratio, `Criar: ${JSON.stringify(criar)}`)
          .toBeGreaterThanOrEqual(CONTRAST_MIN);

        expect(
          unexpectedConsole(consoleEntries),
          JSON.stringify(consoleEntries),
        ).toEqual([]);
      });
    });
  }
});
