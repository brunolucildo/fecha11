import { defineConfig, devices } from "@playwright/test";

/**
 * Playwright — Fatia 3 (`.plans/0001-project-foundation-plan.md`).
 *
 * Regra fixa do projeto: E2E sempre com Playwright (`.docs/AGENTS.md`).
 * Primeiro E2E do projeto: caminho feliz da página de health-check
 * (`web/e2e/health.spec.ts`).
 *
 * `webServer` sobe os dois processos necessários — front (`next dev`) e
 * back (`dotnet run` do `Fecha11.Api`) — pensando na Fatia 4 (CI com service
 * container Postgres): lá, o Postgres já estará no ar antes do job rodar
 * este comando, então só falta subir front e back, que é o que este array
 * faz.
 *
 * O que este config NÃO sobe: o Postgres local. Pré-requisito obrigatório
 * para rodar localmente: `docker compose up -d` (raiz do repositório) antes
 * de `npx playwright test` — ver `web/e2e/README.md`.
 */
// Porta do front nos E2E (padrão 3000). Permite rodar a suíte quando a 3000 já
// está ocupada por outro processo, sem reaproveitar um servidor alheio.
const webPort = process.env.E2E_WEB_PORT ?? "3000";
const webOrigin = `http://localhost:${webPort}`;
// Porta da API nos E2E (padrão 5047). Permite subir uma API própria (ex.: 5048) quando a 5047 já
// está ocupada por outro processo (sem reaproveitar um servidor alheio).
const apiPort = process.env.E2E_API_PORT ?? "5047";
const apiOrigin = `http://localhost:${apiPort}`;

export default defineConfig({
  testDir: "./e2e",
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 2 : 0,
  reporter: "html",
  use: {
    baseURL: webOrigin,
    trace: "on-first-retry",
  },
  projects: [
    {
      name: "chromium",
      use: { ...devices["Desktop Chrome"] },
    },
  ],
  webServer: [
    {
      command: `npm run dev -- -p ${webPort}`,
      url: webOrigin,
      reuseExistingServer: !process.env.CI,
      timeout: 120_000,
      env: {
        SITE_URL: webOrigin,
        FRONTEND_URL: webOrigin,
        NEXT_PUBLIC_API_URL: apiOrigin,
        // Mapa falso (sem WebGL nem rede de tiles) — só vale fora de produção.
        NEXT_PUBLIC_MAPS_FAKE: "1",
      },
    },
    {
      // Precisa do Postgres local já no ar (`docker compose up -d` na raiz
      // do repositório) — este comando só sobe o processo do back-end, não
      // o banco.
      command: `dotnet run --project ../src/Api/Fecha11.Api.csproj --urls ${apiOrigin}`,
      url: `${apiOrigin}/api/v1/health`,
      reuseExistingServer: !process.env.CI,
      timeout: 120_000,
      // O back usa FRONTEND_URL para CORS e links de e-mail.
      env: {
        FRONTEND_URL: webOrigin,
        // Gateway de cobrança simulado (spec 0029): liga a assinatura de organizador (limite, destaque e
        // checkout simulado). Só vale em Development. O limite sobe para 50 porque outros specs semeiam mais de
        // 3 partidas por organizador; o spec `organizer-subscription` testa o limite com esse valor.
        Billing__FreeActiveMatchLimit: "50",
        Billing__Provider: "Fake",
        Billing__WebhookSecret: "e2e-webhook-secret",
        Billing__PlanPriceLabel: "R$ 0,00/mês (simulado)",
      },
    },
  ],
});
