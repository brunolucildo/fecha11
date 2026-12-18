import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  buildShareText,
  buildShareUrl,
  buildTelegramUrl,
  buildWhatsAppUrl,
  isValidOccurrenceId,
  isValidShareCode,
  normalizeShareCode,
  regenerateShareCode,
  SHARE_TAGLINE,
} from "@/lib/share";

/**
 * Tester, Fatia 5 de `.plans/0038-shareable-match-link-plan.md` (R11, R12):
 * validação e normalização do código, URL curta, texto compartilhado (sem
 * rua/número/nome de pessoa), codificação de WhatsApp/Telegram e
 * `regenerateShareCode` (mensagens por código de erro).
 */

const apiFetch = vi.fn();
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetch(...args),
}));

const GUID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const MATCH_ID = "7b9c1d2e-1111-4222-8333-444455556666";
const STARTS_AT = "2026-12-23T22:00:00Z"; // quarta, 19:00 em Brasília (UTC-3)

const problem = (status: number, type: string) =>
  new Response(
    JSON.stringify({ type: `https://fecha11.app/errors/${type}`, status }),
    { status, headers: { "Content-Type": "application/problem+json" } },
  );

describe("validação do código curto (lib/share.ts)", () => {
  it("aceita um código válido de 8 caracteres do alfabeto", () => {
    expect(isValidShareCode("abcdefgh")).toBe(true);
    expect(isValidShareCode("k7mq2xr9")).toBe(true);
  });

  it.each([
    ["vazio", ""],
    ["7 caracteres", "abcdefg"],
    ["9 caracteres", "abcdefghj"],
    ["maiúscula não normalizada", "ABCDEFGH"],
    ["zero (0)", "abcdef0g"],
    ["letra o", "abcdefgo"],
    ["um (1)", "abcdef1g"],
    ["letra l", "abcdefgl"],
    ["letra i", "abcdefgi"],
    ["espaço", "abcdef g"],
    ["símbolo", "abcdef-g"],
  ])("rejeita %s", (_label, code) => {
    expect(isValidShareCode(code)).toBe(false);
  });

  it("normalizeShareCode remove espaços das pontas e põe em minúsculas", () => {
    expect(normalizeShareCode("  ABCDefgh ")).toBe("abcdefgh");
    expect(isValidShareCode(normalizeShareCode(" ABCDEFGH "))).toBe(true);
  });

  it("isValidOccurrenceId aceita GUID e rejeita texto qualquer", () => {
    expect(isValidOccurrenceId(GUID)).toBe(true);
    expect(isValidOccurrenceId("abc")).toBe(false);
    expect(isValidOccurrenceId("")).toBe(false);
  });
});

describe("buildShareUrl", () => {
  it("monta <origem>/p/<código> sem occurrenceId", () => {
    expect(
      buildShareUrl({ origin: "https://fecha11.app", shareCode: "abcdefgh" }),
    ).toBe("https://fecha11.app/p/abcdefgh");
  });

  it("acrescenta ?occurrenceId= quando informado", () => {
    expect(
      buildShareUrl({
        origin: "https://fecha11.app",
        shareCode: "abcdefgh",
        occurrenceId: GUID,
      }),
    ).toBe(`https://fecha11.app/p/abcdefgh?occurrenceId=${GUID}`);
  });

  it("não duplica a barra quando a origem termina em /", () => {
    expect(
      buildShareUrl({ origin: "https://fecha11.app/", shareCode: "abcdefgh" }),
    ).toBe("https://fecha11.app/p/abcdefgh");
    expect(
      buildShareUrl({
        origin: "http://localhost:3000///",
        shareCode: "abcdefgh",
      }),
    ).toBe("http://localhost:3000/p/abcdefgh");
  });

  it("nunca carrega rua, CEP, latitude ou longitude", () => {
    const url = buildShareUrl({
      origin: "https://fecha11.app",
      shareCode: "abcdefgh",
      occurrenceId: GUID,
    });
    expect(url).not.toMatch(/rua|cep|lat|lng|longitude|latitude|\d{5}-\d{3}/i);
  });
});

describe("buildShareText (R12)", () => {
  const url = "https://fecha11.app/p/abcdefgh";

  it("tem nome, data/hora em Brasília, bairro, cidade, link e tagline", () => {
    const text = buildShareText({
      name: "Pelada da Quarta",
      startsAt: STARTS_AT,
      neighborhood: "Pinheiros",
      city: "São Paulo",
      url,
    });
    expect(text).toContain("Pelada da Quarta");
    expect(text).toMatch(/23\/12/);
    expect(text).toMatch(/19:00/);
    expect(text).toMatch(/quarta-feira/i);
    expect(text).toContain("Pinheiros, São Paulo");
    expect(text).toContain(url);
    expect(text).toContain(SHARE_TAGLINE);
  });

  it("omite a linha de local quando bairro e cidade estão vazios", () => {
    const text = buildShareText({
      name: "Pelada da Quarta",
      startsAt: STARTS_AT,
      neighborhood: null,
      city: "  ",
      url,
    });
    // A linha de data tem vírgulas próprias; a de local não deve existir.
    expect(text).not.toContain("Pinheiros");
    expect(text).not.toContain("São Paulo");
    expect(text.split("\n")).toHaveLength(5);
    expect(text).toContain(url);
  });

  it("aceita só cidade", () => {
    const text = buildShareText({
      name: "Pelada",
      startsAt: STARTS_AT,
      city: "Campinas",
    });
    expect(text).toContain("Campinas");
  });

  it("sem url, não inclui link (usado no texto do Telegram)", () => {
    const text = buildShareText({
      name: "Pelada da Quarta",
      startsAt: STARTS_AT,
      neighborhood: "Pinheiros",
      city: "São Paulo",
    });
    expect(text).not.toContain("http");
    expect(text).toContain(SHARE_TAGLINE);
  });

  it("não contém rua nem número, mesmo quando o nome traz um", () => {
    const text = buildShareText({
      name: "Pelada da Quarta",
      startsAt: STARTS_AT,
      neighborhood: "Pinheiros",
      city: "São Paulo",
      url,
    });
    expect(text).not.toMatch(/Rua |Avenida |\d{5}-\d{3}/);
    const placeLine = text
      .split("\n")
      .find((line) => line.includes("Pinheiros"));
    expect(placeLine).toBe("Pinheiros, São Paulo");
  });
});

