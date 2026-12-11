import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

/**
 * Tester, Fatia (spec 0009, R7, `.plans/0009-match-details-plan.md`):
 * `generateMetadata` de `app/matches/[id]/page.tsx` — Open Graph público para
 * bots de preview. Nunca lança; com preview 200 usa só nome, categoria,
 * data/hora e capa, com URLs absolutas e `robots` noindex; com 404, falha de
 * rede ou id que não é Guid, devolve os metadados genéricos da marca.
 *
 * Limite conhecido: `fetchPreview` tem `"use cache"` + `cacheLife`. Em Vitest
 * a diretiva é só uma string (no-op), então o comportamento de cache (chave,
 * TTL, "erro não é cacheado") NÃO é verificado aqui — só no build/Next real.
 * `next/cache` é mockado apenas para o import não quebrar fora do runtime.
 */

vi.mock("next/cache", () => ({
  cacheLife: vi.fn(),
}));

// O corpo da página (client component) não faz parte do que este teste cobre.
vi.mock("@/app/matches/[id]/match-details-view", () => ({
  MatchDetailsView: () => null,
}));

import { generateMetadata } from "@/app/matches/[id]/page";

const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCCURRENCE_ID = "aaaaaaaa-0000-0000-0000-000000000001";
const SITE_URL = "https://app.fecha11.test";
const GENERIC_TITLE = "Fecha11";
const BRAND_TAGLINE = "Faltou jogador? A gente fecha o time.";

type Params = Parameters<typeof generateMetadata>[0];

// Spec 0013 (A4): `generateMetadata` agora lê `searchParams` (`occurrenceId`),
// então toda chamada precisa passar `searchParams` (Promise no Next 15+).
function paramsFor(
  id: string,
  searchParams: Record<string, string | string[] | undefined> = {},
): Params {
  return {
    params: Promise.resolve({ id }),
    searchParams: Promise.resolve(searchParams),
  } as unknown as Params;
}

