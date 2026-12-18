import { beforeEach, describe, expect, it, vi } from "vitest";
import type { SharedMatch, SharedMatchResult } from "@/lib/shared-match";

/**
 * Tester (spec 0038, R8, R17): `generateMetadata` de `/p/[code]`. Mocka só a
 * busca (`fetchSharedMatch`, que é o que tocaria a API e o cache do Next) e
 * `next/headers` (importado pela página). Sem rede e sem banco.
 *
 * Cobre: og:description com categoria, data/hora e bairro/cidade (sem rua e
 * CEP); og:url com e sem `occurrenceId`; metadados genéricos para código
 * inexistente, `occurrenceId` inválido e repetido (sem chamar a API); robots
 * noindex; og:image absoluta.
 */

const fetchSharedMatchMock = vi.fn();

vi.mock("@/lib/shared-match", () => ({
  fetchSharedMatch: (...args: unknown[]) => fetchSharedMatchMock(...args),
}));

vi.mock("next/headers", () => ({
  cookies: vi.fn(async () => ({ has: () => false })),
}));

const { generateMetadata } = await import("@/app/p/[code]/page");

const SITE = "https://fecha11.test";
const CODE = "abcdefgh";
const MATCH_ID = "7b9c1d2e-1111-4222-8333-444455556666";
const OCCURRENCE_ID = "aaaaaaaa-0000-0000-0000-000000000001";
const GENERIC_DESCRIPTION = "Faltou jogador? A gente fecha o time.";

function matchFixture(overrides: Partial<SharedMatch> = {}): SharedMatch {
  return {
    matchId: MATCH_ID,
    occurrenceId: OCCURRENCE_ID,
    name: "Pelada da Quarta",
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    startsAt: "2026-12-23T22:00:00Z", // 19:00 em São Paulo
    endsAt: "2026-12-23T23:00:00Z",
    isFree: false,
    pricePerParticipant: 20,
    totalCapacity: 10,
    availableSlots: 3,
    coverImageUrl: "/brand/match-cover-fallback.svg",
    organizerRating: null,
    neighborhood: "Pinheiros",
    city: "São Paulo",
    state: "SP",
    occurrenceStatus: "Active",
    nextOccurrenceId: null,
    // Campos privados que nunca podem aparecer em metadados (R12/R8).
    addressStreet: "Rua Secreta das Flores, 999",
    addressZipCode: "01310100",
    description: "Descrição privada do organizador",
    ...overrides,
  } as SharedMatch;
}

function okResult(overrides: Partial<SharedMatch> = {}): SharedMatchResult {
  return { status: "ok", match: matchFixture(overrides) };
}

type Search = Record<string, string | string[] | undefined>;

async function metadataFor(code: string, searchParams: Search = {}) {
  return generateMetadata({
    params: Promise.resolve({ code }),
    searchParams: Promise.resolve(searchParams),
  } as PageProps<"/p/[code]">);
}

function ogOf(metadata: Awaited<ReturnType<typeof metadataFor>>) {
  const og = metadata.openGraph as Record<string, unknown> | undefined;
  return og ?? {};
}

function firstImage(metadata: Awaited<ReturnType<typeof metadataFor>>) {
  const images = ogOf(metadata).images as unknown[] | undefined;
  return String(images?.[0] ?? "");
}