describe("URLs de WhatsApp e Telegram", () => {
  const text = "Pelada & Co? #1 ação\nlinha 2 + 100%";
  const url = "https://fecha11.app/p/abcdefgh?occurrenceId=" + GUID;

  it("WhatsApp: wa.me com o texto inteiro codificado", () => {
    const href = buildWhatsAppUrl(text);
    expect(href.startsWith("https://wa.me/?text=")).toBe(true);
    expect(href).toBe(`https://wa.me/?text=${encodeURIComponent(text)}`);
    expect(new URL(href).searchParams.get("text")).toBe(text);
    expect(href).not.toContain(" ");
    expect(href).toContain("%26");
    expect(href).toContain("%3F");
    expect(href).toContain("%23");
  });

  it("Telegram: t.me/share/url com url e texto separados e codificados", () => {
    const href = buildTelegramUrl(url, text);
    const parsed = new URL(href);
    expect(`${parsed.origin}${parsed.pathname}`).toBe("https://t.me/share/url");
    expect(parsed.searchParams.get("url")).toBe(url);
    expect(parsed.searchParams.get("text")).toBe(text);
    expect(href).not.toContain(" ");
  });

  it("codifica acentos corretamente", () => {
    const href = buildWhatsAppUrl("Vaga só hoje às 19h");
    expect(new URL(href).searchParams.get("text")).toBe("Vaga só hoje às 19h");
  });
});

describe("regenerateShareCode (R18, mensagens por erro)", () => {
  beforeEach(() => {
    apiFetch.mockReset();
  });

  it("200 → ok com o novo shareCode, chamando POST no caminho do organizador", async () => {
    apiFetch.mockResolvedValue(
      new Response(JSON.stringify({ shareCode: "zyxwvuts" }), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      }),
    );
    const result = await regenerateShareCode(MATCH_ID);
    expect(result).toEqual({ ok: true, shareCode: "zyxwvuts" });
    expect(apiFetch).toHaveBeenCalledWith(
      `/api/v1/matches/${MATCH_ID}/share-code/regenerate`,
      { method: "POST" },
    );
  });

  it("403 → mensagem de só o organizador", async () => {
    apiFetch.mockResolvedValue(problem(403, "not-organizer"));
    const result = await regenerateShareCode(MATCH_ID);
    expect(result).toMatchObject({ ok: false, code: "not-organizer" });
    if (!result.ok) {
      expect(result.message).toMatch(/organiza/i);
    }
  });

  it("404 → mensagem de partida não encontrada", async () => {
    apiFetch.mockResolvedValue(problem(404, "match-not-found"));
    const result = await regenerateShareCode(MATCH_ID);
    expect(result).toMatchObject({ ok: false, code: "match-not-found" });
    if (!result.ok) {
      expect(result.message).toBe("Partida não encontrada.");
    }
  });

  it("409 → mensagem de partida cancelada", async () => {
    apiFetch.mockResolvedValue(problem(409, "match-cancelled"));
    const result = await regenerateShareCode(MATCH_ID);
    expect(result).toMatchObject({ ok: false, code: "match-cancelled" });
    if (!result.ok) {
      expect(result.message).toMatch(/cancelada/i);
    }
  });

  it("429 → mensagem de limite que menciona instantes", async () => {
    apiFetch.mockResolvedValue(new Response("", { status: 429 }));
    const result = await regenerateShareCode(MATCH_ID);
    expect(result).toMatchObject({ ok: false, code: "rate-limited" });
    if (!result.ok) {
      expect(result.message).toMatch(/instantes/);
    }
  });

  it("as mensagens de 403, 404, 409 e 429 são distintas", async () => {
    const messages: string[] = [];
    for (const response of [
      problem(403, "not-organizer"),
      problem(404, "match-not-found"),
      problem(409, "match-cancelled"),
      new Response("", { status: 429 }),
    ]) {
      apiFetch.mockResolvedValueOnce(response);
      const result = await regenerateShareCode(MATCH_ID);
      if (!result.ok) {
        messages.push(result.message);
      }
    }
    expect(new Set(messages).size).toBe(4);
  });

  it("erro de rede → falha amigável, sem lançar", async () => {
    apiFetch.mockRejectedValue(new TypeError("Failed to fetch"));
    const result = await regenerateShareCode(MATCH_ID);
    expect(result.ok).toBe(false);
    if (!result.ok) {
      expect(result.code).toBe("network");
      expect(result.message).toMatch(/conex/i);
    }
  });
});
