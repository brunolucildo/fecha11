import { describe, expect, it } from "vitest";
import { pickStyleUrl, resolveMapConfig } from "@/lib/maps-config";

describe("resolveMapConfig (ADR 0021)", () => {
  it("sem variáveis: nada configurado e sem fake (→ estado de erro R8)", () => {
    expect(resolveMapConfig({ NODE_ENV: "development" })).toEqual({
      styleUrl: null,
      styleUrlDark: null,
      useFake: false,
    });
  });

  it("lê e limpa as URLs de estilo; vazio vira null", () => {
    const config = resolveMapConfig({
      NODE_ENV: "development",
      NEXT_PUBLIC_MAP_STYLE_URL: "  https://tiles.example/light.json  ",
      NEXT_PUBLIC_MAP_STYLE_URL_DARK: "   ",
    });

    expect(config.styleUrl).toBe("https://tiles.example/light.json");
    expect(config.styleUrlDark).toBeNull();
  });

  it("a flag fake só vale com o valor exato 1", () => {
    expect(
      resolveMapConfig({ NODE_ENV: "development", NEXT_PUBLIC_MAPS_FAKE: "1" })
        .useFake,
    ).toBe(true);
    expect(
      resolveMapConfig({
        NODE_ENV: "development",
        NEXT_PUBLIC_MAPS_FAKE: "true",
      }).useFake,
    ).toBe(false);
  });

  it("a flag fake é ignorada em produção", () => {
    expect(
      resolveMapConfig({ NODE_ENV: "production", NEXT_PUBLIC_MAPS_FAKE: "1" })
        .useFake,
    ).toBe(false);
  });
});

describe("pickStyleUrl (P-5)", () => {
  const both = {
    styleUrl: "light.json",
    styleUrlDark: "dark.json",
    useFake: false,
  };

  it("usa o estilo escuro no tema escuro quando configurado", () => {
    expect(pickStyleUrl(both, "dark")).toBe("dark.json");
  });

  it("usa o claro no tema claro", () => {
    expect(pickStyleUrl(both, "light")).toBe("light.json");
  });

  it("sem estilo escuro, usa o claro nos dois temas", () => {
    const lightOnly = { ...both, styleUrlDark: null };

    expect(pickStyleUrl(lightOnly, "dark")).toBe("light.json");
  });

  it("sem nada configurado, devolve null", () => {
    expect(
      pickStyleUrl(
        { styleUrl: null, styleUrlDark: null, useFake: false },
        "light",
      ),
    ).toBeNull();
  });
});
