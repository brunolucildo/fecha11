import { Suspense } from "react";
import type { Metadata } from "next";
import { cacheLife } from "next/cache";
import { SPORT_CATEGORY_LABELS } from "@/lib/match-reference-data";
import { MatchDetailsView } from "./match-details-view";

/**
 * Rota `/matches/[id]` (spec 0009, `.plans/0009-match-details-plan.md`,
 * Abordagem 5, R4/R7). Servidor: só `generateMetadata` (Open Graph público,
 * lido por bots de preview sem cookie) + o shell. O corpo é um componente
 * cliente (`MatchDetailsView`) que exige sessão: sem sessão, ele nunca busca
 * dado algum (D2 — a rota não entra em `PROTECTED_ROUTE_PREFIXES` do
 * `proxy.ts` justamente para o `<head>` ser acessível a bots).
 *
 * **Cache Components (`cacheComponents: true`):** `params` é dado de
 * requisição e `generateMetadata` não pode lançar nem depender de dado sem
 * cache. A busca ao back fica isolada em `fetchPreview` (`'use cache'` +
 * `cacheLife('minutes')`), chave = `id`; assim o rate limit anônimo do
 * `preview` não é esgotado por bots e o cold start do Render é absorvido.
 * `generateMetadata` em si NÃO usa `'use cache'` (devolve `metadataBase`
 * como `URL`, que o cache não serializa). O `await params` do corpo fica
 * dentro de `Suspense`.
 */

const DEFAULT_SITE_URL = "http://localhost:3000";
const DEFAULT_API_ORIGIN = "http://localhost:5047";
const PREVIEW_TIMEOUT_MS = 5000;
const BRAND_TAGLINE = "Faltou jogador? A gente fecha o time.";
const GENERIC_TITLE = "Fecha11";
const GUID_PATTERN =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

type MatchPreview = {
  name: string;
  sportCategoryId: string;
  startsAt: string;
  coverImageUrl: string;
};

// Só 200 vira valor cacheado; 404 vira `null` (também cacheável: inexistente
// e cancelada respondem igual). Falha de rede/timeout/5xx **lança** — o que
// lança dentro de `'use cache'` não é guardado em cache, então uma queda
// momentânea da API não fica "presa" por minutos.
async function fetchPreview(id: string): Promise<MatchPreview | null> {
  "use cache";
  cacheLife("minutes");

  const apiOrigin = process.env.API_ORIGIN ?? DEFAULT_API_ORIGIN;
  const response = await fetch(
    `${apiOrigin}/api/v1/matches/${encodeURIComponent(id)}/preview`,
    { signal: AbortSignal.timeout(PREVIEW_TIMEOUT_MS) },
  );

  if (response.status === 404) {
    return null;
  }
  if (!response.ok) {
    throw new Error(`preview-${response.status}`);
  }

  return (await response.json()) as MatchPreview;
}

// Nunca lança (R7): falha ou 404 -> `null` -> metadados genéricos da marca.
async function getPreview(id: string): Promise<MatchPreview | null> {
  if (!GUID_PATTERN.test(id)) {
    return null;
  }
  try {
    return await fetchPreview(id);
  } catch {
    return null;
  }
}

const previewDateFormatter = new Intl.DateTimeFormat("pt-BR", {
  weekday: "long",
  day: "2-digit",
  month: "2-digit",
  hour: "2-digit",
  minute: "2-digit",
  timeZone: "America/Sao_Paulo",
});

function resolveSiteUrl(): URL {
  try {
    return new URL(process.env.SITE_URL ?? DEFAULT_SITE_URL);
  } catch {
    return new URL(DEFAULT_SITE_URL);
  }
}

export async function generateMetadata({
  params,
}: PageProps<"/matches/[id]">): Promise<Metadata> {
  const { id } = await params;
  const siteUrl = resolveSiteUrl();
  const preview = await getPreview(id);

  const base: Metadata = {
    metadataBase: siteUrl,
    robots: { index: false },
  };

  if (preview === null) {
    return {
      ...base,
      title: GENERIC_TITLE,
      description: BRAND_TAGLINE,
      openGraph: {
        title: GENERIC_TITLE,
        description: BRAND_TAGLINE,
        url: new URL(`/matches/${encodeURIComponent(id)}`, siteUrl).toString(),
        siteName: GENERIC_TITLE,
        images: [new URL("/icon-512.png", siteUrl).toString()],
      },
    };
  }

  // R7: só nome, categoria, data/hora e capa — nunca descrição, organizador,
  // nível, preço ou localização.
  const category =
    SPORT_CATEGORY_LABELS[preview.sportCategoryId] ?? preview.sportCategoryId;
  const description = `${category} · ${previewDateFormatter.format(new Date(preview.startsAt))}`;
  const title = `${preview.name} | ${GENERIC_TITLE}`;
  // og:image e og:url precisam ser URLs absolutas.
  const imageUrl = new URL(preview.coverImageUrl, siteUrl).toString();
  const pageUrl = new URL(
    `/matches/${encodeURIComponent(id)}`,
    siteUrl,
  ).toString();

  return {
    ...base,
    title,
    description,
    openGraph: {
      title: preview.name,
      description,
      url: pageUrl,
      siteName: GENERIC_TITLE,
      type: "website",
      images: [imageUrl],
    },
  };
}

async function MatchDetailsLoader({
  params,
}: {
  params: PageProps<"/matches/[id]">["params"];
}) {
  const { id } = await params;
  return <MatchDetailsView matchId={id} />;
}

export default function MatchDetailsPage({
  params,
}: PageProps<"/matches/[id]">) {
  return (
    <Suspense
      fallback={
        <main className="flex flex-1 flex-col items-center justify-center bg-background px-6 py-16 text-foreground">
          <p className="text-sm text-muted-foreground">Carregando…</p>
        </main>
      }
    >
      <MatchDetailsLoader params={params} />
    </Suspense>
  );
}
