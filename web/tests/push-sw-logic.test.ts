import { createRequire } from "node:module";
import path from "node:path";
import { describe, expect, it } from "vitest";

/**
 * Spec 0020 (A9): lógica pura do service worker (`public/sw-logic.js`) e a
 * fiação de `public/sw.js` (todo push usa `waitUntil(showNotification)`; o
 * clique só abre URL da própria origem e foca aba aberta).
 */

type Logic = {
  parsePushPayload: (text: string) => {
    title: string;
    body: string;
    url: string;
    tag?: string;
  };
  safeUrl: (url: unknown, origin: string) => string;
  findClientToFocus: (
    clients: { url: string }[],
    origin: string,
  ) => { url: string } | null;
};

const require_ = createRequire(import.meta.url);
const logic = require_(
  path.resolve(__dirname, "../public/sw-logic.js"),
) as Logic;

const ORIGIN = "https://fecha11.example";

describe("parsePushPayload", () => {
  it("lê title/body/url/tag", () => {
    expect(
      logic.parsePushPayload(
        JSON.stringify({ title: "T", body: "B", url: "/matches/1", tag: "x" }),
      ),
    ).toEqual({ title: "T", body: "B", url: "/matches/1", tag: "x" });
  });

  it.each(["", "não é json", "null", "[]", "123", '{"title":1}'])(
    "payload inválido (%j) vira aviso genérico",
    (text) => {
      const parsed = logic.parsePushPayload(text);
      expect(parsed.title).toBe("Fecha11");
      expect(parsed.url).toBe("/notificacoes");
      expect(parsed.body).toBe("");
    },
  );
});

describe("safeUrl", () => {
  it.each([
    ["/matches/1", "/matches/1"],
    ["/matches/1?occurrenceId=a#b", "/matches/1?occurrenceId=a#b"],
    [`${ORIGIN}/notificacoes?x=1`, "/notificacoes?x=1"],
  ])("aceita %s", (input, expected) => {
    expect(logic.safeUrl(input, ORIGIN)).toBe(expected);
  });

  it.each([
    "//evil.example/x",
    "/\\evil.example",
    "https://evil.example/x",
    "javascript:alert(1)",
    "data:text/html,x",
    "matches/1",
    "",
    null,
    undefined,
    42,
  ])("rejeita %s e cai em /notificacoes", (input) => {
    expect(logic.safeUrl(input, ORIGIN)).toBe("/notificacoes");
  });
});

describe("findClientToFocus", () => {
  it("escolhe a primeira aba da mesma origem", () => {
    const clients = [
      { url: "https://outro.example/" },
      { url: `${ORIGIN}/explorar` },
      { url: `${ORIGIN}/login` },
    ];
    expect(logic.findClientToFocus(clients, ORIGIN)).toBe(clients[1]);
  });

  it("devolve null sem aba da origem", () => {
    expect(
      logic.findClientToFocus([{ url: "https://outro.example/" }], ORIGIN),
    ).toBeNull();
    expect(logic.findClientToFocus([], ORIGIN)).toBeNull();
  });
});

describe("public/sw.js", () => {
  type Listener = (event: unknown) => void;

  function loadWorker(clients: {
    matchAll: () => Promise<unknown[]>;
    openWindow: (url: string) => Promise<unknown>;
  }) {
    const listeners = new Map<string, Listener>();
    const shown: { title: string; options: Record<string, unknown> }[] = [];
    const self_ = {
      location: { origin: ORIGIN },
      Fecha11PushLogic: logic,
      skipWaiting: () => undefined,
      clients: { claim: () => Promise.resolve(), ...clients },
      registration: {
        showNotification: (title: string, options: Record<string, unknown>) => {
          shown.push({ title, options });
          return Promise.resolve();
        },
      },
      addEventListener: (type: string, listener: Listener) => {
        listeners.set(type, listener);
      },
    };
    const fs = require_("node:fs") as typeof import("node:fs");
    const source = fs.readFileSync(
      path.resolve(__dirname, "../public/sw.js"),
      "utf8",
    );
    new Function("self", "importScripts", source)(self_, () => undefined);
    return { listeners, shown };
  }

  it("push mostra a notificação dentro de waitUntil", async () => {
    const { listeners, shown } = loadWorker({
      matchAll: async () => [],
      openWindow: async () => null,
    });
    const waits: Promise<unknown>[] = [];
    listeners.get("push")?.({
      data: {
        text: () =>
          JSON.stringify({ title: "Vaga", body: "ok", url: "/m", tag: "t" }),
      },
      waitUntil: (promise: Promise<unknown>) => waits.push(promise),
    });
    await Promise.all(waits);

    expect(waits).toHaveLength(1);
    expect(shown[0].title).toBe("Vaga");
    expect(shown[0].options).toMatchObject({ body: "ok", tag: "t" });
    expect(shown[0].options.data).toEqual({ url: "/m" });
  });

  it("push sem dados ainda mostra um aviso genérico", async () => {
    const { listeners, shown } = loadWorker({
      matchAll: async () => [],
      openWindow: async () => null,
    });
    const waits: Promise<unknown>[] = [];
    listeners.get("push")?.({
      data: null,
      waitUntil: (promise: Promise<unknown>) => waits.push(promise),
    });
    await Promise.all(waits);
    expect(shown[0].title).toBe("Fecha11");
  });

  it("clique foca e navega a aba aberta da mesma origem", async () => {
    const focus = async () => undefined;
    const navigated: string[] = [];
    const tab = {
      url: `${ORIGIN}/explorar`,
      focus,
      navigate: async (url: string) => {
        navigated.push(url);
      },
    };
    const opened: string[] = [];
    const { listeners } = loadWorker({
      matchAll: async () => [tab],
      openWindow: async (url) => {
        opened.push(url);
        return null;
      },
    });
    const waits: Promise<unknown>[] = [];
    let closed = false;
    listeners.get("notificationclick")?.({
      notification: {
        close: () => (closed = true),
        data: { url: "/matches/9" },
      },
      waitUntil: (promise: Promise<unknown>) => waits.push(promise),
    });
    await Promise.all(waits);

    expect(closed).toBe(true);
    expect(navigated).toEqual(["/matches/9"]);
    expect(opened).toEqual([]);
  });

  it("clique sem aba abre janela, e URL de outra origem cai em /notificacoes", async () => {
    const opened: string[] = [];
    const { listeners } = loadWorker({
      matchAll: async () => [],
      openWindow: async (url) => {
        opened.push(url);
        return null;
      },
    });
    const waits: Promise<unknown>[] = [];
    listeners.get("notificationclick")?.({
      notification: {
        close: () => undefined,
        data: { url: "https://evil.example/x" },
      },
      waitUntil: (promise: Promise<unknown>) => waits.push(promise),
    });
    await Promise.all(waits);

    expect(opened).toEqual(["/notificacoes"]);
  });
});