function jsonResponse(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

/**
 * Preview completo como o back devolveria, MAIS campos sensíveis/privados:
 * eles não podem aparecer em metadado nenhum (R7).
 */
function previewBody(overrides: Record<string, unknown> = {}) {
  return {
    name: "Pelada da Quarta",
    sportCategoryId: "Futsal",
    startsAt: "2026-12-20T22:00:00+00:00",
    coverImageUrl: "/brand/match-cover-fallback.svg",
    // Não podem vazar para o Open Graph:
    description: "Jogo leve, traga colete.",
    organizerDisplayName: "Rafael M.",
    competitionLevelId: "Recreativo",
    pricePerParticipant: 20,
    neighborhood: "Centro",
    addressStreet: "Rua das Flores, 100",
    latitude: -23.5505199,
    longitude: -46.6333094,
    ...overrides,
  };
}

let fetchMock: ReturnType<typeof vi.fn>;

function genericExpectations(
  metadata: Awaited<ReturnType<typeof generateMetadata>>,
) {
  expect(metadata.title).toBe(GENERIC_TITLE);
  expect(metadata.description).toBe(BRAND_TAGLINE);
  expect(metadata.robots).toEqual({ index: false });
  const og = metadata.openGraph as Record<string, unknown>;
  expect(og.title).toBe(GENERIC_TITLE);
  expect(og.siteName).toBe(GENERIC_TITLE);
}

describe("generateMetadata /matches/[id] (R7)", () => {
  beforeEach(() => {
    vi.stubEnv("SITE_URL", SITE_URL);
    fetchMock = vi.fn();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.unstubAllEnvs();
    vi.restoreAllMocks();
  });

  it("(a) API fora do ar (fetch rejeita) devolve metadados genéricos e não lança", async () => {
    fetchMock.mockRejectedValueOnce(new TypeError("fetch failed"));

    const metadata = await generateMetadata(paramsFor(MATCH_ID));

    genericExpectations(metadata);
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it("(a') timeout (AbortError) também devolve metadados genéricos e não lança", async () => {
    fetchMock.mockRejectedValueOnce(
      new DOMException("The operation was aborted", "TimeoutError"),
    );

    const metadata = await generateMetadata(paramsFor(MATCH_ID));

    genericExpectations(metadata);
  });

  it("(a'') 5xx do back devolve metadados genéricos e não lança", async () => {
    fetchMock.mockResolvedValueOnce(new Response("boom", { status: 500 }));

    const metadata = await generateMetadata(paramsFor(MATCH_ID));

    genericExpectations(metadata);
  });

  it("(b) preview 200 usa nome como título/og:title e categoria · data/hora como descrição", async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse(previewBody()));

    const metadata = await generateMetadata(paramsFor(MATCH_ID));

    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url] = fetchMock.mock.calls[0] as [string];
    expect(String(url)).toContain(`/api/v1/matches/${MATCH_ID}/preview`);

    const og = metadata.openGraph as Record<string, unknown>;
    expect(og.title).toBe("Pelada da Quarta");
    expect(metadata.title).toBe("Pelada da Quarta | Fecha11");

    // Descrição: "Futsal · <data e hora em São Paulo>". 22:00Z = 19:00 em SP,
    // dia 20/12. Sem descrição livre, sem organizador, sem nível/preço/bairro.
    const description = String(metadata.description);
    expect(description.startsWith("Futsal · ")).toBe(true);
    expect(description).toContain("20/12");
    expect(description).toContain("19:00");
    expect(og.description).toBe(description);

    for (const forbidden of [
      "Jogo leve",
      "traga colete",
      "Rafael",
      "Recreativo",
      "Centro",
      "Rua das Flores",
      "-23.5505199",
      "-46.6333094",
      "R$",
    ]) {
      expect(JSON.stringify(metadata)).not.toContain(forbidden);
    }

    expect(metadata.robots).toEqual({ index: false });
  });

  it("(b) og:image e og:url são URLs absolutas (com o SITE_URL)", async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse(previewBody()));

    const metadata = await generateMetadata(paramsFor(MATCH_ID));
    const og = metadata.openGraph as Record<string, unknown>;

    expect(og.images).toEqual([`${SITE_URL}/brand/match-cover-fallback.svg`]);
    expect(og.url).toBe(`${SITE_URL}/matches/${MATCH_ID}`);
    expect(og.type).toBe("website");
    expect(og.siteName).toBe(GENERIC_TITLE);
  });

  // Spec 0013 (A4): `occurrenceId` escolhe a data no preview e entra no og:url.
  it("(occ) occurrenceId válido vai como query para o preview e para o og:url", async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse(previewBody()));

    const metadata = await generateMetadata(
      paramsFor(MATCH_ID, { occurrenceId: OCCURRENCE_ID }),
    );

    const [url] = fetchMock.mock.calls[0] as [string];
    expect(String(url)).toContain(
      `/api/v1/matches/${MATCH_ID}/preview?occurrenceId=${OCCURRENCE_ID}`,
    );
    const og = metadata.openGraph as Record<string, unknown>;
    expect(og.url).toBe(
      `${SITE_URL}/matches/${MATCH_ID}?occurrenceId=${OCCURRENCE_ID}`,
    );
    expect(og.title).toBe("Pelada da Quarta");
  });

  it("(occ) occurrenceId sem valor (array ou vazio) é tratado como ausente", async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse(previewBody()));

    const metadata = await generateMetadata(
      paramsFor(MATCH_ID, { occurrenceId: ["x", "y"] }),
    );

    const [url] = fetchMock.mock.calls[0] as [string];
    expect(String(url)).not.toContain("occurrenceId");
    const og = metadata.openGraph as Record<string, unknown>;
    expect(og.url).toBe(`${SITE_URL}/matches/${MATCH_ID}`);
  });

  it("(occ) og:url aceita Guid válido em maiúsculas (regex sem diferenciar caixa) e leva a data", async () => {
    const upper = OCCURRENCE_ID.toUpperCase();
    fetchMock.mockResolvedValueOnce(jsonResponse(previewBody()));

    const metadata = await generateMetadata(
      paramsFor(MATCH_ID, { occurrenceId: upper }),
    );

    const og = metadata.openGraph as Record<string, unknown>;
    expect(og.url).toBe(
      `${SITE_URL}/matches/${MATCH_ID}?occurrenceId=${upper}`,
    );
  });

  it("(occ) occurrenceId não-Guid devolve genéricos e NÃO chama a API", async () => {
    const metadata = await generateMetadata(
      paramsFor(MATCH_ID, { occurrenceId: "nao-e-um-guid" }),
    );

    genericExpectations(metadata);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("(c) 404 devolve metadados genéricos (inexistente ou cancelada)", async () => {
    fetchMock.mockResolvedValueOnce(
      jsonResponse({ title: "Not Found", status: 404 }, 404),
    );

    const metadata = await generateMetadata(paramsFor(MATCH_ID));

    genericExpectations(metadata);
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it("(d) id que não é Guid devolve genéricos e NÃO chama a API", async () => {
    const metadata = await generateMetadata(paramsFor("nao-e-um-guid"));

    genericExpectations(metadata);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("(d') id vazio ou com caracteres de path não chama a API", async () => {
    await generateMetadata(paramsFor(""));
    await generateMetadata(paramsFor("../admin"));

    expect(fetchMock).not.toHaveBeenCalled();
  });
});
