import { readErrorCode } from "@/lib/api-error";
import { apiFetch } from "@/lib/session";

/**
 * Mensagem direta 1:1 (spec 0027, ADR 0031). Contrato do back: `/api/v1/conversations`.
 * Iniciar só por contexto compartilhado (organizador da partida, membro de grupo,
 * participante da partida do organizador); o destinatário é id opaco e nenhuma resposta
 * traz `userId`. `text` nulo é mensagem removida. O bloqueio feito pela outra pessoa
 * nunca aparece: `blockedByMe` e `canWrite` só refletem o bloqueio do próprio usuário.
 */

export const DM_MAX_LENGTH = 2000;
export const REPORT_REASON_MAX_LENGTH = 500;

export type DmTarget =
  | { kind: "MatchOrganizer"; matchId: string }
  | { kind: "GroupMember"; groupId: string; memberId: string }
  | { kind: "MatchParticipant"; matchId: string; reservationId: string };

export type ConversationItem = {
  id: string;
  counterpartName: string;
  /** Spec 0034: foto do outro lado; `null` sem foto (ou se ele me bloqueou). */
  counterpartPhotoUrl?: string | null;
  lastMessageAt: string | null;
  preview: string | null;
  unread: boolean;
  blockedByMe: boolean;
};

export type DirectMessage = {
  id: number;
  isMine: boolean;
  text: string | null;
  createdAt: string;
};

export type DmPage = {
  counterpartName: string;
  counterpartPhotoUrl?: string | null;
  blockedByMe: boolean;
  canWrite: boolean;
  items: DirectMessage[];
  hasMore: boolean;
};

export type DmCursor = { after?: number; before?: number };

export type Loaded<T> =
  | { kind: "ok"; value: T }
  | { kind: "gone" }
  | { kind: "unauthorized" }
  | { kind: "failed" };

export type DmAction<T = undefined> =
  | { kind: "ok"; value: T }
  | { kind: "gone" }
  | { kind: "unauthorized" }
  | { kind: "failed"; code: string | null };

const JSON_HEADERS = { "Content-Type": "application/json" };
const BASE = "/api/v1/conversations";

async function load<T>(path: string): Promise<Loaded<T>> {
  try {
    const response = await apiFetch(path);
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (response.status === 404) {
      return { kind: "gone" };
    }
    if (!response.ok) {
      return { kind: "failed" };
    }
    return { kind: "ok", value: (await response.json()) as T };
  } catch {
    return { kind: "failed" };
  }
}

async function act<T>(
  path: string,
  init: RequestInit,
  parse: (response: Response) => Promise<T>,
): Promise<DmAction<T>> {
  try {
    const response = await apiFetch(path, init);
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (response.ok) {
      return { kind: "ok", value: await parse(response) };
    }
    const code = await readErrorCode(response);
    if (code === "conversation-not-found") {
      return { kind: "gone" };
    }
    return { kind: "failed", code };
  } catch {
    return { kind: "failed", code: null };
  }
}

export async function startConversation(
  target: DmTarget,
): Promise<DmAction<{ id: string; counterpartName: string }>> {
  return act(
    BASE,
    { method: "POST", headers: JSON_HEADERS, body: JSON.stringify(target) },
    async (response) =>
      (await response.json()) as { id: string; counterpartName: string },
  );
}

export async function fetchConversations(): Promise<
  Loaded<ConversationItem[]>
> {
  const result = await load<{ items: ConversationItem[] }>(BASE);
  return result.kind === "ok"
    ? { kind: "ok", value: result.value.items }
    : result;
}

export function fetchMessages(
  conversationId: string,
  cursor: DmCursor = {},
): Promise<Loaded<DmPage>> {
  const params = new URLSearchParams();
  if (cursor.after !== undefined) {
    params.set("after", String(cursor.after));
  }
  if (cursor.before !== undefined) {
    params.set("before", String(cursor.before));
  }
  const query = params.toString();
  return load<DmPage>(
    `${BASE}/${encodeURIComponent(conversationId)}/messages${query ? `?${query}` : ""}`,
  );
}

export function sendDirectMessage(
  conversationId: string,
  text: string,
): Promise<DmAction<DirectMessage>> {
  return act(
    `${BASE}/${encodeURIComponent(conversationId)}/messages`,
    { method: "POST", headers: JSON_HEADERS, body: JSON.stringify({ text }) },
    async (response) => (await response.json()) as DirectMessage,
  );
}

export function setBlocked(
  conversationId: string,
  blocked: boolean,
): Promise<DmAction> {
  return act(
    `${BASE}/${encodeURIComponent(conversationId)}/block`,
    { method: blocked ? "PUT" : "DELETE" },
    async () => undefined,
  );
}

export function reportConversation(
  conversationId: string,
  reason: string,
): Promise<DmAction> {
  return act(
    `${BASE}/${encodeURIComponent(conversationId)}/report`,
    {
      method: "POST",
      headers: JSON_HEADERS,
      body: JSON.stringify({ reason: reason.trim() || null }),
    },
    async () => undefined,
  );
}

const START_MESSAGES: Record<string, string> = {
  "cannot-message-self": "Você não pode enviar mensagem para si mesmo.",
};

/** O 404 de iniciar é uniforme de propósito: a mensagem nunca diz o motivo. */
export function startErrorMessage(code: string | null): string {
  return (
    (code && START_MESSAGES[code]) ||
    "Não foi possível iniciar a conversa agora."
  );
}

const SEND_MESSAGES: Record<string, string> = {
  "invalid-message": "A mensagem precisa ter de 1 a 2000 caracteres.",
  "blocked-by-me": "Você bloqueou esta pessoa. Desbloqueie para enviar.",
  "message-not-sent": "Não foi possível enviar a mensagem.",
};

export function sendErrorMessage(code: string | null): string {
  return (
    (code && SEND_MESSAGES[code]) ||
    "Não deu para enviar agora. Sua mensagem continua no campo; tente de novo."
  );
}
