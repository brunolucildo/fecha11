import { mkdirSync } from "node:fs";
import path from "node:path";
import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E do layout do painel "Pedidos e jogadores" do organizador (Tester, spec 0036 fatias 2 e 3,
 * `.plans/0036-layout-polish-390-plan.md`): front real -> back real -> banco real, nada mockado.
 *
 * Cobre, em 390×844: botão "Mensagem" com borda e alvo de toque ≥ 44×44 (R1); faixa de abas com
 * indício `data-more-end` enquanto há mais abas à direita e alcançável por rolagem (R2); foco por
 * Tab levando a "Lista de espera" para a área visível e indício some no fim (R6). Em 1280×800 não há
 * indício nem máscara (R2/R6).
 *
 * Dados: organizador e um participante descartáveis (cadastro pela UI, confirmação por API, como em
 * `reservation-review.spec.ts`); partida com aprovação automática para o participante já entrar
 * confirmado e aparecer na aba "Confirmados" (é onde está o botão "Mensagem").
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const STREET = "Rua das Flores, 100";
const ZIP_DIGITS = "01310100";
const SCREENSHOT_DIR =
  process.env.E2E_SCREENSHOT_DIR ??
  path.join("test-results", "organizer-layout");

test.describe.configure({ mode: "serial", timeout: 180_000 });

type VerifiedUser = { email: string; token: string };

