import { describe, expect, it } from "vitest";
import {
  buildRecurrenceDates,
  buildRecurrencePreview,
  recurrenceExceedsMax,
  type RecurrenceInput,
} from "@/lib/recurrence";

/**
 * Tester, Fatia 3 da spec 0013 (`.plans/0013-match-recurrence-creation-plan.md`,
 * P-1, P-2, P-4 e O4): função pura de prévia da recorrência (`lib/recurrence.ts`).
 * Só exibição; a fonte de verdade é o back (`RecurrenceSchedule`). Regras
 * espelhadas: 2 a 52 datas, limite por data final inclusiva (data local de
 * America/Sao_Paulo, offset fixo -03:00) ou por quantidade, mensal sem deriva.
 */

// 2027-03-10 19:00 em São Paulo (quarta-feira) = 2027-03-10T22:00Z.
const START = new Date("2027-03-10T22:00:00Z");

function input(overrides: Partial<RecurrenceInput>): RecurrenceInput {
  return {
    type: "Weekly",
    startsAt: START,
    endDate: null,
    count: 3,
    ...overrides,
  };
}

function isoDates(value: RecurrenceInput) {
  return buildRecurrenceDates(value).map((date) => date.toISOString());
}

describe("buildRecurrenceDates: contagem", () => {
  it("Diária por quantidade: datas consecutivas no mesmo horário local", () => {
    expect(isoDates(input({ type: "Daily", count: 3 }))).toEqual([
      "2027-03-10T22:00:00.000Z",
      "2027-03-11T22:00:00.000Z",
      "2027-03-12T22:00:00.000Z",
    ]);
  });

  it("Semanal por quantidade: passo de 7 dias", () => {
    expect(isoDates(input({ type: "Weekly", count: 3 }))).toEqual([
      "2027-03-10T22:00:00.000Z",
      "2027-03-17T22:00:00.000Z",
      "2027-03-24T22:00:00.000Z",
    ]);
  });

  it("Quinzenal por quantidade: passo de 14 dias", () => {
    expect(isoDates(input({ type: "Biweekly", count: 3 }))).toEqual([
      "2027-03-10T22:00:00.000Z",
      "2027-03-24T22:00:00.000Z",
      "2027-04-07T22:00:00.000Z",
    ]);
  });

  it("Mensal por quantidade: mesmo dia do mês", () => {
    const start = new Date("2027-01-15T22:00:00Z");
    expect(
      isoDates({ type: "Monthly", startsAt: start, endDate: null, count: 3 }),
    ).toEqual([
      "2027-01-15T22:00:00.000Z",
      "2027-02-15T22:00:00.000Z",
      "2027-03-15T22:00:00.000Z",
    ]);
  });

  it("aceita exatamente 2 datas (mínimo) e exatamente 52 (máximo)", () => {
    expect(isoDates(input({ type: "Weekly", count: 2 }))).toHaveLength(2);
    expect(isoDates(input({ type: "Weekly", count: 52 }))).toHaveLength(52);
  });

  it("menos de 2 datas (1 ou 0) devolve []", () => {
    expect(buildRecurrenceDates(input({ count: 1 }))).toEqual([]);
    expect(buildRecurrenceDates(input({ count: 0 }))).toEqual([]);
  });

  it("mais de 52 datas (53) devolve []", () => {
    expect(buildRecurrenceDates(input({ type: "Weekly", count: 53 }))).toEqual(
      [],
    );
  });

  it("quantidade não inteira devolve []", () => {
    expect(buildRecurrenceDates(input({ count: 2.5 }))).toEqual([]);
  });
});

