import {
  expect,
  test,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Page,
} from "@playwright/test";

/**
 * E2E da volta do checkout do Stripe em `/assinatura?checkout=...` (spec 0039, fatia 4, R12).
 * Front real -> API real -> banco real; a consulta `GET /api/v1/me/subscription` é interceptada com `page.route`
 * para simular o atraso do webhook (sem assinatura por ~6 s, depois ativa). Relógio real, sem fake timers.
 * Mesmo padrão de cadastro/confirmação/login de `organizer-subscription.spec.ts`.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const SUBSCRIPTION_PATH = "**/api/v1/me/subscription";

test.describe.configure({ mode: "serial", timeout: 120_000 });

const openContexts: BrowserContext[] = [];

test.afterAll(async () => {
  await Promise.all(
    openContexts.map((context) => context.close().catch(() => undefined)),
  );
});

function uniqueEmail() {
  return `ret-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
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

/** Organizador novo, verificado e logado pela UI. */
async function loggedOrganizer(browser: Browser) {
  const email = uniqueEmail();
  const context = await browser.newContext();
  openContexts.push(context);
  const page = await context.newPage();
  await registerViaUi(page, email, "Organizador Retorno");
  await confirmViaApi(context.request, email);
  await loginViaUi(page, email);
  return page;
}

/** `SubscriptionResponse` completo (os sete campos de `SubscriptionState` em `web/lib/subscription.ts`). */
const SEM_ASSINATURA = {
  enabled: true,
  status: "none",
  entitled: false,
  cancelAtPeriodEnd: false,
  currentPeriodEnd: null,
  freeMatchLimit: 50,
  planPriceLabel: "R$ 0,00/mês (simulado)",
};

const ASSINATURA_ATIVA = {
  ...SEM_ASSINATURA,
  status: "active",
  entitled: true,
  currentPeriodEnd: "2027-01-10T12:00:00Z",
};

/**
 * Simula o webhook atrasado: responde "sem assinatura" nos primeiros 6 s contados da primeira consulta
 * interceptada, depois "ativa". Contado por tempo (e não por número de chamadas) porque o dev server do
 * Next roda o efeito duas vezes em StrictMode.
 */
async function delayWebhook(page: Page, activeAfterMs: number) {
  let firstSeen: number | null = null;
  const calls: number[] = [];
  await page.route(SUBSCRIPTION_PATH, async (route) => {
    if (route.request().method() !== "GET") {
      await route.fallback();
      return;
    }
    const now = Date.now();
    firstSeen ??= now;
    calls.push(now);
    const body =
      now - firstSeen >= activeAfterMs ? ASSINATURA_ATIVA : SEM_ASSINATURA;
    const origin = route.request().headers()["origin"] ?? "*";
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      headers: {
        "Access-Control-Allow-Origin": origin,
        "Access-Control-Allow-Headers": "authorization,content-type",
        "Access-Control-Allow-Methods": "GET,OPTIONS",
      },
      body: JSON.stringify(body),
    });
  });
  return calls;
}

test("checkout=sucesso: confirma o pagamento e mostra a assinatura quando o webhook chega", async ({
  browser,
}) => {
  const page = await loggedOrganizer(browser);
  await delayWebhook(page, 6_000);

  await page.goto("/assinatura?checkout=sucesso");

  const confirmando = page.getByTestId("assinatura-confirmando");
  await expect(confirmando).toBeVisible({ timeout: 15_000 });
  await expect(confirmando).toHaveAttribute("role", "status");
  await expect(confirmando).toContainText("Confirmando seu pagamento");
  await expect(page.getByTestId("subscription-subscribe")).toHaveCount(0);

  // A assinatura ativa aparece depois de ~6 s (webhook simulado) e o aviso de confirmação some.
  await expect(page.getByTestId("subscription-active")).toBeVisible({
    timeout: 15_000,
  });
  await expect(page.getByTestId("assinatura-confirmando")).toHaveCount(0);
  await expect(page.getByTestId("subscription-subscribe")).toHaveCount(0);
  await expect(page.getByTestId("subscription-period")).toContainText(
    "Período atual até",
  );
});

test("checkout=cancelado: mostra 'Pagamento não concluído' e mantém o botão Assinar", async ({
  browser,
}) => {
  const page = await loggedOrganizer(browser);
  await page.route(SUBSCRIPTION_PATH, async (route) => {
    if (route.request().method() !== "GET") {
      await route.fallback();
      return;
    }
    const origin = route.request().headers()["origin"] ?? "*";
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      headers: {
        "Access-Control-Allow-Origin": origin,
        "Access-Control-Allow-Headers": "authorization,content-type",
        "Access-Control-Allow-Methods": "GET,OPTIONS",
      },
      body: JSON.stringify(SEM_ASSINATURA),
    });
  });

  await page.goto("/assinatura?checkout=cancelado");

  await expect(page.getByTestId("assinatura-checkout-cancelado")).toHaveText(
    "Pagamento não concluído",
    { timeout: 15_000 },
  );
  await expect(page.getByTestId("subscription-subscribe")).toBeVisible();
  await expect(page.getByTestId("assinatura-confirmando")).toHaveCount(0);
});
