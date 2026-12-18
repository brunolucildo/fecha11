import { describe, expect, it } from "vitest";
import {
  computeEnd,
  computeEndFromInstant,
  DURATION_OPTIONS,
  durationBetween,
  durationOptionsWith,
  formatDuration,
} from "@/lib/match-duration";

describe("durationBetween", () => {
  it("20:00 a 21:30 são 90 minutos", () => {
    expect(durationBetween("2027-03-10T20:00", "2027-03-10T21:30")).toBe(90);
  });

  it("cruza a meia-noite", () => {
    expect(durationBetween("2027-03-10T23:00", "2027-03-11T01:00")).toBe(120);
  });

  it("entrada inválida ou término não posterior devolve 0", () => {
    expect(durationBetween("", "2027-03-10T21:30")).toBe(0);
    expect(durationBetween("2027-03-10T21:30", "2027-03-10T20:00")).toBe(0);
    expect(durationBetween("2027-03-10T20:00", "2027-03-10T20:00")).toBe(0);
  });
});

describe("durationOptionsWith", () => {
  it("100 minutos entra como 1:40, entre 1:30 e 1:45", () => {
    const options = durationOptionsWith(100);
    expect(options).toHaveLength(DURATION_OPTIONS.length + 1);
    const values = options.map((option) => option.value);
    expect(values.indexOf("100")).toBe(values.indexOf("90") + 1);
    expect(values.indexOf("105")).toBe(values.indexOf("100") + 1);
    expect(options.find((option) => option.value === "100")?.label).toBe(
      "1:40",
    );
  });

  it("540 minutos entra no fim como 9:00", () => {
    const options = durationOptionsWith(540);
    expect(options.at(-1)).toEqual({ value: "540", label: "9:00" });
  });

  it("valor que já está na lista não duplica", () => {
    expect(durationOptionsWith(90)).toEqual(DURATION_OPTIONS);
  });

  it("valor inválido devolve a lista padrão", () => {
    expect(durationOptionsWith(0)).toEqual(DURATION_OPTIONS);
    expect(durationOptionsWith(Number.NaN)).toEqual(DURATION_OPTIONS);
  });
});

describe("início + duração -> término", () => {
  it("começa 9:30 com 1:30 de duração e termina 11:00", () => {
    expect(computeEnd("2027-03-10", "09:30", "90")).toEqual({
      endsAt: "2027-03-10T11:00",
      endTime: "11:00",
      nextDay: false,
    });
  });

  it("avisa quando o término cai no dia seguinte", () => {
    const end = computeEnd("2027-03-10", "23:00", "120");
    expect(end).toEqual({
      endsAt: "2027-03-11T01:00",
      endTime: "01:00",
      nextDay: true,
    });
  });

  it("sem data, hora ou duração válidas não calcula", () => {
    expect(computeEnd("", "09:30", "90").endsAt).toBe("");
    expect(computeEnd("2027-03-10", "", "90").endsAt).toBe("");
    expect(computeEnd("2027-03-10", "09:30", "").endsAt).toBe("");
  });

  it("opções vão de 0:30 a 8:00, de 15 em 15 minutos", () => {
    expect(DURATION_OPTIONS[0]).toEqual({ value: "30", label: "0:30" });
    expect(DURATION_OPTIONS.at(-1)).toEqual({ value: "480", label: "8:00" });
    expect(DURATION_OPTIONS).toHaveLength(31);
    expect(formatDuration(90)).toBe("1:30");
  });
});

describe("computeEndFromInstant", () => {
  it("término = início + duração em instantes, cruzando o dia em Brasília", () => {
    // 23:00 de Brasília (02:00Z do dia seguinte) + 2:00 = 01:00 de Brasília.
    const end = computeEndFromInstant("2027-03-11T02:00:00.000Z", "120");
    expect(end).toEqual({
      endsAtIso: "2027-03-11T04:00:00.000Z",
      endTime: "01:00",
      nextDay: true,
    });
  });

  it("mesmo dia de Brasília não marca dia seguinte", () => {
    const end = computeEndFromInstant("2027-03-10T23:00:00.000Z", "90");
    expect(end).toEqual({
      endsAtIso: "2027-03-11T00:30:00.000Z",
      endTime: "21:30",
      nextDay: false,
    });
  });

  it("a diferença é sempre a duração exata em milissegundos", () => {
    for (const start of [
      "2027-03-13T05:00:00.000Z",
      "2027-03-14T05:30:00.000Z",
      "2027-10-30T05:00:00.000Z",
      "2027-11-07T05:00:00.000Z",
    ]) {
      const end = computeEndFromInstant(start, "480");
      expect(Date.parse(end!.endsAtIso) - Date.parse(start)).toBe(480 * 60_000);
    }
  });

  it("sem início ou duração válidos devolve null", () => {
    expect(computeEndFromInstant(null, "90")).toBeNull();
    expect(computeEndFromInstant("2027-03-10T23:00:00.000Z", "")).toBeNull();
    expect(computeEndFromInstant("2027-03-10T23:00:00.000Z", "0")).toBeNull();
  });
});