describe("buildRecurrenceDates: data final", () => {
  it("data final é inclusiva: a última data que cai exatamente nela entra", () => {
    const dates = isoDates(
      input({ type: "Weekly", endDate: "2027-03-24", count: null }),
    );
    expect(dates).toEqual([
      "2027-03-10T22:00:00.000Z",
      "2027-03-17T22:00:00.000Z",
      "2027-03-24T22:00:00.000Z",
    ]);
  });

  it("data final entre duas ocorrências não inclui a seguinte", () => {
    // Quinzenal: 10/03 e 24/03. Com fim em 23/03 só sobra 1 data (< 2 = []);
    // com fim em 24/03 a segunda entra.
    expect(
      buildRecurrenceDates(
        input({ type: "Biweekly", endDate: "2027-03-23", count: null }),
      ),
    ).toEqual([]);
    expect(
      isoDates(input({ type: "Biweekly", endDate: "2027-03-24", count: null })),
    ).toEqual(["2027-03-10T22:00:00.000Z", "2027-03-24T22:00:00.000Z"]);
  });

  it("Diária com data final na mesma data do início: 1 data, portanto []", () => {
    expect(
      buildRecurrenceDates(
        input({ type: "Daily", endDate: "2027-03-10", count: null }),
      ),
    ).toEqual([]);
  });

  it("Diária com data final de 3 dias: 3 datas", () => {
    expect(
      isoDates(input({ type: "Daily", endDate: "2027-03-12", count: null })),
    ).toHaveLength(3);
  });

  it("Mensal com data final: inclui os meses até a data final inclusive", () => {
    const start = new Date("2027-01-15T22:00:00Z");
    const dates = isoDates({
      type: "Monthly",
      startsAt: start,
      endDate: "2027-04-15",
      count: null,
    });
    expect(dates).toEqual([
      "2027-01-15T22:00:00.000Z",
      "2027-02-15T22:00:00.000Z",
      "2027-03-15T22:00:00.000Z",
      "2027-04-15T22:00:00.000Z",
    ]);
  });

  it("data final anterior ao início devolve []", () => {
    expect(
      buildRecurrenceDates(
        input({ type: "Weekly", endDate: "2027-03-09", count: null }),
      ),
    ).toEqual([]);
  });

  it("mais de 52 datas pela data final devolve []", () => {
    // Diária de 10/03 a 30/06/2027 = 113 datas.
    expect(
      buildRecurrenceDates(
        input({ type: "Daily", endDate: "2027-06-30", count: null }),
      ),
    ).toEqual([]);
  });

  it("data final de exatamente 52 datas semanais entra inteira", () => {
    // 52 semanas a partir de 10/03/2027: a última cai em 01/03/2028.
    const dates = isoDates(
      input({ type: "Weekly", endDate: "2028-03-01", count: null }),
    );
    expect(dates).toHaveLength(52);
    expect(dates[51]).toBe("2028-03-01T22:00:00.000Z");
  });

  it("data final inválida (formato errado) não forma série", () => {
    expect(
      buildRecurrenceDates(
        input({ type: "Weekly", endDate: "10/03/2027", count: null }),
      ),
    ).toEqual([]);
  });
});

describe("buildRecurrenceDates: tipo, limites e entradas inválidas", () => {
  it("Single nunca forma série, mesmo com limites válidos", () => {
    expect(buildRecurrenceDates(input({ type: "Single", count: 3 }))).toEqual(
      [],
    );
    expect(
      buildRecurrenceDates(
        input({ type: "Single", endDate: "2027-03-24", count: null }),
      ),
    ).toEqual([]);
  });

  it("sem limite (nem data final nem quantidade) devolve []", () => {
    expect(buildRecurrenceDates(input({ endDate: null, count: null }))).toEqual(
      [],
    );
  });

  it("com os dois limites (data final e quantidade) devolve []", () => {
    expect(
      buildRecurrenceDates(input({ endDate: "2027-03-24", count: 3 })),
    ).toEqual([]);
  });

  it("início inválido (Invalid Date) devolve []", () => {
    expect(
      buildRecurrenceDates(input({ startsAt: new Date("nao-e-data") })),
    ).toEqual([]);
  });
});

describe("buildRecurrenceDates: mensal sem deriva", () => {
  it("31/01 em ano não bissexto: 31/01, 28/02, 31/03, 30/04, 31/05 (sem deriva)", () => {
    const start = new Date("2027-01-31T22:00:00Z");
    expect(
      isoDates({ type: "Monthly", startsAt: start, endDate: null, count: 5 }),
    ).toEqual([
      "2027-01-31T22:00:00.000Z",
      "2027-02-28T22:00:00.000Z",
      "2027-03-31T22:00:00.000Z",
      "2027-04-30T22:00:00.000Z",
      "2027-05-31T22:00:00.000Z",
    ]);
  });

  it("31/01 em ano bissexto: 31/01, 29/02, 31/03", () => {
    const start = new Date("2028-01-31T22:00:00Z");
    expect(
      isoDates({ type: "Monthly", startsAt: start, endDate: null, count: 3 }),
    ).toEqual([
      "2028-01-31T22:00:00.000Z",
      "2028-02-29T22:00:00.000Z",
      "2028-03-31T22:00:00.000Z",
    ]);
  });

  it("31/01 com data final: os meses curtos não derivam o dia para sempre", () => {
    const start = new Date("2027-01-31T22:00:00Z");
    const dates = isoDates({
      type: "Monthly",
      startsAt: start,
      endDate: "2027-05-31",
      count: null,
    });
    expect(dates).toEqual([
      "2027-01-31T22:00:00.000Z",
      "2027-02-28T22:00:00.000Z",
      "2027-03-31T22:00:00.000Z",
      "2027-04-30T22:00:00.000Z",
      "2027-05-31T22:00:00.000Z",
    ]);
  });
});

