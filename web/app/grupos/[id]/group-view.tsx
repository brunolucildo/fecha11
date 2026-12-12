"use client";

import { useCallback, useEffect, useState, type FormEvent } from "react";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { Button } from "@/components/ui/button";
import { StartConversationButton } from "@/components/start-conversation-button";
import { Input } from "@/components/ui/input";
import { useAuth } from "@/lib/auth-context";
import {
  cancelInvitation,
  deleteGroup,
  fetchGroup,
  groupErrorMessage,
  inviteToGroup,
  leaveGroup,
  removeMember,
  type Action,
  type GroupDetail,
} from "@/lib/groups";

type State =
  | { kind: "loading" }
  | { kind: "error" }
  | { kind: "not-found" }
  | { kind: "ready"; group: GroupDetail };

/**
 * Página `/grupos/[id]` (spec 0024): membros, convites pendentes, convidar
 * (só o criador), remover, sair (membro) e excluir (criador). Quem não é membro
 * vê "grupo não encontrado" (a API não distingue inexistente de proibido).
 */
export function GroupView() {
  const router = useRouter();
  const auth = useAuth();
  const { id } = useParams<{ id: string }>();
  const authenticated = auth.status === "authenticated";
  const [state, setState] = useState<State>({ kind: "loading" });
  const [query, setQuery] = useState("");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const [confirming, setConfirming] = useState(false);

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace(`/login?redirect=${encodeURIComponent(`/grupos/${id}`)}`);
    }
  }, [auth.status, router, id]);

  const [attempt, setAttempt] = useState(0);
  const reload = useCallback(() => setAttempt((value) => value + 1), []);

  useEffect(() => {
    if (!authenticated) {
      return;
    }
    let active = true;
    void (async () => {
      const result = await fetchGroup(id);
      if (!active) {
        return;
      }
      if (result.kind === "ok") {
        setState({ kind: "ready", group: result.value });
      } else if (result.kind === "not-found") {
        setState({ kind: "not-found" });
      } else {
        setState({ kind: "error" });
      }
    })();
    return () => {
      active = false;
    };
  }, [authenticated, id, attempt]);

  if (!authenticated) {
    return (
      <main className="flex flex-1 flex-col items-center justify-center bg-background px-6 py-16 text-foreground">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </main>
    );
  }

  /** Executa uma ação, mostra o erro específico e recarrega; `leave` volta para a lista. */
  async function run<T>(action: Promise<Action<T>>, goBack = false) {
    setBusy(true);
    setMessage(null);
    const result = await action;
    setBusy(false);
    if (result.kind === "ok") {
      if (goBack) {
        router.push("/grupos");
        return true;
      }
      reload();
      return true;
    }
    setMessage(
      result.kind === "failed"
        ? groupErrorMessage(result.code)
        : "Sua sessão expirou. Entre de novo.",
    );
    reload();
    return false;
  }

  async function handleInvite(event: FormEvent) {
    event.preventDefault();
    if (await run(inviteToGroup(id, query.trim()))) {
      setQuery("");
    }
  }

  const header = (
    <Link
      href="/grupos"
      className="text-sm font-medium text-foreground underline underline-offset-4"
    >
      Meus grupos
    </Link>
  );

  if (state.kind === "loading") {
    return (
      <main className="flex flex-1 flex-col items-center justify-center bg-background px-6 py-16 text-foreground">
        <p
          data-testid="group-loading"
          className="text-sm text-muted-foreground"
        >
          Carregando…
        </p>
      </main>
    );
  }

  if (state.kind === "not-found" || state.kind === "error") {
    return (
      <main className="flex flex-1 flex-col items-center gap-4 bg-background px-6 py-16 text-foreground">
        <p
          role="status"
          data-testid="group-error"
          className="text-sm text-muted-foreground"
        >
          {state.kind === "not-found"
            ? "Grupo não encontrado."
            : "Não foi possível carregar o grupo agora."}
        </p>
        {state.kind === "error" && (
          <Button
            type="button"
            variant="outline"
            onClick={() => {
              setState({ kind: "loading" });
              reload();
            }}
            data-testid="group-retry"
          >
            Tentar de novo
          </Button>
        )}
        {header}
      </main>
    );
  }

  const { group } = state;
  const alone = group.members.length === 1 && group.invitations.length === 0;

  return (
    <main className="flex flex-1 flex-col items-center gap-6 bg-background px-6 py-16 text-foreground">
      <h1
        data-testid="group-name"
        className="font-display text-2xl font-semibold uppercase tracking-tight"
      >
        {group.name}
      </h1>
      {header}

      <div className="flex w-full max-w-2xl flex-col gap-6">
        {message && (
          <p
            role="alert"
            data-testid="group-message"
            className="text-sm text-destructive"
          >
            {message}
          </p>
        )}

        <section className="flex flex-col gap-3 rounded-lg border border-border bg-card p-6 text-card-foreground">
          <h2 className="font-display text-xl font-semibold uppercase tracking-tight">
            Membros
          </h2>
          <ul data-testid="group-members" className="flex flex-col gap-2">
            {group.members.map((member) => (
              <li
                key={member.memberId}
                data-testid={`group-member-${member.memberId}`}
                className="flex items-center justify-between gap-2 rounded-lg border border-border p-3 text-sm"
              >
                <span>
                  {member.displayName}
                  {member.isMe ? " (você)" : ""}
                  {member.role === "Creator" ? " · criador" : ""}
                </span>
                {!member.isMe && (
                  <StartConversationButton
                    target={{
                      kind: "GroupMember",
                      groupId: id,
                      memberId: member.memberId,
                    }}
                    label="Mensagem"
                    ariaLabel={`Enviar mensagem para ${member.displayName}`}
                    testId={`group-message-${member.memberId}`}
                    variant="ghost"
                  />
                )}
                {group.isCreator && !member.isMe && (
                  <Button
                    type="button"
                    variant="outline"
                    disabled={busy}
                    onClick={() => void run(removeMember(id, member.memberId))}
                    data-testid={`group-remove-${member.memberId}`}
                  >
                    Remover
                  </Button>
                )}
              </li>
            ))}
          </ul>
          {group.isCreator && alone && (
            <p
              data-testid="group-empty-hint"
              className="text-sm text-muted-foreground"
            >
              Convide seus amigos pelo e-mail ou pelo nome completo.
            </p>
          )}
        </section>

        {group.isCreator && (
          <section className="flex flex-col gap-3 rounded-lg border border-border bg-card p-6 text-card-foreground">
            <h2 className="font-display text-xl font-semibold uppercase tracking-tight">
              Convidar
            </h2>
            <form onSubmit={handleInvite} className="flex gap-2">
              <Input
                aria-label="E-mail ou nome completo"
                data-testid="group-invite-query"
                value={query}
                placeholder="E-mail ou nome completo"
                maxLength={254}
                onChange={(event) => setQuery(event.target.value)}
              />
              <Button
                type="submit"
                disabled={busy || query.trim() === ""}
                data-testid="group-invite-submit"
              >
                Convidar
              </Button>
            </form>

            {group.invitations.length > 0 && (
              <ul
                data-testid="group-invitations"
                className="flex flex-col gap-2"
              >
                {group.invitations.map((invitation) => (
                  <li
                    key={invitation.memberId}
                    data-testid={`group-invitation-${invitation.memberId}`}
                    className="flex items-center justify-between gap-2 rounded-lg border border-border p-3 text-sm"
                  >
                    <span>{invitation.displayName} · convite pendente</span>
                    <Button
                      type="button"
                      variant="outline"
                      disabled={busy}
                      onClick={() =>
                        void run(cancelInvitation(id, invitation.memberId))
                      }
                      data-testid={`group-invite-cancel-${invitation.memberId}`}
                    >
                      Cancelar convite
                    </Button>
                  </li>
                ))}
              </ul>
            )}
          </section>
        )}

        <section className="flex flex-col items-start gap-2">
          {group.isCreator ? (
            confirming ? (
              <div className="flex items-center gap-2">
                <Button
                  type="button"
                  variant="destructive"
                  disabled={busy}
                  onClick={() => void run(deleteGroup(id), true)}
                  data-testid="group-delete-confirm"
                >
                  Confirmar exclusão
                </Button>
                <Button
                  type="button"
                  variant="outline"
                  onClick={() => setConfirming(false)}
                  data-testid="group-delete-cancel"
                >
                  Voltar
                </Button>
              </div>
            ) : (
              <Button
                type="button"
                variant="outline"
                onClick={() => setConfirming(true)}
                data-testid="group-delete"
              >
                Excluir grupo
              </Button>
            )
          ) : (
            <Button
              type="button"
              variant="outline"
              disabled={busy}
              onClick={() => void run(leaveGroup(id), true)}
              data-testid="group-leave"
            >
              Sair do grupo
            </Button>
          )}
        </section>
      </div>
    </main>
  );
}