describe("generateMetadata de /p/[code] (spec 0038, R8, R17)", () => {
  beforeEach(() => {
    vi.stubEnv("SITE_URL", SITE);
    fetchSharedMatchMock.mockReset();
  });

  describe("partida encontrada", () => {
    it("og:title é o nome e title leva a marca", async () => {
      fetchSharedMatchMock.mockResolvedValue(okResult());
      const metadata = await metadataFor(CODE, { occurrenceId: OCCURRENCE_ID });
      expect(metadata.title).toBe("Pelada da Quarta | Fecha11");
      expect(ogOf(metadata).title).toBe("Pelada da Quarta");
    });

    it("og:description tem categoria, data/hora e bairro/cidade", async () => {
      fetchSharedMatchMock.mockResolvedValue(okResult());
      const metadata = await metadataFor(CODE, { occurrenceId: OCCURRENCE_ID });
      const description = String(ogOf(metadata).description);
      expect(description.startsWith("Futsal · ")).toBe(true);
      expect(description).toContain("23/12");
      expect(description).toContain("19:00");
      expect(description).toContain("Pinheiros, São Paulo");
      expect(metadata.description).toBe(description);
    });

    it("og:description não contém rua, CEP nem descrição privada", async () => {
      fetchSharedMatchMock.mockResolvedValue(okResult());
      const metadata = await metadataFor(CODE, { occurrenceId: OCCURRENCE_ID });
      const serialized = JSON.stringify(metadata);
      expect(serialized).not.toContain("Rua Secreta");
      expect(serialized).not.toContain("01310100");
      expect(serialized).not.toContain("01310-100");
      expect(serialized).not.toContain("Descrição privada");
    });

    it("og:description sem bairro mostra só a cidade", async () => {
      fetchSharedMatchMock.mockResolvedValue(okResult({ neighborhood: null }));
      const metadata = await metadataFor(CODE, { occurrenceId: OCCURRENCE_ID });
      const description = String(ogOf(metadata).description);
      expect(description).toContain("São Paulo");
      expect(description).not.toContain("null");
      expect(description).not.toContain("undefined");
    });

    it("og:url com occurrenceId aponta para o link curto da data", async () => {
      fetchSharedMatchMock.mockResolvedValue(okResult());
      const metadata = await metadataFor(CODE, { occurrenceId: OCCURRENCE_ID });
      expect(String(ogOf(metadata).url)).toBe(
        `${SITE}/p/${CODE}?occurrenceId=${OCCURRENCE_ID}`,
      );
      expect(fetchSharedMatchMock).toHaveBeenCalledWith(CODE, OCCURRENCE_ID);
    });

    it("og:url sem occurrenceId aponta para o link curto da partida", async () => {
      fetchSharedMatchMock.mockResolvedValue(okResult());
      const metadata = await metadataFor(CODE);
      expect(String(ogOf(metadata).url)).toBe(`${SITE}/p/${CODE}`);
      expect(fetchSharedMatchMock).toHaveBeenCalledWith(CODE, null);
    });

    it("og:image é absoluta (começa pelo site) e não é a foto do Google", async () => {
      fetchSharedMatchMock.mockResolvedValue(okResult());
      const metadata = await metadataFor(CODE);
      expect(firstImage(metadata)).toBe(
        `${SITE}/brand/match-cover-fallback.svg`,
      );
      expect(firstImage(metadata)).toMatch(/^https:\/\//);
    });

    it("robots é noindex, nofollow", async () => {
      fetchSharedMatchMock.mockResolvedValue(okResult());
      const metadata = await metadataFor(CODE);
      expect(metadata.robots).toEqual({ index: false, follow: false });
    });
  });

  describe("metadados genéricos (sem dado da partida)", () => {
    function expectGeneric(metadata: Awaited<ReturnType<typeof metadataFor>>) {
      expect(metadata.title).toBe("Fecha11");
      expect(metadata.description).toBe(GENERIC_DESCRIPTION);
      expect(ogOf(metadata).title).toBe("Fecha11");
      expect(ogOf(metadata).description).toBe(GENERIC_DESCRIPTION);
      expect(ogOf(metadata).url).toBeUndefined();
      expect(metadata.robots).toEqual({ index: false, follow: false });
      expect(JSON.stringify(metadata)).not.toContain("Pelada da Quarta");
    }

    it("código inexistente (404) cai em metadados genéricos", async () => {
      fetchSharedMatchMock.mockResolvedValue({ status: "not-found" });
      expectGeneric(await metadataFor(CODE));
    });

    it("código antigo ou substituído (mesmo 404) cai em metadados genéricos", async () => {
      fetchSharedMatchMock.mockResolvedValue({ status: "not-found" });
      expectGeneric(await metadataFor(CODE, { occurrenceId: OCCURRENCE_ID }));
    });

    it("erro de rede ou 429 também cai em metadados genéricos", async () => {
      fetchSharedMatchMock.mockResolvedValueOnce({ status: "error" });
      expectGeneric(await metadataFor(CODE));
      fetchSharedMatchMock.mockResolvedValueOnce({ status: "rate-limited" });
      expectGeneric(await metadataFor(CODE));
    });

    it("occurrenceId inválido (não é GUID) vira genérico e não chama a API", async () => {
      fetchSharedMatchMock.mockResolvedValue(okResult());
      expectGeneric(await metadataFor(CODE, { occurrenceId: "nao-e-guid" }));
      expect(fetchSharedMatchMock).not.toHaveBeenCalled();
    });

    it("occurrenceId vazio vira genérico e não chama a API", async () => {
      fetchSharedMatchMock.mockResolvedValue(okResult());
      expectGeneric(await metadataFor(CODE, { occurrenceId: "" }));
      expect(fetchSharedMatchMock).not.toHaveBeenCalled();
    });

    it("occurrenceId repetido (array) vira genérico e não chama a API", async () => {
      fetchSharedMatchMock.mockResolvedValue(okResult());
      expectGeneric(
        await metadataFor(CODE, {
          occurrenceId: [OCCURRENCE_ID, OCCURRENCE_ID],
        }),
      );
      expect(fetchSharedMatchMock).not.toHaveBeenCalled();
    });

    it("código com formato inválido vira genérico e não chama a API", async () => {
      fetchSharedMatchMock.mockResolvedValue(okResult());
      expectGeneric(await metadataFor("x"));
      expect(fetchSharedMatchMock).not.toHaveBeenCalled();
    });
  });
});