describe("buildRecurrenceDates: fuso de São Paulo", () => {
  it("entrada perto da meia-noite UTC cai no dia anterior em São Paulo", () => {
    // 2027-03-10T01:00Z = 2027-03-09 22:00 em São Paulo.
    const start = new Date("2027-03-10T01:00:00Z");
    const dates = buildRecurrenceDates({
      type: "Daily",
      startsAt: start,
      endDate: "2027-03-10",
      count: null,
    });
    // Data final 10/03 (SP): 09/03 22:00 e 10/03 22:00 entram; 11/03 não.
    expect(dates.map((date) => date.toISOString())).toEqual([
      "2027-03-10T01:00:00.000Z",
      "2027-03-11T01:00:00.000Z",
    ]);
  });

  it("data final é comparada na data local: 2027-03-10T01:00Z é 09/03 22:00 em SP e cabe em endDate 16/03", () => {
    // Em UTC a 1ª data seria 10/03 e a 2ª 17/03 (fora de 16/03). Em SP: 09/03 e 16/03 (entra).
    const start = new Date("2027-03-10T01:00:00Z");
    const dates = buildRecurrenceDates({
      type: "Weekly",
      startsAt: start,
      endDate: "2027-03-16",
      count: null,
    });
    expect(dates.map((date) => date.toISOString())).toEqual([
      "2027-03-10T01:00:00.000Z",
      "2027-03-17T01:00:00.000Z",
    ]);
  });
});

describe("recurrenceExceedsMax: série com mais de 52 datas (só exibição)", () => {
  it("quantidade 53 excede; 52 não", () => {
    expect(
      recurrenceExceedsMax(input({ type: "Weekly", count: 53, endDate: null })),
    ).toBe(true);
    expect(
      recurrenceExceedsMax(input({ type: "Weekly", count: 52, endDate: null })),
    ).toBe(false);
  });

  it("quantidade 1 ou inteira inválida não excede", () => {
    expect(
      recurrenceExceedsMax(input({ type: "Weekly", count: 1, endDate: null })),
    ).toBe(false);
    expect(
      recurrenceExceedsMax(
        input({ type: "Weekly", count: 52.5, endDate: null }),
      ),
    ).toBe(false);
  });

  it("data final que gera 53 datas excede (Diária de 10/03 a 01/05/2027)", () => {
    expect(
      recurrenceExceedsMax(
        input({ type: "Daily", endDate: "2027-05-01", count: null }),
      ),
    ).toBe(true);
  });

  it("data final que gera exatamente 52 datas não excede (Diária até 30/04/2027)", () => {
    expect(
      recurrenceExceedsMax(
        input({ type: "Daily", endDate: "2027-04-30", count: null }),
      ),
    ).toBe(false);
  });

  it("Mensal com data final muito distante excede", () => {
    expect(
      recurrenceExceedsMax(
        input({ type: "Monthly", endDate: "2035-01-01", count: null }),
      ),
    ).toBe(true);
  });

  it("Única, sem limite, data inválida e data final antes do início não excedem", () => {
    expect(
      recurrenceExceedsMax(input({ type: "Single", count: 60, endDate: null })),
    ).toBe(false);
    expect(
      recurrenceExceedsMax(
        input({ type: "Weekly", count: null, endDate: null }),
      ),
    ).toBe(false);
    expect(
      recurrenceExceedsMax({
        ...input({ type: "Weekly", count: null }),
        startsAt: new Date("x"),
      }),
    ).toBe(false);
    expect(
      recurrenceExceedsMax(
        input({ type: "Daily", endDate: "2027-03-01", count: null }),
      ),
    ).toBe(false);
  });
});

describe("buildRecurrencePreview", () => {
  it("texto com primeira e última data em São Paulo", () => {
    const preview = buildRecurrencePreview(input({ type: "Weekly", count: 3 }));
    expect(preview).not.toBeNull();
    expect(preview).toMatch(
      /^3 datas: de 10\/03\/2027,? 19:00 a 24\/03\/2027,? 19:00$/,
    );
  });

  it("texto com data final: mostra a contagem real de datas", () => {
    const preview = buildRecurrencePreview(
      input({ type: "Weekly", endDate: "2027-03-24", count: null }),
    );
    expect(preview).toMatch(/^3 datas: de 10\/03\/2027, 19:00 a 24\/03\/2027/);
  });

  it("null quando não há série para exibir (Single, sem limite, 1 data)", () => {
    expect(buildRecurrencePreview(input({ type: "Single" }))).toBeNull();
    expect(
      buildRecurrencePreview(input({ endDate: null, count: null })),
    ).toBeNull();
    expect(buildRecurrencePreview(input({ count: 1 }))).toBeNull();
  });
});
