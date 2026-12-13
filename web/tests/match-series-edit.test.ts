import { describe, expect, it } from "vitest";
import {
  buildSeriesBody,
  formatSeriesSummary,
  pluralizeDates,
  summarizeSeriesResults,
  toSeriesFormValues,
  translateSkipReason,
  translateSkippedFields,
  validateSeriesSchedule,
  type EditableMatchDetails,
  type SeriesFormValues,
  type SeriesOccurrenceResult,
} from "@/lib/match-series-edit";
import { readErrorCode, readProblem } from "@/lib/api-error";

/**
 * Tester, spec 0014 Fatia 3d: utilitários da edição da série
 * (`lib/match-series-edit.ts`) e leitura de ProblemDetails (`lib/api-error.ts`,
 * com a extensão `blockingOccurrences` do `match-frozen`).
 */

function baseValues(
  overrides: Partial<SeriesFormValues> = {},
): SeriesFormValues {
  return {
    name: "Pelada da Quarta",
    description: "",
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    minAge: "",
    maxAge: "",
    isFree: false,
    pricePerParticipant: "20",
    approvalMode: "Automatic",
    additionalInstructions: "",
    addressStreet: "Rua das Flores, 100",
    addressNeighborhood: "Centro",
    addressCity: "São Paulo",
    addressState: "SP",
    addressZipCode: "01310-100",
    startTime: "",
    durationMinutes: "",
    totalCapacity: "",
    minimumPlayers: "",
    ...overrides,
  };
}

const RESULT_A: SeriesOccurrenceResult = {
  occurrenceId: "a",
  startsAt: "2026-12-20T22:00:00Z",
  appliedFields: ["totalCapacity"],
  skipped: [],
};
const RESULT_B: SeriesOccurrenceResult = {
  occurrenceId: "b",
  startsAt: "2026-12-27T22:00:00Z",
  appliedFields: [],
  skipped: [{ fields: ["totalCapacity"], reason: "CapacityBelowConfirmed" }],
};

describe("buildSeriesBody", () => {
  it("manda só os campos do Match quando nenhum opcional foi preenchido", () => {
    const body = buildSeriesBody(baseValues());

    expect(Object.keys(body).sort()).toEqual(
      [
        "name",
        "description",
        "sportCategoryId",
        "competitionLevelId",
        "minAge",
        "maxAge",
        "isFree",
        "pricePerParticipant",
        "approvalMode",
        "additionalInstructions",
        "addressStreet",
        "addressNeighborhood",
        "addressCity",
        "addressState",
        "addressZipCode",
      ].sort(),
    );
    expect(body.description).toBeNull();
    expect(body.minAge).toBeNull();
    expect(body.additionalInstructions).toBeNull();
    expect(body.addressZipCode).toBe("01310100");
    expect(body.pricePerParticipant).toBe(20);
  });

  it("inclui horário+duração, capacidade e mínimo só quando preenchidos", () => {
    const body = buildSeriesBody(
      baseValues({
        startTime: "19:30",
        durationMinutes: "90",
        totalCapacity: "12",
        minimumPlayers: "6",
      }),
    );

    expect(body).toMatchObject({
      startTime: "19:30",
      durationMinutes: 90,
      totalCapacity: 12,
      minimumPlayers: 6,
    });
  });

  it("preço zerado para partida gratuita e opcionais números quando preenchidos", () => {
    const body = buildSeriesBody(
      baseValues({ isFree: true, pricePerParticipant: "", minAge: "18" }),
    );
    expect(body.isFree).toBe(true);
    expect(body.pricePerParticipant).toBeNull();
    expect(body.minAge).toBe(18);
  });
});

