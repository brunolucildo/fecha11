import { describe, expect, it } from "vitest";
import { formatPhone, phoneDigits } from "@/lib/phone-mask";

describe("máscara de telefone", () => {
  it.each([
    ["", ""],
    ["1", "(1"],
    ["11", "(11"],
    ["119", "(11) 9"],
    ["119999", "(11) 9999"],
    ["1199998", "(11) 9999-8"],
    ["1133334444", "(11) 3333-4444"],
    ["11999998888", "(11) 99999-8888"],
    ["119999988889999", "(11) 99999-8888"],
    ["(11) 99999-8888", "(11) 99999-8888"],
  ])("formata %s como %s", (input, expected) => {
    expect(formatPhone(input)).toBe(expected);
  });

  it("extrai só os dígitos para o back", () => {
    expect(phoneDigits("(11) 99999-8888")).toBe("11999998888");
  });
});
