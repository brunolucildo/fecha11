import { readErrorCode } from "@/lib/api-error";
import { apiFetch } from "@/lib/session";

/**
 * Convite de grupo a uma partida (spec 0025, ADR 0029):
 * `POST /api/v1/matches/{id}/group-invites` `{ groupId }`. Vale para a próxima
 * ocorrência aberta; resultado parcial é esperado. A resposta nunca traz
 * `userId`, e-mail nem idade: só `memberId` opaco e nome.
 */

export type InvitedMember = {
  memberId: string;
  name: string;
  status: "Confirmed" | "Pending";
};

export type NotInvitedMember = {
  memberId: string;
  name: string;
  reason: string;
};

export type GroupInviteResult = {
  invited: InvitedMember[];
  notInvited: NotInvitedMember[];
};

export type GroupInviteAction =
  | { kind: "ok"; value: GroupInviteResult }
  | { kind: "unauthorized" }
  | { kind: "failed"; code: string | null };

const REASON_MESSAGES: Record<string, string> = {
  "occurrence-full": "sem vaga",
  "not-eligible": "não elegível",
  "already-reserved": "já tem vaga ou pedido",
  "already-waitlisted": "já está na lista de espera",
  declined: "cancelou a própria vaga",
  "occurrence-closed": "a data não está mais aberta",
};

/** Motivo em pt-BR (ou um texto neutro para um código desconhecido). */
export function notInvitedReason(reason: string): string {
  return REASON_MESSAGES[reason] ?? "não foi possível convidar";
}

const ERROR_MESSAGES: Record<string, string> = {
  "group-not-found": "Esse grupo não existe mais ou você não faz parte dele.",
  "not-organizer": "Só o organizador pode convidar um grupo.",
  "no-open-occurrence": "Essa partida não tem nenhuma data futura aberta.",
};

export function groupInviteErrorMessage(code: string | null): string {
  return (
    (code && ERROR_MESSAGES[code]) ||
    "Não deu para convidar a turma agora. Tente de novo."
  );
}

export async function inviteGroupToMatch(
  matchId: string,
  groupId: string,
): Promise<GroupInviteAction> {
  try {
    const response = await apiFetch(
      `/api/v1/matches/${encodeURIComponent(matchId)}/group-invites`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ groupId }),
      },
    );
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (!response.ok) {
      return { kind: "failed", code: await readErrorCode(response) };
    }
    return {
      kind: "ok",
      value: (await response.json()) as GroupInviteResult,
    };
  } catch {
    return { kind: "failed", code: null };
  }
}
