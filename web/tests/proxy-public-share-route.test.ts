import { describe, expect, it } from "vitest";
import { NextRequest } from "next/server";
import { PROTECTED_ROUTE_PREFIXES, config, proxy } from "@/proxy";

/**
 * Spec 0038: `/p/:code` é a página pública do link curto da partida. Ela
 * precisa ser acessível sem login, então não pode estar em
 * `PROTECTED_ROUTE_PREFIXES` nem no `config.matcher`.
 */

/**
 * Cobertura de um padrão do matcher do Next.js por segmento (não por
 * `startsWith`, que confundiria `/p` com `/perfil` e `/partidas`).
 * `/x` cobre só `/x`; `/x/:path*` cobre `/x` e qualquer subcaminho.
 */
function matcherCovers(pattern: string, pathname: string): boolean {
  if (pattern.endsWith("/:path*")) {
    const base = pattern.slice(0, -"/:path*".length);
    return pathname === base || pathname.startsWith(`${base}/`);
  }
  return pattern === pathname;
}

describe("proxy: /p é pública (spec 0038)", () => {
  it("/p não está em PROTECTED_ROUTE_PREFIXES", () => {
    expect(PROTECTED_ROUTE_PREFIXES).not.toContain("/p");
  });

  it("config.matcher não cobre /p nem /p/:path*", () => {
    expect(config.matcher).not.toContain("/p");
    expect(config.matcher).not.toContain("/p/:path*");
    for (const pathname of ["/p", "/p/abcdefgh"]) {
      expect(
        config.matcher.some((pattern) => matcherCovers(pattern, pathname)),
        pathname,
      ).toBe(false);
    }
  });

  it("anônimo passa direto em /p/:code (sem redirect), com ou sem occurrenceId", () => {
    for (const path of [
      "/p/abcdefgh",
      "/p/abcdefgh?occurrenceId=11111111-1111-1111-1111-111111111111",
    ]) {
      const response = proxy(new NextRequest(`http://localhost:3000${path}`));
      expect(response.headers.get("location"), path).toBeNull();
    }
  });

  it("controle: rota protegida (/perfil) continua redirecionando o anônimo", () => {
    const response = proxy(new NextRequest("http://localhost:3000/perfil"));
    const location = response.headers.get("location");
    expect(location).not.toBeNull();
    expect(new URL(location as string).pathname).toBe("/login");
    expect(config.matcher).toContain("/perfil");
  });
});
