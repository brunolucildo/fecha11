import { readErrorCode } from "@/lib/api-error";
import { apiFetch } from "@/lib/session";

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

/**
 * Link curto compartilhável (spec 0038, R11, R12, R18). Código de 8 caracteres
 * do alfabeto sem ambíguos (sem `i`, `l`, `o`, `0`, `1`); a URL curta é
 * `<origem>/p/<código>` e nunca leva coordenadas nem dado pessoal.
 */

export const SHARE_CODE_REGEX = /^[abcdefghjkmnpqrstuvwxyz23456789]{8}$/;

const GUID_REGEX =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function isValidShareCode(code: string): boolean {
  return SHARE_CODE_REGEX.test(code);
}

export function normalizeShareCode(code: string): string {
  return code.trim().toLowerCase();
}

export function isValidOccurrenceId(value: string): boolean {
  return GUID_REGEX.test(value);
}

export function buildShareUrl(input: {
  origin: string;
  shareCode: string;
  occurrenceId?: string | null;
}): string {
  const origin = input.origin.replace(/\/+$/, "");
  const base = `${origin}/p/${encodeURIComponent(input.shareCode)}`;
  return input.occurrenceId
    ? `${base}?occurrenceId=${encodeURIComponent(input.occurrenceId)}`
    : base;
}

/** Origem do navegador (só em componentes cliente), sem domínio fixo no código. */
export function getShareOrigin(): string {
  return window.location.origin;
}

const shareDateFormatter = new Intl.DateTimeFormat("pt-BR", {
  weekday: "long",
  day: "2-digit",
  month: "2-digit",
  hour: "2-digit",
  minute: "2-digit",
  timeZone: "America/Sao_Paulo",
});

/**
 * Texto curto para colar em mensagem: nome, data/hora (Brasília), bairro e
 * cidade (quando existirem), link (opcional, para o Telegram, que recebe o
 * link à parte) e a tagline. Nunca rua, número, coordenadas ou nomes.
 */
export function buildShareText(input: {
  name: string;
  startsAt: string;
  neighborhood?: string | null;
  city?: string | null;
  url?: string;
}): string {
  const place = [input.neighborhood, input.city]
    .filter((part): part is string => Boolean(part && part.trim()))
    .join(", ");
  const lines = [
    input.name,
    shareDateFormatter.format(new Date(input.startsAt)),
  ];
  if (place) {
    lines.push(place);
  }
  if (input.url) {
    lines.push(input.url);
  }
  lines.push("", SHARE_TAGLINE);
  return lines.join("\n");
}

export function buildWhatsAppUrl(text: string): string {
  return `https://wa.me/?text=${encodeURIComponent(text)}`;
}

export function buildTelegramUrl(url: string, text: string): string {
  return `https://t.me/share/url?url=${encodeURIComponent(url)}&text=${encodeURIComponent(text)}`;
}

export type RegenerateShareCodeResult =
  | { ok: true; shareCode: string }
  | { ok: false; code: string; message: string };

const REGENERATE_MESSAGES: Record<string, string> = {
  "not-organizer": "Só quem organiza a partida pode gerar um novo link.",
  "match-not-found": "Partida não encontrada.",
  "match-cancelled": "Partida cancelada não pode ter o link trocado.",
};
const REGENERATE_RATE_LIMITED_MESSAGE =
  "Muitas trocas de link seguidas. Tente de novo em instantes.";
const REGENERATE_NETWORK_MESSAGE =
  "Não foi possível falar com o servidor agora. Verifique sua conexão e tente de novo.";
const REGENERATE_GENERIC_MESSAGE =
  "Não foi possível gerar um novo link agora. Tente novamente.";

/** `POST /api/v1/matches/{id}/share-code/regenerate` (só o organizador, R18). */
export async function regenerateShareCode(
  matchId: string,
): Promise<RegenerateShareCodeResult> {
  try {
    const response = await apiFetch(
      `/api/v1/matches/${encodeURIComponent(matchId)}/share-code/regenerate`,
      { method: "POST" },
    );
    if (response.ok) {
      const body = (await response.json()) as { shareCode: string };
      return { ok: true, shareCode: body.shareCode };
    }
    if (response.status === 429) {
      return {
        ok: false,
        code: "rate-limited",
        message: REGENERATE_RATE_LIMITED_MESSAGE,
      };
    }
    const code = await readErrorCode(response);
    return {
      ok: false,
      code: code ?? `http-${response.status}`,
      message:
        (code && REGENERATE_MESSAGES[code]) || REGENERATE_GENERIC_MESSAGE,
    };
  } catch {
    return {
      ok: false,
      code: "network",
      message: REGENERATE_NETWORK_MESSAGE,
    };
  }
}