describe("validateSeriesSchedule (horário e duração valem juntos)", () => {
  it("horário sem duração pede a duração", () => {
    expect(validateSeriesSchedule(baseValues({ startTime: "19:00" }))).toEqual({
      durationMinutes: "Informe a duração junto com o horário.",
    });
  });

  it("duração sem horário pede o horário", () => {
    expect(
      validateSeriesSchedule(baseValues({ durationMinutes: "60" })),
    ).toEqual({ startTime: "Informe o horário junto com a duração." });
  });

  it("os dois juntos, ou nenhum, passam", () => {
    expect(
      validateSeriesSchedule(
        baseValues({ startTime: "19:00", durationMinutes: "60" }),
      ),
    ).toEqual({});
    expect(validateSeriesSchedule(baseValues())).toEqual({});
  });
});

describe("tradução de motivos e campos", () => {
  it.each([
    ["HasConfirmedParticipants", "tem jogadores confirmados"],
    ["WouldStartInPast", "o novo horário já passou"],
    ["CapacityBelowConfirmed", "capacidade menor que os confirmados"],
    ["MinimumAboveCapacity", "mínimo maior que a capacidade"],
  ])("motivo %s vira texto em português", (reason, label) => {
    expect(translateSkipReason(reason)).toBe(label);
  });

  it("motivo desconhecido volta como veio (sem quebrar a tela)", () => {
    expect(translateSkipReason("SomethingNew")).toBe("SomethingNew");
  });

  it("campos viram rótulos e juntam com vírgula", () => {
    expect(translateSkippedFields(["startTime"])).toBe("horário");
    expect(translateSkippedFields(["durationMinutes"])).toBe("duração");
    expect(translateSkippedFields(["totalCapacity"])).toBe("capacidade");
    expect(translateSkippedFields(["minimumPlayers"])).toBe(
      "mínimo de jogadores",
    );
    expect(translateSkippedFields(["startTime", "durationMinutes"])).toBe(
      "horário, duração",
    );
    expect(translateSkippedFields(["unknownField"])).toBe("unknownField");
  });
});

describe("resumo dos resultados", () => {
  it("separa atualizadas e ficaram de fora (datas sem skip contam como atualizadas)", () => {
    const summary = summarizeSeriesResults([RESULT_A, RESULT_B]);
    expect(summary.updatedCount).toBe(1);
    expect(summary.leftOut).toEqual([RESULT_B]);
  });

  it("pluraliza datas", () => {
    expect(pluralizeDates(1)).toBe("1 data");
    expect(pluralizeDates(0)).toBe("0 datas");
    expect(pluralizeDates(3)).toBe("3 datas");
  });

  it("prévia (dry-run) no singular, plural e zero", () => {
    expect(
      formatSeriesSummary({ updatedCount: 1, leftOut: [] }, "preview"),
    ).toBe("1 data será atualizada; 0 ficam de fora.");
    expect(
      formatSeriesSummary({ updatedCount: 2, leftOut: [RESULT_B] }, "preview"),
    ).toBe("2 datas serão atualizadas; 1 fica de fora.");
    expect(
      formatSeriesSummary(
        { updatedCount: 0, leftOut: [RESULT_B, RESULT_B] },
        "preview",
      ),
    ).toBe("0 datas serão atualizadas; 2 ficam de fora.");
  });

  it("resultado aplicado no passado: 'atualizada(s)' e 'ficou/ficaram de fora'", () => {
    expect(
      formatSeriesSummary({ updatedCount: 1, leftOut: [RESULT_B] }, "done"),
    ).toBe("1 data atualizada; 1 ficou de fora.");
    expect(formatSeriesSummary({ updatedCount: 3, leftOut: [] }, "done")).toBe(
      "3 datas atualizadas; 0 ficaram de fora.",
    );
    expect(
      formatSeriesSummary(
        { updatedCount: 2, leftOut: [RESULT_B, RESULT_B] },
        "done",
      ),
    ).toBe("2 datas atualizadas; 2 ficaram de fora.");
  });
});

