import { describe, expect, it } from "vitest";
import { isoToSaoPauloInput, saoPauloInputToIso } from "@/lib/match-schedule";

/**
 * Tester, spec 0014 (Fatia 3c/3d): conversões de horário das telas de edição.
 * Brasília é fixa em −03:00 desde 2019 (sem horário de verão); os testes não
 * dependem do fuso do sistema porque a conversão usa `timeZone` explícito.
 */

describe("isoToSaoPauloInput (ISO UTC -> datetime-local de Brasília)", () => {
  it("converte UTC para o horário de Brasília (−03:00)", () => {
    expect(isoToSaoPauloInput("2026-12-20T22:00:00Z")).toBe("2026-12-20T19:00");
    expect(isoToSaoPauloInput("2026-12-20T22:00:00+00:00")).toBe(
      "2026-12-20T19:00",
    );
  });

  it("aceita offset explícito de outro fuso e converte para Brasília", () => {
    // 23:00 em −02:00 é 01:00 UTC do dia 21, que é 22:00 em Brasília (dia 20).
    expect(isoToSaoPauloInput("2026-12-20T23:00:00-02:00")).toBe(
      "2026-12-20T22:00",
    );
  });

  it("vira o dia corretamente nas bordas (23:59 e 00:00 de Brasília)", () => {
    expect(isoToSaoPauloInput("2026-12-21T02:59:00Z")).toBe("2026-12-20T23:59");
    expect(isoToSaoPauloInput("2026-12-21T03:00:00Z")).toBe("2026-12-21T00:00");
  });

  it("não usa o fuso do sistema: mesma saída mesmo com o TZ do processo variando", () => {
    const iso = "2026-06-15T12:30:00Z";
    const originalTz = process.env.TZ;
    const outputs: Array<{ tz: string; offset: number; out: string }> = [];
    try {
      for (const tz of [
        "UTC",
        "America/New_York",
        "Asia/Tokyo",
        "Pacific/Kiritimati",
      ]) {
        process.env.TZ = tz;
        // Sanidade: o runtime de fato passou a usar o novo fuso; sem isso o
        // teste passaria vacuamente.
        outputs.push({
          tz,
          offset: new Date(iso).getTimezoneOffset(),
          out: isoToSaoPauloInput(iso),
        });
      }
    } finally {
      if (originalTz === undefined) {
        delete process.env.TZ;
      } else {
        process.env.TZ = originalTz;
      }
    }

    expect(new Set(outputs.map((o) => o.offset)).size).toBeGreaterThan(1);
    for (const { out } of outputs) {
      expect(out).toBe("2026-06-15T09:30");
    }
  });
});

describe("saoPauloInputToIso (datetime-local de Brasília -> ISO UTC)", () => {
  it("interpreta o valor como horário de Brasília e devolve UTC", () => {
    expect(saoPauloInputToIso("2026-12-20T19:00")).toBe(
      "2026-12-20T22:00:00.000Z",
    );
  });

  it("ida e volta preserva a data (abrir e salvar sem mexer não desloca)", () => {
    const original = "2026-12-27T22:00:00.000Z";
    const input = isoToSaoPauloInput(original);
    expect(saoPauloInputToIso(input)).toBe(original);
  });

  it("valor vazio ou em formato inválido devolve null", () => {
    expect(saoPauloInputToIso("")).toBeNull();
    expect(saoPauloInputToIso("2026-12-20 19:00")).toBeNull();
    expect(saoPauloInputToIso("2026-12-20T19:00:00")).toBeNull();
  });

  it("data inexistente (mês 13) devolve null", () => {
    expect(saoPauloInputToIso("2026-13-40T19:00")).toBeNull();
  });
});
