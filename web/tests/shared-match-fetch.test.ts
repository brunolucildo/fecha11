import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fetchSharedMatch } from "@/lib/shared-match";

/**
 * Tester, Fatia 5/6 (R3, R5, R13): `fetchSharedMatch` nunca lança; entrada
 * mal formada não chama a API; a chamada é anônima (sem cookie nem
 * Authorization). `next/cache` é mockado: `cacheLife` não existe fora do
 * runtime do Next, e a diretiva `"use cache"` é só uma string no Vitest
 * (sem cache real, então cada chamada vai ao `fetch`).
 */

vi.mock("next/cache", () => ({
  cacheLife: vi.fn(),
}));

const CODE = "abcdefgh";
const GUID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";

const SHARED = {
  matchId: "7b9c1d2e-1111-4222-8333-444455556666",
  occurrenceId: GUID,
  name: "Pelada da Quarta",
  sportCategoryId: "futsal",
  competitionLevelId: "amador",
  startsAt: "2026-12-23T22:00:00Z",
  endsAt: "2026-12-23T23:00:00Z",
  isFree: true,
  pricePerParticipant: null,
  totalCapacity: 10,
  availableSlots: 4,
  coverImageUrl: "",
  organizerRating: null,
  neighborhood: "Pinheiros",
  city: "São Paulo",
  state: "SP",
  occurrenceStatus: "Active" as const,
  nextOccurrenceId: null,
};

const fetchMock = vi.fn();

beforeEach(() => {
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("fetchSharedMatch (lib/shared-match.ts)", () => {
  it.each([
    ["código com 7 caracteres", "abcdefg"],
    ["código com símbolo proibido", "abcdef0g"],
    ["código vazio", ""],
  ])("%s → not-found sem chamar fetch", async (_label, code) => {
    const result = await fetchSharedMatch(code);
    expect(result).toEqual({ status: "not-found" });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("occurrenceId mal formado → not-found sem chamar fetch", async () => {
    const result = await fetchSharedMatch(CODE, "abc");
    expect(result).toEqual({ status: "not-found" });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("200 → ok com o objeto da API", async () => {
    fetchMock.mockResolvedValue(
      new Response(JSON.stringify(SHARED), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      }),
    );
    const result = await fetchSharedMatch(CODE);
    expect(result).toEqual({ status: "ok", match: SHARED });
  });

  it("404 → not-found", async () => {
    fetchMock.mockResolvedValue(new Response("", { status: 404 }));
    expect(await fetchSharedMatch(CODE)).toEqual({ status: "not-found" });
  });

  it("429 → rate-limited", async () => {
    fetchMock.mockResolvedValue(new Response("", { status: 429 }));
    expect(await fetchSharedMatch(CODE)).toEqual({ status: "rate-limited" });
  });

  it("500 → error, sem lançar", async () => {
    fetchMock.mockResolvedValue(new Response("", { status: 500 }));
    expect(await fetchSharedMatch(CODE)).toEqual({ status: "error" });
  });

  it("falha de rede → error, sem lançar", async () => {
    fetchMock.mockRejectedValue(new TypeError("Failed to fetch"));
    expect(await fetchSharedMatch(CODE)).toEqual({ status: "error" });
  });

  it("chama /api/v1/matches/share/<código> sem occurrenceId quando não informado", async () => {
    fetchMock.mockResolvedValue(new Response("", { status: 404 }));
    await fetchSharedMatch(CODE);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const url = String(fetchMock.mock.calls[0][0]);
    expect(url).toContain(`/api/v1/matches/share/${CODE}`);
    expect(url).not.toContain("occurrenceId");
  });

  it("inclui occurrenceId na query quando informado", async () => {
    fetchMock.mockResolvedValue(new Response("", { status: 404 }));
    await fetchSharedMatch(CODE, GUID);
    const url = String(fetchMock.mock.calls[0][0]);
    expect(url).toContain(`/api/v1/matches/share/${CODE}`);
    expect(url).toContain(`occurrenceId=${GUID}`);
  });

  it("normaliza o código (maiúsculas e espaços) antes de chamar a API", async () => {
    fetchMock.mockResolvedValue(new Response("", { status: 404 }));
    await fetchSharedMatch("  ABCDEFGH ");
    expect(String(fetchMock.mock.calls[0][0])).toContain(
      `/api/v1/matches/share/${CODE}`,
    );
  });

  it("não envia cookie nem Authorization (chamada anônima)", async () => {
    fetchMock.mockResolvedValue(new Response("", { status: 404 }));
    await fetchSharedMatch(CODE, GUID);
    const init = (fetchMock.mock.calls[0][1] ?? {}) as RequestInit;
    expect(init.credentials === undefined || init.credentials === "omit").toBe(
      true,
    );
    const headers = new Headers(init.headers ?? {});
    expect(headers.has("cookie")).toBe(false);
    expect(headers.has("authorization")).toBe(false);
  });
});
