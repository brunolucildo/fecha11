import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SHARE_TAGLINE, shareMatch } from "@/lib/share";

/**
 * Tester, Fatia 2a de `.plans/0009-match-details-plan.md` (R5): `shareMatch`
 * usa `navigator.share` quando existe (título, texto com a tagline, url);
 * senão copia a URL com `navigator.clipboard`; cancelar a folha (AbortError)
 * não é erro; a URL nunca carrega latitude/longitude.
 *
 * `navigator.share`/`navigator.clipboard` não existem no jsdom: são definidos
 * e removidos por teste.
 */

const NAME = "Pelada da Quarta";
const URL_TO_SHARE =
  "http://localhost:3000/matches/0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";

function setNavigator(name: "share" | "clipboard", value: unknown) {
  Object.defineProperty(navigator, name, {
    configurable: true,
    writable: true,
    value,
  });
}

function removeNavigator(name: "share" | "clipboard") {
  Reflect.deleteProperty(navigator, name);
}

describe("shareMatch (lib/share.ts)", () => {
  beforeEach(() => {
    removeNavigator("share");
    removeNavigator("clipboard");
  });

  afterEach(() => {
    removeNavigator("share");
    removeNavigator("clipboard");
    vi.restoreAllMocks();
  });

  it("tem a tagline oficial da marca", () => {
    expect(SHARE_TAGLINE).toBe("Faltou jogador? A gente fecha o time.");
  });

  it("com navigator.share, envia título = nome, texto = nome + tagline e a url, e devolve 'shared'", async () => {
    const share = vi.fn().mockResolvedValue(undefined);
    setNavigator("share", share);

    const outcome = await shareMatch({ name: NAME, url: URL_TO_SHARE });

    expect(outcome).toBe("shared");
    expect(share).toHaveBeenCalledTimes(1);
    expect(share).toHaveBeenCalledWith({
      title: NAME,
      text: `${NAME} — ${SHARE_TAGLINE}`,
      url: URL_TO_SHARE,
    });
  });

  it("com navigator.share, não usa a área de transferência", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    setNavigator("share", vi.fn().mockResolvedValue(undefined));
    setNavigator("clipboard", { writeText });

    await shareMatch({ name: NAME, url: URL_TO_SHARE });

    expect(writeText).not.toHaveBeenCalled();
  });

  it("cancelar a folha (AbortError) devolve 'cancelled', não 'failed'", async () => {
    setNavigator(
      "share",
      vi.fn().mockRejectedValue(new DOMException("cancelled", "AbortError")),
    );

    await expect(shareMatch({ name: NAME, url: URL_TO_SHARE })).resolves.toBe(
      "cancelled",
    );
  });

  it("outro erro do navigator.share devolve 'failed'", async () => {
    setNavigator(
      "share",
      vi.fn().mockRejectedValue(new Error("NotAllowedError")),
    );

    await expect(shareMatch({ name: NAME, url: URL_TO_SHARE })).resolves.toBe(
      "failed",
    );
  });

  it("sem navigator.share, copia nome + tagline + url para a área de transferência e devolve 'copied'", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    setNavigator("clipboard", { writeText });

    const outcome = await shareMatch({ name: NAME, url: URL_TO_SHARE });

    expect(outcome).toBe("copied");
    // Fallback: nome + tagline, quebra de linha, url (sem navigator.share).
    expect(writeText).toHaveBeenCalledWith(
      `${NAME} — ${SHARE_TAGLINE}\n${URL_TO_SHARE}`,
    );
  });

  it("sem navigator.share e com clipboard rejeitado, devolve 'failed'", async () => {
    setNavigator("clipboard", {
      writeText: vi.fn().mockRejectedValue(new Error("denied")),
    });

    await expect(shareMatch({ name: NAME, url: URL_TO_SHARE })).resolves.toBe(
      "failed",
    );
  });
});
