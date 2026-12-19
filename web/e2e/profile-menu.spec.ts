import {
  expect,
  test,
  type APIRequestContext,
  type Page,
} from "@playwright/test";

/**
 * E2E do menu do perfil (spec 0037, Fatias 4 e 5,
 * `.plans/0037-profile-menu-sections-plan.md`): front real -> back real ->
 * banco real, sem mock. Usuário verificado criado uma vez no `beforeAll`
 * (cadastro pela UI, confirmação e login pela API) e cada teste entra pela UI.
 *
 * Cobre R1, R2, R3, R6, R8, R9, R10 e R11 em 390x844 (celular, barra inferior)
 * e 1280x800 (desktop, barra superior):
 * - `/perfil` mostra o menu "Minha conta" + "Atalhos";
 * - cada item de "Minha conta" abre a sua tela com `<h1>` e Voltar que retorna a `/perfil`;
 * - alvo de toque de pelo menos 44 px nos itens do menu;
 * - Tab chega ao Voltar antes do conteúdo em cada subtela;
 * - item "Perfil" da navegação global marcado nas subtelas;
 * - "Assinatura" aparece com a cobrança ligada (a API do E2E roda com `Billing__Provider=Fake`,
 *   ver `playwright.config.ts`).
 *
 * Asserções por `getByTestId` (modo estrito). `toBeVisible`/`toBeInViewport`/`boundingBox`
 * medem o CSS real (Tailwind), o que o Vitest (jsdom) não faz.
 */

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5047";
const PASSWORD = "Senha@123";
const FULL_NAME = "Alexandre Organizador de Teste";

const MIN_TOUCH_PX = 44;

/** Itens de "Minha conta" e a tela que cada um abre (`ProfileSubpage`). */
const CONTA_SUBPAGES = [
  {
    testId: "perfil-foto-link",
    href: "/perfil/foto",
    heading: "Foto de perfil",
  },
  {
    testId: "perfil-dados-link",
    href: "/perfil/dados",
    heading: "Dados pessoais",
  },
  {
    testId: "perfil-preferencias-link",
    href: "/perfil/preferencias",
    heading: "Preferências esportivas",
  },
] as const;

/** Todos os itens do menu com alvo de toque (conta + atalhos + assinatura). */
const MENU_TESTIDS = [
  "perfil-foto-link",
  "perfil-dados-link",
  "perfil-preferencias-link",
  "trocar-senha-link",
  "assinatura-link",
  "minhas-partidas-link",
  "criar-partida-link",
  "grupos-link",
  "mensagens-link",
  "explorar-link",
] as const;

test.describe.configure({ mode: "serial", timeout: 180_000 });

function uniqueEmail() {
  return `menu-perfil-${Date.now()}-${Math.random().toString(36).slice(2)}@example.com`;
}

async function registerViaUi(page: Page, email: string) {
  await page.goto("/cadastro");
  await page.getByLabel("Nome completo").fill(FULL_NAME);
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
  await expect(page.getByTestId("perfil-display-name")).toBeVisible();
}

/**
 * Anda pelo foco com Tab (a partir do início da página) até `testId` e devolve a
 * sequência de `data-testid` (ou tag) dos elementos focados, na ordem em que receberam foco.
 */
async function tabSequenceUntil(
  page: Page,
  testId: string,
  max = 80,
): Promise<string[]> {
  const sequence: string[] = [];
  for (let presses = 1; presses <= max; presses++) {
    await page.keyboard.press("Tab");
    const label = await page.evaluate(() => {
      const el = document.activeElement;
      if (!el) return "";
      return el.getAttribute("data-testid") ?? el.tagName.toLowerCase();
    });
    sequence.push(label);
    if (label === testId) {
      return sequence;
    }
  }
  throw new Error(`Tab não alcançou ${testId} em ${max} toques`);
}