function uniqueEmail() {
  return `layout-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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

/** Confirma o e-mail via API (mesmo endpoint de `/confirmar-email`), sem depender da tela. */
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
      isFree: true,
      pricePerParticipant: 0,
      approvalMode: "Automatic",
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

async function openMatch(page: Page, matchId: string) {
  await page.goto(`/matches/${matchId}`);
  await expect(page.getByTestId("match-details-name")).toBeVisible({
    timeout: 15_000,
  });
}

let organizerPage: Page;
let matchId = "";
let organizerContext: BrowserContext;
let participantContext: BrowserContext;

test.beforeAll(async ({ browser }) => {
  const organizer = await createVerifiedUser(browser, "Organizador Layout");
  organizerContext = organizer.context;
  const participant = await createVerifiedUser(browser, "Rafa Layout");
  participantContext = participant.context;

  matchId = await createMatchViaApi(
    organizerContext.request,
    organizer.user.token,
    `Layout painel ${Date.now()}`,
    isoInDays(12, 19),
  );

  // Participante entra pela UI e pede vaga; com aprovação automática fica confirmado.
  const participantPage = await participantContext.newPage();
  await loginViaUi(participantPage, participant.user.email);
  await openMatch(participantPage, matchId);
  await participantPage.getByTestId("match-details-reserve").click();
  await expect(
    participantPage.getByTestId("match-details-confirmed-banner"),
  ).toBeVisible({ timeout: 15_000 });

  organizerPage = await organizerContext.newPage();
  await loginViaUi(organizerPage, organizer.user.email);
});

test.afterAll(async () => {
  await organizerContext?.close();
  await participantContext?.close();
});

/** Abre a partida do organizador já no viewport atual e espera o painel. */
async function openOrganizerPanel(page: Page) {
  await openMatch(page, matchId);
  await expect(page.getByTestId("organizer-tabs")).toBeVisible({
    timeout: 15_000,
  });
}

test.describe("painel do organizador em 390×844", () => {
  test.beforeEach(async () => {
    await organizerPage.setViewportSize({ width: 390, height: 844 });
  });

  test("(a) botão Mensagem mede ≥ 44×44 e tem borda visível", async () => {
    await openOrganizerPanel(organizerPage);
    await organizerPage.getByTestId("organizer-tab-confirmed").click();

    const button = organizerPage.locator(
      '[data-testid^="reservation-message-"]',
    );
    await expect(button).toBeVisible({ timeout: 15_000 });

    const box = await button.boundingBox();
    expect(box, "botão Mensagem sem bounding box").not.toBeNull();
    console.log(
      `[0036] Mensagem: ${box?.width}x${box?.height} px (alvo mínimo 44x44)`,
    );
    expect(box!.width).toBeGreaterThanOrEqual(44);
    expect(box!.height).toBeGreaterThanOrEqual(44);

    const style = await button.evaluate((el) => {
      const s = getComputedStyle(el);
      return {
        borderTopWidth: s.borderTopWidth,
        borderTopStyle: s.borderTopStyle,
        borderTopColor: s.borderTopColor,
      };
    });
    console.log(`[0036] Mensagem borda: ${JSON.stringify(style)}`);
    expect(parseFloat(style.borderTopWidth)).toBeGreaterThan(0);
    expect(style.borderTopStyle).not.toBe("none");
    expect(style.borderTopColor).not.toMatch(
      /^rgba\(0,\s*0,\s*0,\s*0\)$|^transparent$/,
    );
  });

  test("(b) organizer-tabs tem data-more-end=true e as abas ficam alcançáveis", async () => {
    await openOrganizerPanel(organizerPage);
    const tabs = organizerPage.getByTestId("organizer-tabs");

    await expect(tabs).toHaveAttribute("data-more-end", "true", {
      timeout: 15_000,
    });
    const metrics = await tabs.evaluate((el) => ({
      scrollWidth: el.scrollWidth,
      clientWidth: el.clientWidth,
      scrollLeft: el.scrollLeft,
    }));
    console.log(`[0036] organizer-tabs métricas: ${JSON.stringify(metrics)}`);
    expect(metrics.scrollWidth).toBeGreaterThan(metrics.clientWidth);

    for (const id of [
      "organizer-tab-pending",
      "organizer-tab-confirmed",
      "organizer-tab-waitlisted",
    ]) {
      const tab = organizerPage.getByTestId(id);
      await tab.scrollIntoViewIfNeeded();
      const [tabBox, containerBox] = await Promise.all([
        tab.boundingBox(),
        tabs.boundingBox(),
      ]);
      expect(tabBox && containerBox, `${id} sem caixa`).toBeTruthy();
      // Com a rolagem, a aba inteira cai dentro da faixa visível do contêiner.
      expect(tabBox!.x).toBeGreaterThanOrEqual(containerBox!.x - 1);
      expect(tabBox!.x + tabBox!.width).toBeLessThanOrEqual(
        containerBox!.x + containerBox!.width + 1,
      );
    }
  });

  test("(c) Tab 2× a partir da 1ª aba leva 'Lista de espera' para a área visível; indício some no fim", async () => {
    await openOrganizerPanel(organizerPage);
    const tabs = organizerPage.getByTestId("organizer-tabs");
    await expect(tabs).toHaveAttribute("data-more-end", "true", {
      timeout: 15_000,
    });

    mkdirSync(SCREENSHOT_DIR, { recursive: true });
    const first = organizerPage.getByTestId("organizer-tab-pending");
    await first.focus();

    // Anel de foco da 1ª aba não pode ser cortado pelo contêiner: folga ≥ 3 px acima e abaixo.
    const [firstBox, firstContainerBox] = await Promise.all([
      first.boundingBox(),
      tabs.boundingBox(),
    ]);
    expect(firstBox && firstContainerBox).toBeTruthy();
    const gapTop = firstBox!.y - firstContainerBox!.y;
    const gapBottom =
      firstContainerBox!.y +
      firstContainerBox!.height -
      (firstBox!.y + firstBox!.height);
    console.log(
      `[0036] anel foco 1ª aba: folga topo=${gapTop.toFixed(2)} px, folga base=${gapBottom.toFixed(2)} px (mínimo 3)`,
    );
    expect(gapTop).toBeGreaterThanOrEqual(3);
    expect(gapBottom).toBeGreaterThanOrEqual(3);

    await organizerPage.screenshot({
      path: path.join(SCREENSHOT_DIR, "antes-foco-1a-aba.png"),
    });

    await organizerPage.keyboard.press("Tab");
    await organizerPage.keyboard.press("Tab");

    const waitlisted = organizerPage.getByTestId("organizer-tab-waitlisted");
    await expect(waitlisted).toBeFocused();

    await expect(tabs).not.toHaveAttribute("data-more-end");

    const [tabBox, containerBox, scrollLeft] = await Promise.all([
      waitlisted.boundingBox(),
      tabs.boundingBox(),
      tabs.evaluate((el) => el.scrollLeft),
    ]);
    console.log(
      `[0036] foco 3ª aba: tab=${JSON.stringify(tabBox)} container=${JSON.stringify(containerBox)} scrollLeft=${scrollLeft}`,
    );
    expect(tabBox && containerBox).toBeTruthy();
    expect(scrollLeft).toBeGreaterThan(0);
    expect(tabBox!.x).toBeGreaterThanOrEqual(containerBox!.x - 1);
    expect(tabBox!.x + tabBox!.width).toBeLessThanOrEqual(
      containerBox!.x + containerBox!.width + 1,
    );

    await organizerPage.screenshot({
      path: path.join(SCREENSHOT_DIR, "depois-foco-3a-aba.png"),
    });
  });
});

test.describe("painel do organizador em 1280×800", () => {
  test("(d) sem data-more-end e sem máscara", async () => {
    await organizerPage.setViewportSize({ width: 1280, height: 800 });
    await openOrganizerPanel(organizerPage);
    const tabs = organizerPage.getByTestId("organizer-tabs");

    await expect(tabs).not.toHaveAttribute("data-more-end");
    const mask = await tabs.evaluate((el) => {
      const s = getComputedStyle(el);
      return { maskImage: s.maskImage, webkit: s.webkitMaskImage };
    });
    console.log(`[0036] 1280 mask: ${JSON.stringify(mask)}`);
    expect(mask.maskImage).toBe("none");
  });
});
