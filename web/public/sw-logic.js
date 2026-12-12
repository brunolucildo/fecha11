/*
 * Lógica pura do service worker de push (spec 0020). Fica separada de `sw.js`
 * (que só liga os eventos) para ser testada no Vitest. UMD mínimo: no worker
 * expõe `self.Fecha11PushLogic`; no Node/Vitest, `module.exports`.
 */
(function (root, factory) {
  const logic = factory();
  if (typeof module === "object" && module.exports) {
    module.exports = logic;
  } else {
    root.Fecha11PushLogic = logic;
  }
})(typeof self !== "undefined" ? self : globalThis, function () {
  const FALLBACK_TITLE = "Fecha11";
  const FALLBACK_URL = "/notificacoes";

  /** Lê o payload `{ title, body, url, tag }`; qualquer coisa fora disso vira um aviso genérico. */
  function parsePushPayload(text) {
    let data = null;
    try {
      data = text ? JSON.parse(text) : null;
    } catch {
      data = null;
    }
    const isObject = data !== null && typeof data === "object";
    const pick = (key) =>
      isObject && typeof data[key] === "string" && data[key].length > 0
        ? data[key]
        : undefined;

    return {
      title: pick("title") ?? FALLBACK_TITLE,
      body: pick("body") ?? "",
      url: pick("url") ?? FALLBACK_URL,
      tag: pick("tag"),
    };
  }

  /**
   * Só abre caminhos da própria origem: relativo começando com uma única `/`
   * (rejeita `//host` e `/\host`) ou URL absoluta da mesma origem. O resto
   * cai em `/notificacoes`.
   */
  function safeUrl(url, origin) {
    if (typeof url !== "string" || url.length === 0) {
      return FALLBACK_URL;
    }
    if (url.startsWith("/")) {
      if (url.startsWith("//") || url.startsWith("/\\")) {
        return FALLBACK_URL;
      }
      return url;
    }
    try {
      const parsed = new URL(url);
      if (parsed.origin === origin) {
        return parsed.pathname + parsed.search + parsed.hash;
      }
    } catch {
      // URL inválida: cai no fallback.
    }
    return FALLBACK_URL;
  }

  /** Primeira aba da mesma origem, para focar em vez de abrir outra. */
  function findClientToFocus(windowClients, origin) {
    return (
      windowClients.find((client) => {
        try {
          return new URL(client.url).origin === origin;
        } catch {
          return false;
        }
      }) ?? null
    );
  }

  return { parsePushPayload, safeUrl, findClientToFocus, FALLBACK_URL };
});
