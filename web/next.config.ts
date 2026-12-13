import type { NextConfig } from "next";

// Porta real do `Fecha11.Api` em desenvolvimento local (mesmo default de
// `NEXT_PUBLIC_API_URL`, ver `lib/api.ts`/`.env.local.example`), mas uma
// variável distinta: `API_ORIGIN` é só server-side (nunca `NEXT_PUBLIC_*`,
// nunca exposta ao bundle do navegador) — usada só aqui, pelo próprio
// Next.js, para saber para onde encaminhar o rewrite abaixo (ADR 0009, item
// 2; `.plans/0003-login-session-protected-routes-plan.md`).
const API_ORIGIN = process.env.API_ORIGIN ?? "http://localhost:5047";

const nextConfig: NextConfig = {
  /* config options here */
  cacheComponents: true,
  // Spec 0009 (R7, `.plans/0009-match-details-plan.md`): só os user agents
  // desta lista recebem as meta tags Open Graph bloqueantes dentro do
  // `<head>`; os demais recebem metadados em streaming. Definir
  // `htmlLimitedBots` SUBSTITUI a lista padrão do Next (docs,
  // `htmlLimitedBots.md`), então o regex abaixo é a cópia de
  // `HTML_LIMITED_BOT_UA_RE` do Next 16.5 (`shared/lib/router/utils/
  // html-bots.js`) com `TelegramBot` acrescentado (fora da lista padrão).
  // Revisar ao atualizar o Next.
  htmlLimitedBots:
    /[\w-]-Google|Google-[\w-]|Chrome-Lighthouse|Slurp|DuckDuckBot|baiduspider|yandex|sogou|bitlybot|tumblr|vkShare|quora link preview|redditbot|ia_archiver|Bingbot|BingPreview|applebot|facebookexternalhit|facebookcatalog|Twitterbot|LinkedInBot|Slackbot|Discordbot|WhatsApp|SkypeUriPreview|Yeti|googleweblight|TelegramBot/i,
  partialPrefetching: true,
  turbopack: {
    rules: {
      "*.css": {
        loaders: ["@tailwindcss/turbopack"],
        as: "*.css",
      },
    },
  },
  async headers() {
    // Spec 0020: o service worker de push e sua lógica nunca ficam em cache
    // do navegador/CDN, para uma correção chegar na próxima verificação.
    return [
      {
        source: "/:file(sw\\.js|sw-logic\\.js)",
        headers: [
          {
            key: "Cache-Control",
            value: "no-cache, no-store, must-revalidate",
          },
          { key: "Service-Worker-Allowed", value: "/" },
        ],
      },
    ];
  },
  async rewrites() {
    // Reescreve só as rotas de sessão (`login`/`refresh`/`logout`/`me`) para
    // o back, fazendo o navegador enxergar tudo como mesma origem — elimina
    // o cookie cross-site (ADR 0009, item 2). `register`/`confirm-email`/
    // `resend-verification` continuam chamando o back direto via
    // `getApiUrl()`/`NEXT_PUBLIC_API_URL`, sem passar por este rewrite.
    //
    // `/api/v1/me/:path*` (spec 0005): endpoints de perfil/preferências
    // exigem o mesmo JWT de sessão enviado via `Authorization: Bearer` pelo
    // `apiFetch` do front — mesmo princípio de mesma-origem do rewrite de
    // `auth` acima, sem o qual o Next devolveria 404 antes de chegar no back.
    //
    // `/api/v1/matches/:path*` (spec 0006, Fatia 3, `.plans/0006-match-creation-plan.md`,
    // "Contratos de resposta/erros") entra pelo mesmo motivo: `MatchesController`
    // exige o token de sessão (`Authorization: Bearer`, anexado por `apiFetch`,
    // `lib/session.ts`) e, no caso de um 401, o retry automático de renovação
    // depende do cookie `fecha11_refresh` de mesma origem.
    return [
      {
        source: "/api/v1/auth/:path*",
        destination: `${API_ORIGIN}/api/v1/auth/:path*`,
      },
      {
        source: "/api/v1/me/:path*",
        destination: `${API_ORIGIN}/api/v1/me/:path*`,
      },
      {
        source: "/api/v1/groups/:path*",
        destination: `${API_ORIGIN}/api/v1/groups/:path*`,
      },
      {
        source: "/api/v1/conversations/:path*",
        destination: `${API_ORIGIN}/api/v1/conversations/:path*`,
      },
      {
        source: "/api/v1/users/:path*",
        destination: `${API_ORIGIN}/api/v1/users/:path*`,
      },
      {
        // Checkout simulado (spec 0029): só responde em Development com o gateway Fake; no back, fora
        // dele, o endpoint não existe (404).
        source: "/api/v1/dev/billing/:path*",
        destination: `${API_ORIGIN}/api/v1/dev/billing/:path*`,
      },
      {
        source: "/api/v1/matches/:path*",
        destination: `${API_ORIGIN}/api/v1/matches/:path*`,
      },
    ];
  },
};

export default nextConfig;