test.describe("menu do perfil (spec 0037)", () => {
  let email: string;

  test.beforeAll(async ({ browser }) => {
    email = uniqueEmail();
    const context = await browser.newContext();
    const page = await context.newPage();
    await registerViaUi(page, email);
    await confirmViaApi(context.request, email);
    await context.close();
  });

  test.describe("celular 390x844", () => {
    test.use({ viewport: { width: 390, height: 844 } });

    test("/perfil mostra o menu com Minha conta e Atalhos, e os itens de Minha conta ficam à vista", async ({
      page,
    }) => {
      await loginViaUi(page, email);

      const nav = page.getByRole("navigation", { name: "Menu do perfil" });
      await expect(nav).toBeVisible();
      await expect(
        nav.getByRole("heading", { level: 2, name: "Minha conta" }),
      ).toBeVisible();
      await expect(
        nav.getByRole("heading", { level: 2, name: "Atalhos" }),
      ).toBeVisible();

      await expect(page.getByTestId("perfil-foto-link")).toBeInViewport();
      await expect(page.getByTestId("perfil-dados-link")).toBeInViewport();
      await expect(
        page.getByTestId("perfil-preferencias-link"),
      ).toBeInViewport();
    });

    test("nome longo ocupa até duas linhas no cabeçalho (line-clamp-2) e o e-mail continua visível", async ({
      page,
    }) => {
      await loginViaUi(page, email);

      const title = page.getByRole("heading", { level: 1 });
      await expect(title).toHaveText(FULL_NAME);
      await expect(title).toHaveClass(/line-clamp-2/);
      const box = await title.boundingBox();
      expect(box, "h1 precisa ter caixa").not.toBeNull();
      // Até duas linhas de 32 px (text-[32px]) com line-height ~1: nunca mais que ~2 linhas de altura.
      expect(box!.height).toBeLessThanOrEqual(32 * 1.25 * 2 + 4);
      await expect(page.getByTestId("perfil-email")).toBeVisible();
      await expect(page.getByTestId("perfil-id")).toBeAttached();
    });

    test("cada item de Minha conta abre a sua tela, com h1 e Voltar que retorna a /perfil", async ({
      page,
    }) => {
      await loginViaUi(page, email);

      for (const item of CONTA_SUBPAGES) {
        await page.goto("/perfil");
        await expect(page.getByTestId(item.testId)).toBeVisible();
        await page.getByTestId(item.testId).click();

        await expect(page).toHaveURL(item.href, { timeout: 15_000 });
        await expect(
          page.getByRole("heading", { level: 1, name: item.heading }),
        ).toBeVisible();
        const back = page.getByTestId("perfil-voltar-link");
        await expect(back).toBeVisible();
        await expect(back).toHaveAttribute("href", "/perfil");

        await back.click();
        await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
        await expect(
          page.getByRole("navigation", { name: "Menu do perfil" }),
        ).toBeVisible();
      }
    });

    test("itens do menu têm alvo de toque de pelo menos 44 px", async ({
      page,
    }) => {
      await loginViaUi(page, email);
      await expect(page.getByTestId("explorar-link")).toBeVisible();

      for (const testId of MENU_TESTIDS) {
        const link = page.getByTestId(testId);
        await expect(link, testId).toBeVisible();
        const box = await link.boundingBox();
        expect(box, testId).not.toBeNull();
        expect(box!.height, `${testId} altura`).toBeGreaterThanOrEqual(
          MIN_TOUCH_PX,
        );
        expect(box!.width, `${testId} largura`).toBeGreaterThanOrEqual(
          MIN_TOUCH_PX,
        );
      }
    });

    test("Tab chega a Voltar antes de qualquer conteúdo em cada subtela", async ({
      page,
    }) => {
      await loginViaUi(page, email);

      for (const item of CONTA_SUBPAGES) {
        await page.goto(item.href);
        await expect(
          page.getByRole("heading", { level: 1, name: item.heading }),
        ).toBeVisible();
        // Foco começa no documento, fora de qualquer campo.
        await page.evaluate(() => {
          (document.activeElement as HTMLElement | null)?.blur();
        });

        const sequence = await tabSequenceUntil(page, "perfil-voltar-link");
        const backIndex = sequence.indexOf("perfil-voltar-link");

        // Nenhum elemento de conteúdo (depois do h1) recebeu foco antes do Voltar.
        const firstContentFocus = await page.evaluate(() => {
          const h1 = document.querySelector("h1");
          return h1
            ? Array.from(
                document.querySelectorAll(
                  "input, select, textarea, button, a[href]",
                ),
              )
                .filter(
                  (el) =>
                    h1.compareDocumentPosition(el) &
                    Node.DOCUMENT_POSITION_FOLLOWING,
                )
                .map(
                  (el) =>
                    el.getAttribute("data-testid") ?? el.tagName.toLowerCase(),
                )
            : [];
        });
        const contentTestIds = new Set(firstContentFocus);
        for (const seen of sequence.slice(0, backIndex)) {
          expect(
            contentTestIds.has(seen),
            `${item.href}: ${seen} recebeu foco antes do Voltar`,
          ).toBeFalsy();
        }
        expect(
          backIndex,
          `${item.href}: Voltar alcançado`,
        ).toBeGreaterThanOrEqual(0);
      }
    });

    test("item Perfil da navegação global fica marcado nas subtelas", async ({
      page,
    }) => {
      await loginViaUi(page, email);

      for (const item of CONTA_SUBPAGES) {
        await page.goto(item.href);
        await expect(
          page.getByRole("heading", { level: 1, name: item.heading }),
        ).toBeVisible();
        await expect(
          page.getByTestId("nav-bottom-item-perfil"),
        ).toHaveAttribute("aria-current", "page");
        await expect(page.getByTestId("nav-top-item-perfil")).toHaveAttribute(
          "aria-current",
          "page",
        );
      }
    });

    test("Assinatura aparece no menu com a cobrança ligada e leva a /assinatura", async ({
      page,
    }) => {
      // A API do E2E sobe com `Billing__Provider=Fake` (playwright.config.ts): cobrança ligada.
      await loginViaUi(page, email);

      const subscription = page.getByTestId("assinatura-link");
      await expect(subscription).toBeVisible();
      await expect(subscription).toHaveAttribute("href", "/assinatura");
      await expect(subscription).toHaveText(/Assinatura de organizador/);
      await expect(
        page.getByTestId("perfil-menu-conta").getByTestId("assinatura-link"),
      ).toBeVisible();
    });

    test("atalhos do bloco Atalhos apontam para os destinos reais", async ({
      page,
    }) => {
      await loginViaUi(page, email);

      const atalhos = page.getByTestId("perfil-menu-atalhos");
      await expect(atalhos.getByTestId("minhas-partidas-link")).toHaveAttribute(
        "href",
        "/minhas-partidas",
      );
      await expect(atalhos.getByTestId("criar-partida-link")).toHaveAttribute(
        "href",
        "/partidas/criar",
      );
      await expect(atalhos.getByTestId("grupos-link")).toHaveAttribute(
        "href",
        "/grupos",
      );
      await expect(atalhos.getByTestId("mensagens-link")).toHaveAttribute(
        "href",
        "/mensagens",
      );
      await expect(atalhos.getByTestId("explorar-link")).toHaveAttribute(
        "href",
        "/explorar",
      );
    });
  });

  test.describe("desktop 1280x800", () => {
    test.use({ viewport: { width: 1280, height: 800 } });

    test("/perfil mostra o menu e cada item de Minha conta abre a tela com Voltar", async ({
      page,
    }) => {
      await loginViaUi(page, email);

      await expect(
        page.getByRole("navigation", { name: "Menu do perfil" }),
      ).toBeVisible();
      await expect(page.getByTestId("perfil-menu-conta")).toBeVisible();
      await expect(page.getByTestId("perfil-menu-atalhos")).toBeVisible();

      for (const item of CONTA_SUBPAGES) {
        await page.goto("/perfil");
        await page.getByTestId(item.testId).click();
        await expect(page).toHaveURL(item.href, { timeout: 15_000 });
        await expect(
          page.getByRole("heading", { level: 1, name: item.heading }),
        ).toBeVisible();
        await expect(page.getByTestId("nav-top-item-perfil")).toHaveAttribute(
          "aria-current",
          "page",
        );
        await page.getByTestId("perfil-voltar-link").click();
        await expect(page).toHaveURL("/perfil", { timeout: 15_000 });
      }
    });
  });
});
