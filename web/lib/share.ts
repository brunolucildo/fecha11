/**
 * Compartilhamento do link da partida (spec 0009, R5,
 * `.plans/0009-match-details-plan.md`, Abordagem 9). Usa `navigator.share`
 * quando existir; senão copia a URL para a área de transferência. O texto
 * compartilhado leva só nome + tagline da marca (nenhum dado sensível), e a
 * URL nunca carrega latitude/longitude.
 */

export const SHARE_TAGLINE = "Faltou jogador? A gente fecha o time.";

export type ShareOutcome = "shared" | "copied" | "cancelled" | "failed";

function isAbortError(error: unknown): boolean {
  return error instanceof DOMException && error.name === "AbortError";
}

export async function shareMatch(input: {
  name: string;
  url: string;
}): Promise<ShareOutcome> {
  if (
    typeof navigator !== "undefined" &&
    typeof navigator.share === "function"
  ) {
    try {
      await navigator.share({
        title: input.name,
        text: `${input.name} — ${SHARE_TAGLINE}`,
        url: input.url,
      });
      return "shared";
    } catch (error) {
      // Cancelar a folha de compartilhamento não é erro.
      if (isAbortError(error)) {
        return "cancelled";
      }
      return "failed";
    }
  }

  try {
    await navigator.clipboard.writeText(
      `${input.name} — ${SHARE_TAGLINE}
${input.url}`,
    );
    return "copied";
  } catch {
    return "failed";
  }
}
