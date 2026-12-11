import { describe, expect, it } from "vitest";
import { PROTECTED_ROUTE_PREFIXES, config } from "@/proxy";

/**
 * Spec 0012 (Minhas Partidas): `/minhas-partidas` precisa estar protegido pelo
 * proxy, tanto na lista `PROTECTED_ROUTE_PREFIXES` quanto no `config.matcher`
 * (que é um literal estático e é mantido em sincronia manualmente).
 */
describe("proxy: rotas protegidas", () => {
  it("/minhas-partidas está em PROTECTED_ROUTE_PREFIXES", () => {
    expect(PROTECTED_ROUTE_PREFIXES).toContain("/minhas-partidas");
  });

  it("config.matcher cobre /minhas-partidas e subrotas", () => {
    expect(config.matcher).toEqual(
      expect.arrayContaining(["/minhas-partidas", "/minhas-partidas/:path*"]),
    );
  });
});
