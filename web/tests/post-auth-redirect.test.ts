import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import {
  clearPostAuthRedirect,
  parseSafeRedirectTarget,
  readPostAuthRedirect,
  rememberPostAuthRedirect,
  resolveSafeRedirectTarget,
} from "@/lib/post-auth-redirect";

/**
 * Tester, Spec 0009 R4 (`.plans/0009-match-details-plan.md`, decisão D3 e
 * Abordagem 10): testes unitários de `lib/post-auth-redirect.ts`, que guarda o
 * destino pós-autenticação em `localStorage` (chave `fecha11_post_auth_redirect`,
 * `{path, savedAt}`, validade de 24 h). jsdom fornece `localStorage` e
 * `window.location.origin` (`http://localhost:3000` por padrão do Vitest).
 */

const STORAGE_KEY = "fecha11_post_auth_redirect";
const DAY_MS = 24 * 60 * 60 * 1000;

function storedValue(): { path: string; savedAt: number } | null {
  const raw = window.localStorage.getItem(STORAGE_KEY);
  return raw === null ? null : JSON.parse(raw);
}

describe("post-auth-redirect", () => {
  beforeEach(() => {
    window.localStorage.clear();
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
    window.localStorage.clear();
  });

  describe("rememberPostAuthRedirect", () => {
    it("grava um caminho relativo seguro com savedAt", () => {
      vi.useFakeTimers({ toFake: ["Date"] });
      vi.setSystemTime(new Date("2026-12-07T12:00:00Z"));

      rememberPostAuthRedirect("/matches/abc-123");

      expect(storedValue()).toEqual({
        path: "/matches/abc-123",
        savedAt: new Date("2026-12-07T12:00:00Z").getTime(),
      });
    });

    it("preserva query e hash de um caminho relativo seguro", () => {
      rememberPostAuthRedirect("/explorar?cidade=Campinas#topo");

      expect(storedValue()?.path).toBe("/explorar?cidade=Campinas#topo");
    });

    it.each([
      "/login",
      "/cadastro",
      "/verifique-seu-email",
      "/confirmar-email",
    ])("recusa a tela de fluxo de autenticação %s", (path) => {
      rememberPostAuthRedirect(path);

      expect(window.localStorage.getItem(STORAGE_KEY)).toBeNull();
    });

    it.each([
      "/login/qualquer",
      "/cadastro/x",
      "/confirmar-email/y",
      "/verifique-seu-email/z",
      "/login?redirect=%2Fperfil",
      "/cadastro?redirect=%2Fmatches%2F1",
    ])("recusa subcaminho ou query de tela de autenticação: %s", (path) => {
      rememberPostAuthRedirect(path);

      expect(window.localStorage.getItem(STORAGE_KEY)).toBeNull();
    });

    it.each([
      "//evil.com",
      "https://evil.com",
      "/\t/evil.example.com",
      "javascript:alert(1)",
    ])("recusa destino inseguro %s", (path) => {
      rememberPostAuthRedirect(path);

      expect(window.localStorage.getItem(STORAGE_KEY)).toBeNull();
    });

    it("não lança erro quando o storage falha", () => {
      vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
        throw new Error("QuotaExceededError");
      });

      expect(() => rememberPostAuthRedirect("/matches/abc")).not.toThrow();
    });
  });

  describe("readPostAuthRedirect", () => {
    it("devolve o caminho gravado", () => {
      rememberPostAuthRedirect("/matches/abc-123");

      expect(readPostAuthRedirect()).toBe("/matches/abc-123");
    });

    it("devolve null quando nada foi gravado", () => {
      expect(readPostAuthRedirect()).toBeNull();
    });

    it("aceita a validade limite de exatamente 24 h", () => {
      vi.useFakeTimers({ toFake: ["Date"] });
      vi.setSystemTime(new Date("2026-12-07T12:00:00Z"));
      rememberPostAuthRedirect("/matches/abc");

      vi.setSystemTime(new Date(Date.now() + DAY_MS));

      expect(readPostAuthRedirect()).toBe("/matches/abc");
    });

    it("entrada com mais de 24 h é apagada e devolve null", () => {
      vi.useFakeTimers({ toFake: ["Date"] });
      vi.setSystemTime(new Date("2026-12-07T12:00:00Z"));
      rememberPostAuthRedirect("/matches/abc");

      vi.setSystemTime(new Date(Date.now() + DAY_MS + 1));

      expect(readPostAuthRedirect()).toBeNull();
      expect(window.localStorage.getItem(STORAGE_KEY)).toBeNull();
    });

    it("JSON quebrado é apagado e devolve null", () => {
      window.localStorage.setItem(STORAGE_KEY, "{não é json");

      expect(readPostAuthRedirect()).toBeNull();
      expect(window.localStorage.getItem(STORAGE_KEY)).toBeNull();
    });

    it("valor guardado com destino de outra origem é revalidado, apagado e devolve null", () => {
      window.localStorage.setItem(
        STORAGE_KEY,
        JSON.stringify({ path: "//evil.com", savedAt: Date.now() }),
      );

      expect(readPostAuthRedirect()).toBeNull();
      expect(window.localStorage.getItem(STORAGE_KEY)).toBeNull();
    });

    it("valor guardado apontando para tela de autenticação é descartado", () => {
      window.localStorage.setItem(
        STORAGE_KEY,
        JSON.stringify({ path: "/login", savedAt: Date.now() }),
      );

      expect(readPostAuthRedirect()).toBeNull();
    });

    it("não lança erro quando o storage falha na leitura", () => {
      vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
        throw new Error("SecurityError");
      });

      expect(() => readPostAuthRedirect()).not.toThrow();
      expect(readPostAuthRedirect()).toBeNull();
    });
  });

  describe("clearPostAuthRedirect", () => {
    it("remove o destino guardado", () => {
      rememberPostAuthRedirect("/matches/abc");

      clearPostAuthRedirect();

      expect(window.localStorage.getItem(STORAGE_KEY)).toBeNull();
      expect(readPostAuthRedirect()).toBeNull();
    });

    it("não lança erro quando o storage falha", () => {
      vi.spyOn(Storage.prototype, "removeItem").mockImplementation(() => {
        throw new Error("SecurityError");
      });

      expect(() => clearPostAuthRedirect()).not.toThrow();
    });
  });

  describe("parseSafeRedirectTarget / resolveSafeRedirectTarget", () => {
    it("aceita caminho relativo e preserva query", () => {
      expect(parseSafeRedirectTarget("/matches/1?x=2")).toBe("/matches/1?x=2");
    });

    it("devolve null para valor vazio ou open redirect", () => {
      expect(parseSafeRedirectTarget("")).toBeNull();
      expect(parseSafeRedirectTarget("//evil.example.com")).toBeNull();
      expect(parseSafeRedirectTarget("/\t/evil.example.com")).toBeNull();
    });

    it("resolveSafeRedirectTarget cai em /perfil quando inválido", () => {
      expect(resolveSafeRedirectTarget("//evil.example.com")).toBe("/perfil");
      expect(resolveSafeRedirectTarget("")).toBe("/perfil");
      expect(resolveSafeRedirectTarget("/matches/1")).toBe("/matches/1");
    });
  });
});
