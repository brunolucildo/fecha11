import { readErrorCode } from "@/lib/api-error";
import { apiFetch } from "@/lib/session";

/**
 * Chat da ocorrência (spec 0026, ADR 0030):
 * `GET /api/v1/matches/{id}/occurrences/{occurrenceId}/chat?after=&before=&limit=`
 * e `POST` na mesma rota `{ text }`. Só organizador e participante confirmado
 * têm acesso; qualquer outro caso é `404 chat-not-found`. A resposta nunca traz
 * o `userId` dos autores. `text` nulo é mensagem removida.
 */

export const CHAT_MAX_LENGTH = 2000;

export type ChatMessage = {
  id: number;
  authorName: string;
  isMine: boolean;
  text: string | null;
  createdAt: string;
};

export type ChatPage = {
  items: ChatMessage[];
  canWrite: boolean;
  hasMore: boolean;
};

export type ChatCursor = { after?: number; before?: number };

export type ChatListAction =
  | { kind: "ok"; page: ChatPage }
  | { kind: "gone" }
  | { kind: "unauthorized" }
  | { kind: "failed" };

export type ChatSendAction =
  | { kind: "ok"; message: ChatMessage }
  | { kind: "gone" }
  | { kind: "closed" }
  | { kind: "unauthorized" }
  | { kind: "failed"; code: string | null };

function chatPath(matchId: string, occurrenceId: string): string {
  return `/api/v1/matches/${encodeURIComponent(matchId)}/occurrences/${encodeURIComponent(occurrenceId)}/chat`;
}

export async function fetchChat(
  matchId: string,
  occurrenceId: string,
  cursor: ChatCursor = {},
): Promise<ChatListAction> {
  const params = new URLSearchParams();
  if (cursor.after !== undefined) {
    params.set("after", String(cursor.after));
  }
  if (cursor.before !== undefined) {
    params.set("before", String(cursor.before));
  }
  const query = params.toString();
  try {
    const response = await apiFetch(
      `${chatPath(matchId, occurrenceId)}${query ? `?${query}` : ""}`,
    );
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (response.status === 404) {
      return { kind: "gone" };
    }
    if (!response.ok) {
      return { kind: "failed" };
    }
    return { kind: "ok", page: (await response.json()) as ChatPage };
  } catch {
    return { kind: "failed" };
  }
}

export async function sendChatMessage(
  matchId: string,
  occurrenceId: string,
  text: string,
): Promise<ChatSendAction> {
  try {
    const response = await apiFetch(chatPath(matchId, occurrenceId), {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ text }),
    });
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (response.ok) {
      return { kind: "ok", message: (await response.json()) as ChatMessage };
    }
    const code = await readErrorCode(response);
    if (code === "chat-not-found") {
      return { kind: "gone" };
    }
    if (code === "chat-closed") {
      return { kind: "closed" };
    }
    return { kind: "failed", code };
  } catch {
    return { kind: "failed", code: null };
  }
}

const SEND_ERROR_MESSAGES: Record<string, string> = {
  "invalid-message": "A mensagem precisa ter de 1 a 2000 caracteres.",
};

export function chatSendErrorMessage(code: string | null): string {
  return (
    (code && SEND_ERROR_MESSAGES[code]) ||
    "Não deu para enviar agora. Sua mensagem continua no campo; tente de novo."
  );
}
