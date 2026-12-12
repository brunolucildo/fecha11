import { readErrorCode } from "@/lib/api-error";
import { apiFetch } from "@/lib/session";

/**
 * Grupos de amigos (spec 0024, ADR 0028). Contrato do back: `/api/v1/groups`
 * (criar, listar, detalhe, excluir, sair, remover membro) e
 * `/api/v1/groups/invitations` + `/{id}/invitations` (convidar, cancelar,
 * aceitar, recusar). A API nunca devolve o `userId` de terceiros: ações sobre
 * pessoas usam o `memberId` opaco.
 */

export type GroupSummary = {
  id: string;
  name: string;
  isCreator: boolean;
  memberCount: number;
};

export type GroupMember = {
  memberId: string;
  displayName: string;
  role: "Creator" | "Member";
  isMe: boolean;
};

export type GroupInvitation = { memberId: string; displayName: string };

export type GroupDetail = {
  id: string;
  name: string;
  isCreator: boolean;
  members: GroupMember[];
  invitations: GroupInvitation[];
};

export type PendingInvitation = {
  groupId: string;
  groupName: string;
  creatorDisplayName: string;
  invitedAt: string;
};

export type Loaded<T> =
  | { kind: "ok"; value: T }
  | { kind: "unauthorized" }
  | { kind: "not-found" }
  | { kind: "error" };

export type Action<T = undefined> =
  | { kind: "ok"; value: T }
  | { kind: "unauthorized" }
  | { kind: "failed"; code: string | null };

const JSON_HEADERS = { "Content-Type": "application/json" };

const ERROR_MESSAGES: Record<string, string> = {
  "invalid-group": "O nome do grupo deve ter de 2 a 60 caracteres.",
  "group-limit-reached": "Você já criou 10 grupos. Exclua um para criar outro.",
  "invalid-invite-query": "Informe o e-mail completo ou o nome completo.",
  "cannot-invite-self": "Você já faz parte do grupo.",
  "user-not-found":
    "Não encontramos uma conta verificada com esse e-mail ou nome.",
  "user-ambiguous":
    "Há mais de uma pessoa com esse nome. Use o e-mail completo.",
  "already-member": "Essa pessoa já faz parte do grupo.",
  "already-invited": "Essa pessoa já tem um convite pendente.",
  "group-full": "O grupo atingiu o limite de 50 pessoas (membros e convites).",
  "creator-cannot-leave":
    "O criador não pode sair com outros membros. Remova-os ou exclua o grupo.",
  "not-group-creator": "Só quem criou o grupo pode fazer isso.",
  "group-not-found": "Esse grupo não existe mais.",
  "member-not-found": "Essa pessoa não está mais no grupo.",
  "invitation-not-found": "Esse convite não existe mais.",
};

const GENERIC_ERROR = "Não deu para concluir agora. Tente de novo.";

/** Mensagem específica em pt-BR para o código de erro do back (ou a genérica). */
export function groupErrorMessage(code: string | null): string {
  return (code && ERROR_MESSAGES[code]) || GENERIC_ERROR;
}

async function load<T>(
  path: string,
  pick: (body: unknown) => T,
): Promise<Loaded<T>> {
  try {
    const response = await apiFetch(path);
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (response.status === 404) {
      return { kind: "not-found" };
    }
    if (!response.ok) {
      return { kind: "error" };
    }
    return { kind: "ok", value: pick(await response.json()) };
  } catch {
    return { kind: "error" };
  }
}

async function act<T>(
  path: string,
  options: RequestInit,
  pick: (response: Response) => Promise<T>,
): Promise<Action<T>> {
  try {
    const response = await apiFetch(path, options);
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (!response.ok) {
      return { kind: "failed", code: await readErrorCode(response) };
    }
    return { kind: "ok", value: await pick(response) };
  } catch {
    return { kind: "failed", code: null };
  }
}

const none = async () => undefined;

const base = (groupId: string) =>
  `/api/v1/groups/${encodeURIComponent(groupId)}`;

export const fetchGroups = () =>
  load(
    "/api/v1/groups",
    (body) => (body as { items: GroupSummary[] }).items ?? [],
  );

export const fetchMyInvitations = () =>
  load(
    "/api/v1/groups/invitations",
    (body) => (body as { items: PendingInvitation[] }).items ?? [],
  );

export const fetchGroup = (groupId: string) =>
  load(base(groupId), (body) => body as GroupDetail);

export const createGroup = (name: string) =>
  act(
    "/api/v1/groups",
    { method: "POST", headers: JSON_HEADERS, body: JSON.stringify({ name }) },
    async (response) => (await response.json()) as GroupSummary,
  );

export const inviteToGroup = (groupId: string, query: string) =>
  act(
    `${base(groupId)}/invitations`,
    { method: "POST", headers: JSON_HEADERS, body: JSON.stringify({ query }) },
    async (response) => (await response.json()) as GroupInvitation,
  );

export const cancelInvitation = (groupId: string, memberId: string) =>
  act(
    `${base(groupId)}/invitations/${encodeURIComponent(memberId)}`,
    { method: "DELETE" },
    none,
  );

export const removeMember = (groupId: string, memberId: string) =>
  act(
    `${base(groupId)}/members/${encodeURIComponent(memberId)}`,
    { method: "DELETE" },
    none,
  );

export const leaveGroup = (groupId: string) =>
  act(`${base(groupId)}/leave`, { method: "POST" }, none);

export const deleteGroup = (groupId: string) =>
  act(base(groupId), { method: "DELETE" }, none);

export const acceptInvitation = (groupId: string) =>
  act(`${base(groupId)}/invitations/accept`, { method: "POST" }, none);

export const declineInvitation = (groupId: string) =>
  act(`${base(groupId)}/invitations/decline`, { method: "POST" }, none);
