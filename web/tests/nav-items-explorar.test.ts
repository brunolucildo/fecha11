import { describe, expect, it } from "vitest";
import { getNavItems } from "@/lib/nav-items";
import { metadata as explorarMetadata } from "@/app/explorar/layout";

/**
 * Spec 0031 (R14): "Explorar" vale para o anônimo e para o logado
 * (`session: "any"`). Ordem do anônimo: Explorar, Entrar, Criar conta.
 */
describe("nav-items: Explorar para os dois estados (spec 0031)", () => {
  it("anônimo: barra superior com Explorar, Entrar e Criar conta, nessa ordem", () => {
    expect(
      getNavItems("anonymous", "top", false).map((item) => item.id),
    ).toEqual(["explorar", "entrar", "criar-conta"]);
  });

  it("anônimo: barra inferior com as mesmas 3 entradas, nessa ordem", () => {
    expect(
      getNavItems("anonymous", "bottom", false).map((item) => item.id),
    ).toEqual(["explorar", "entrar", "criar-conta"]);
  });

  it("logado: Explorar continua presente, como primeiro item", () => {
    const top = getNavItems("authenticated", "top", true).map(
      (item) => item.id,
    );
    const bottom = getNavItems("authenticated", "bottom", false).map(
      (item) => item.id,
    );
    expect(top[0]).toBe("explorar");
    expect(bottom[0]).toBe("explorar");
    expect(top).not.toContain("entrar");
    expect(bottom).not.toContain("criar-conta");
  });

  it("Explorar aponta para /explorar nos dois estados", () => {
    for (const session of ["anonymous", "authenticated"] as const) {
      const explorar = getNavItems(session, "bottom", false).find(
        (item) => item.id === "explorar",
      );
      expect(explorar?.href).toBe("/explorar");
    }
  });
});

/** R11: a rota pública não deve ser indexada. */
describe("app/explorar/layout.tsx (spec 0031, R11)", () => {
  it("exporta robots.index = false", () => {
    expect(explorarMetadata.robots).toMatchObject({ index: false });
  });
});
