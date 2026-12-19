import { describe, expect, it } from "vitest";
import { NextRequest } from "next/server";
import { PROTECTED_ROUTE_PREFIXES, config, proxy } from "@/proxy";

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

/**
 * Spec 0031 (R7): `/explorar` é pública. Sem a rota no proxy, o anônimo
 * entra direto (sem redirect para o login), inclusive em `?view=mapa`, onde
 * a página mostra o convite a entrar. As demais rotas protegidas seguem
 * redirecionando o anônimo (o `redirect` preserva só o pathname, como antes).
 */
describe("proxy: /explorar é pública (spec 0031)", () => {
  function redirectTarget(path: string): string | null {
    const response = proxy(new NextRequest(`http://localhost:3000${path}`));
    const location = response.headers.get("location");
    return location ? new URL(location).searchParams.get("redirect") : null;
  }

  it("/explorar não está em PROTECTED_ROUTE_PREFIXES", () => {
    expect(PROTECTED_ROUTE_PREFIXES).not.toContain("/explorar");
  });

  it("config.matcher não cobre /explorar nem subrotas", () => {
    expect(config.matcher).not.toContain("/explorar");
    expect(config.matcher).not.toContain("/explorar/:path*");
    expect(
      config.matcher.some((pattern) => pattern.startsWith("/explorar")),
    ).toBe(false);
  });

  it("anônimo passa direto em /explorar (sem redirect), com ou sem ?view=mapa", () => {
    for (const path of [
      "/explorar",
      "/explorar?view=mapa",
      "/explorar?view=lista&x=1",
    ]) {
      const response = proxy(new NextRequest(`http://localhost:3000${path}`));
      expect(response.headers.get("location"), path).toBeNull();
    }
  });

  it("as demais rotas protegidas seguem redirecionando o anônimo, sem preservar ?view", () => {
    expect(redirectTarget("/perfil?view=mapa")).toBe("/perfil");
    expect(redirectTarget("/minhas-partidas")).toBe("/minhas-partidas");
    expect(redirectTarget("/grupos")).toBe("/grupos");
  });
});

describe("proxy: /grupos (spec 0024)", () => {
  it("/grupos está em PROTECTED_ROUTE_PREFIXES e o matcher cobre as subrotas", () => {
    expect(PROTECTED_ROUTE_PREFIXES).toContain("/grupos");
    expect(config.matcher).toEqual(
      expect.arrayContaining(["/grupos", "/grupos/:path*"]),
    );
  });
});

describe("proxy: /mensagens (spec 0027)", () => {
  it("/mensagens está em PROTECTED_ROUTE_PREFIXES e o matcher cobre as subrotas", () => {
    expect(PROTECTED_ROUTE_PREFIXES).toContain("/mensagens");
    expect(config.matcher).toEqual(
      expect.arrayContaining(["/mensagens", "/mensagens/:path*"]),
    );
  });
});

describe("proxy: /assinatura (spec 0029)", () => {
  it("/assinatura está em PROTECTED_ROUTE_PREFIXES e o matcher cobre as subrotas", () => {
    expect(PROTECTED_ROUTE_PREFIXES).toContain("/assinatura");
    expect(config.matcher).toEqual(
      expect.arrayContaining(["/assinatura", "/assinatura/:path*"]),
    );
  });
});

/**
 * Spec 0037 (Fatia 5, R7): as telas de subrota do perfil (`/perfil/foto`,
 * `/perfil/dados`, `/perfil/preferencias`) são protegidas pelo prefixo
 * `/perfil`. Anônimo vai para o login com o caminho completo, codificado no
 * `redirect`; com o cookie de refresh, a requisição segue.
 */
describe("proxy: subrotas do perfil (spec 0037)", () => {
  const SUBROUTES = ["/perfil/foto", "/perfil/dados", "/perfil/preferencias"];

  it("o matcher cobre /perfil e as subrotas", () => {
    expect(config.matcher).toEqual(
      expect.arrayContaining(["/perfil", "/perfil/:path*"]),
    );
  });

  it.each(SUBROUTES)(
    "anônimo em %s é redirecionado para /login?redirect=<rota codificada>",
    (path) => {
      const response = proxy(new NextRequest(`http://localhost:3000${path}`));
      const location = response.headers.get("location");
      expect(location).not.toBeNull();

      const target = new URL(location as string);
      expect(target.pathname).toBe("/login");
      expect(target.searchParams.get("redirect")).toBe(path);
      expect(target.search).toBe(`?redirect=${encodeURIComponent(path)}`);
    },
  );

  it.each(SUBROUTES)(
    "autenticado (cookie fecha11_refresh presente) passa em %s, sem redirect",
    (path) => {
      const request = new NextRequest(`http://localhost:3000${path}`, {
        headers: { cookie: "fecha11_refresh=token-de-teste" },
      });
      const response = proxy(request);
      expect(response.headers.get("location")).toBeNull();
    },
  );
});
