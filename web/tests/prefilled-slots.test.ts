import { describe, expect, it } from "vitest";
import {
  formatOpenSlots,
  openSlotsText,
  validatePrefilledSlots,
} from "@/lib/prefilled-slots";

describe("validatePrefilledSlots", () => {
  it("vazio é válido", () => {
    expect(validatePrefilledSlots("", 10)).toBeNull();
  });
  it("aceita 1..capacidade", () => {
    expect(validatePrefilledSlots("1", 10)).toBeNull();
    expect(validatePrefilledSlots("10", 10)).toBeNull();
  });
  it("recusa 0, negativo, decimal e acima da capacidade", () => {
    expect(validatePrefilledSlots("0", 10)).not.toBeNull();
    expect(validatePrefilledSlots("-2", 10)).not.toBeNull();
    expect(validatePrefilledSlots("2,5", 10)).not.toBeNull();
    expect(validatePrefilledSlots("11", 10)).not.toBeNull();
  });
});

describe("openSlotsText", () => {
  it("capacidade menos o valor, ou menos 1 quando vazio", () => {
    expect(openSlotsText("8", 15)).toBe("7 vagas abertas");
    expect(openSlotsText("", 15)).toBe("14 vagas abertas");
  });
  it("na edição, campo vazio mantém o valor inicial", () => {
    expect(openSlotsText("", 15, 0, "8")).toBe("7 vagas abertas");
    expect(openSlotsText("", 15, 2, "8")).toBe("5 vagas abertas");
  });
  it("desconta confirmados além do organizador e nunca fica negativo", () => {
    expect(openSlotsText("3", 10, 2)).toBe("5 vagas abertas");
    expect(openSlotsText("10", 10, 3)).toBe("0 vagas abertas");
  });
  it("sem capacidade ou com valor inválido, não mostra nada", () => {
    expect(openSlotsText("3", null)).toBeNull();
    expect(openSlotsText("20", 10)).toBeNull();
  });
  it("singular", () => {
    expect(formatOpenSlots(1)).toBe("1 vaga aberta");
  });
});