describe("toSeriesFormValues (pré-preenchimento)", () => {
  const match: EditableMatchDetails = {
    matchId: "m",
    occurrenceId: "o",
    name: "Pelada da Quarta",
    description: null,
    sportCategoryId: "Society",
    competitionLevelId: "Rachao",
    minAge: null,
    maxAge: 40,
    isFree: false,
    pricePerParticipant: 25.5,
    approvalMode: "Manual",
    additionalInstructions: "Chegar cedo",
    startsAt: "2026-12-20T22:00:00Z",
    endsAt: "2026-12-20T23:30:00Z",
    totalCapacity: 10,
    minimumPlayers: 5,
    confirmedCount: 0,
    isOrganizer: true,
    neighborhood: "Centro",
    city: "São Paulo",
    state: "SP",
    address: { street: "Rua das Flores, 100", zipCode: "01310100" },
    occurrenceStatus: "Active",
    occurrenceCount: 3,
  };

  it("preenche os campos do Match e deixa os de ocorrência vazios", () => {
    const values = toSeriesFormValues(match, match.address!);

    expect(values).toMatchObject({
      name: "Pelada da Quarta",
      description: "",
      sportCategoryId: "Society",
      competitionLevelId: "Rachao",
      minAge: "",
      maxAge: "40",
      isFree: false,
      pricePerParticipant: "25.5",
      approvalMode: "Manual",
      additionalInstructions: "Chegar cedo",
      addressStreet: "Rua das Flores, 100",
      addressNeighborhood: "Centro",
      addressCity: "São Paulo",
      addressState: "SP",
      addressZipCode: "01310-100",
      startTime: "",
      durationMinutes: "",
      totalCapacity: "",
      minimumPlayers: "",
    });
  });

  it("partida gratuita pré-preenche preço vazio", () => {
    const values = toSeriesFormValues(
      { ...match, isFree: true, pricePerParticipant: null },
      match.address!,
    );
    expect(values.isFree).toBe(true);
    expect(values.pricePerParticipant).toBe("");
  });
});

describe("api-error: leitura do ProblemDetails", () => {
  const ERR = "https://fecha11.app/errors/";

  it("extrai o código do type e o title", async () => {
    const response = new Response(
      JSON.stringify({ type: `${ERR}match-frozen`, title: "Campo travado" }),
      { status: 409, headers: { "Content-Type": "application/json" } },
    );
    const problem = await readProblem(response);
    expect(problem.code).toBe("match-frozen");
    expect(problem.title).toBe("Campo travado");
    expect(problem.blockingOccurrences).toEqual([]);
  });

  it("lê blockingOccurrences do match-frozen da série", async () => {
    const response = new Response(
      JSON.stringify({
        type: `${ERR}match-frozen`,
        blockingOccurrences: [
          { occurrenceId: "x1", startsAt: "2026-12-27T22:00:00Z" },
          { occurrenceId: "x2", startsAt: "2027-01-03T22:00:00Z" },
        ],
      }),
      { status: 409 },
    );
    const problem = await readProblem(response);
    expect(problem.blockingOccurrences).toHaveLength(2);
    expect(problem.blockingOccurrences[1].occurrenceId).toBe("x2");
  });

  it("lê errors por campo (400)", async () => {
    const response = new Response(
      JSON.stringify({
        type: `${ERR}validation-failed`,
        errors: { "$.minimumPlayers": ["Mínimo inválido."] },
      }),
      { status: 400 },
    );
    const problem = await readProblem(response);
    expect(problem.errors).toEqual({
      "$.minimumPlayers": ["Mínimo inválido."],
    });
  });

  it("corpo vazio, não JSON ou type de outro host devolve vazio/null", async () => {
    expect(await readProblem(new Response(null, { status: 500 }))).toEqual({
      code: null,
      title: null,
      detail: null,
      errors: {},
      blockingOccurrences: [],
      maxPrefilledSlots: null,
    });
    expect(
      await readProblem(new Response("<html>", { status: 502 })),
    ).toMatchObject({ code: null });
    expect(
      await readErrorCode(
        new Response(JSON.stringify({ type: "https://outro.site/x" }), {
          status: 400,
        }),
      ),
    ).toBeNull();
  });

  it("readErrorCode extrai só o código", async () => {
    expect(
      await readErrorCode(
        new Response(JSON.stringify({ type: `${ERR}not-organizer` }), {
          status: 403,
        }),
      ),
    ).toBe("not-organizer");
  });
});
