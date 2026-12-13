import { describe, expect, it } from "vitest";
import { formatPrice, priceFromTyped } from "@/lib/currency-mask";

describe("máscara de dinheiro", () => {
  it("digitar 2550 vira 25,50", () => {
    expect(priceFromTyped("2550")).toBe("25.50");
    expect(formatPrice(priceFromTyped("2550"))).toBe("R$ 25,50");
  });

  it("um dígito vira centavos e aceita texto já mascarado", () => {
    expect(priceFromTyped("5")).toBe("0.05");
    expect(priceFromTyped("R$ 25,505")).toBe("255.05");
  });

  it("vazio ou só zeros limpa o campo", () => {
    expect(priceFromTyped("")).toBe("");
    expect(priceFromTyped("R$ ")).toBe("");
    expect(priceFromTyped("000")).toBe("");
    expect(formatPrice("")).toBe("");
  });

  it("agrupa milhares e limita a R$ 100.000,00", () => {
    expect(formatPrice("1234.5")).toBe("R$ 1.234,50");
    expect(priceFromTyped("99999999")).toBe("100000.00");
  });
});
