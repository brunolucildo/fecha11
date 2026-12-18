import { Suspense } from "react";
import { cookies } from "next/headers";
import type { Metadata } from "next";
import { PublicMatchSkeleton } from "@/components/public-match-skeleton";
import {
  isValidOccurrenceId,
  isValidShareCode,
  normalizeShareCode,
} from "@/lib/share";
import { SPORT_CATEGORY_LABELS } from "@/lib/match-reference-data";
import { fetchSharedMatch } from "@/lib/shared-match";
import { PublicMatchView } from "./public-match-view";

/**
 * Rota pública `/p/[code]` (spec 0038, R2, R4, R6, R7, R15, R16). Servidor:
 * `generateMetadata` (Open Graph para bots de preview, sem cookie) + shell com
 * `Suspense`. A busca usa `fetchSharedMatch` (anônima e cacheada por código +
 * data); `params`/`searchParams` só são lidos dentro de `Suspense` e de
 * `generateMetadata`. Código e data são validados antes de chamar a API.
 * O loader lê só a presença do cookie `fecha11_refresh` (dentro de `Suspense`,
 * nunca em `generateMetadata`); o cliente decide: sem cookie mostra o público,
 * com cookie espera a sessão e leva o logado ao detalhe.
 */

const REFRESH_TOKEN_COOKIE_NAME = "fecha11_refresh";
const DEFAULT_SITE_URL = "http://localhost:3000";
const BRAND_TAGLINE = "Faltou jogador? A gente fecha o time.";
const GENERIC_TITLE = "Fecha11";

const dateFormatter = new Intl.DateTimeFormat("pt-BR", {
  weekday: "long",
  day: "2-digit",
  month: "2-digit",
  hour: "2-digit",
  minute: "2-digit",
  timeZone: "America/Sao_Paulo",
});

type OccurrenceParam =
  { kind: "none" } | { kind: "valid"; id: string } | { kind: "invalid" };

/**
 * Leitura única de `?occurrenceId=` (metadados e carregador): ausente é
 * `none`; presente e inválido (não-GUID, vazio ou repetido) é `invalid`, que
 * vira not-found/metadados genéricos, nunca a data padrão.
 */
function readOccurrenceParam(
  value: string | string[] | undefined,
): OccurrenceParam {
  if (value === undefined) {
    return { kind: "none" };
  }
  return typeof value === "string" && isValidOccurrenceId(value)
    ? { kind: "valid", id: value }
    : { kind: "invalid" };
}

function resolveSiteUrl(): URL {
  try {
    return new URL(process.env.SITE_URL ?? DEFAULT_SITE_URL);
  } catch {
    return new URL(DEFAULT_SITE_URL);
  }
}

function buildPagePath(code: string, occurrenceId: string | null): string {
  const base = `/p/${encodeURIComponent(code)}`;
  return occurrenceId === null
    ? base
    : `${base}?occurrenceId=${encodeURIComponent(occurrenceId)}`;
}

export async function generateMetadata({
  params,
  searchParams,
}: PageProps<"/p/[code]">): Promise<Metadata> {
  const code = normalizeShareCode((await params).code);
  const occurrence = readOccurrenceParam((await searchParams).occurrenceId);
  const occurrenceId = occurrence.kind === "valid" ? occurrence.id : null;
  const siteUrl = resolveSiteUrl();
  const base: Metadata = {
    metadataBase: siteUrl,
    robots: { index: false, follow: false },
  };

  const result =
    isValidShareCode(code) && occurrence.kind !== "invalid"
      ? await fetchSharedMatch(code, occurrenceId)
      : null;

  if (result === null || result.status !== "ok") {
    return {
      ...base,
      title: GENERIC_TITLE,
      description: BRAND_TAGLINE,
      openGraph: {
        title: GENERIC_TITLE,
        description: BRAND_TAGLINE,
        siteName: GENERIC_TITLE,
        images: [new URL("/icon-512.png", siteUrl).toString()],
      },
    };
  }

  // Só nome, data, bairro e cidade: nunca rua, número ou CEP.
  const match = result.match;
  const place = [match.neighborhood, match.city]
    .filter((part): part is string => Boolean(part && part.trim()))
    .join(", ");
  const when = dateFormatter.format(new Date(match.startsAt));
  const category =
    SPORT_CATEGORY_LABELS[match.sportCategoryId] ?? match.sportCategoryId;
  const description = [category, when, place]
    .filter((part) => part !== "")
    .join(" · ");

  return {
    ...base,
    title: `${match.name} | ${GENERIC_TITLE}`,
    description,
    openGraph: {
      title: match.name,
      description,
      url: new URL(buildPagePath(code, occurrenceId), siteUrl).toString(),
      siteName: GENERIC_TITLE,
      type: "website",
      images: [new URL(match.coverImageUrl, siteUrl).toString()],
    },
  };
}

async function PublicMatchLoader({
  params,
  searchParams,
}: {
  params: PageProps<"/p/[code]">["params"];
  searchParams: PageProps<"/p/[code]">["searchParams"];
}) {
  const code = normalizeShareCode((await params).code);
  const occurrence = readOccurrenceParam((await searchParams).occurrenceId);
  const occurrenceId = occurrence.kind === "valid" ? occurrence.id : null;
  const result =
    !isValidShareCode(code) || occurrence.kind === "invalid"
      ? ({ status: "not-found" } as const)
      : await fetchSharedMatch(code, occurrenceId);

  // Só a presença do cookie de sessão; o valor nunca é lido.
  const hasSessionCookie = (await cookies()).has(REFRESH_TOKEN_COOKIE_NAME);

  return (
    <PublicMatchView
      key={`${code}:${occurrenceId ?? "default"}`}
      code={code}
      occurrenceId={occurrenceId}
      result={result}
      hasSessionCookie={hasSessionCookie}
    />
  );
}

export default function PublicMatchPage({
  params,
  searchParams,
}: PageProps<"/p/[code]">) {
  return (
    <Suspense fallback={<PublicMatchSkeleton />}>
      <PublicMatchLoader params={params} searchParams={searchParams} />
    </Suspense>
  );
}
