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

/**
 * Spec 0018 (Fatia 4): `/notificacoes` é rota autenticada, como as demais.
 */
describe("proxy: /notificacoes (spec 0018)", () => {
  it("/notificacoes está em PROTECTED_ROUTE_PREFIXES", () => {
    expect(PROTECTED_ROUTE_PREFIXES).toContain("/notificacoes");
  });

  it("config.matcher cobre /notificacoes e subrotas", () => {
    expect(config.matcher).toEqual(
      expect.arrayContaining(["/notificacoes", "/notificacoes/:path*"]),
    );
  });
});
