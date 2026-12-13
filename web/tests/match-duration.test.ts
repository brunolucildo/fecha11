import { describe, expect, it } from "vitest";
import {
  computeEnd,
  DURATION_OPTIONS,
  formatDuration,
} from "@/lib/match-duration";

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
