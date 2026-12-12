"use client";

import { useCallback, useEffect, useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { useAuth } from "@/lib/auth-context";
import {
  acceptInvitation,
  createGroup,
  declineInvitation,
  fetchGroups,
  fetchMyInvitations,
  groupErrorMessage,
  type GroupSummary,
  type PendingInvitation,
} from "@/lib/groups";

type Data =
  | { kind: "loading" }
  | { kind: "error" }
  | { kind: "ready"; groups: GroupSummary[]; invitations: PendingInvitation[] };

/**
 * Página `/grupos` (spec 0024): meus convites pendentes (aceitar/recusar), meus
 * grupos e o formulário de criação. Protegida como as demais rotas autenticadas.
 */
export function GroupsView() {
  const router = useRouter();
  const auth = useAuth();
  const authenticated = auth.status === "authenticated";
  const [data, setData] = useState<Data>({ kind: "loading" });
  const [name, setName] = useState("");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace("/login?redirect=%2Fgrupos");
    }
  }, [auth.status, router]);

  const [attempt, setAttempt] = useState(0);
  const reload = useCallback(() => setAttempt((value) => value + 1), []);

  useEffect(() => {
    if (!authenticated) {
      return;
    }
    let active = true;
    void (async () => {
      const [groups, invitations] = await Promise.all([
        fetchGroups(),
        fetchMyInvitations(),
      ]);
      if (!active) {
        return;
      }
      setData(
        groups.kind === "ok" && invitations.kind === "ok"
          ? {
              kind: "ready",
              groups: groups.value,
              invitations: invitations.value,
            }
          : { kind: "error" },
      );
    })();
    return () => {
      active = false;
    };
  }, [authenticated, attempt]);

  if (!authenticated) {
    return (
      <main className="flex flex-1 flex-col items-center justify-center bg-background px-6 py-16 text-foreground">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </main>
    );
  }

  async function handleCreate(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setMessage(null);
    const result = await createGroup(name);
    setBusy(false);
    if (result.kind === "ok") {
      router.push(`/grupos/${result.value.id}`);
      return;
    }
    setMessage(
      result.kind === "failed"
        ? groupErrorMessage(result.code)
        : "Sua sessão expirou. Entre de novo.",
    );
  }

  async function respond(groupId: string, accept: boolean) {
    setBusy(true);
    setMessage(null);
    const result = await (accept
      ? acceptInvitation(groupId)
      : declineInvitation(groupId));
    setBusy(false);
    if (result.kind === "failed") {
      setMessage(groupErrorMessage(result.code));
    }
    reload();
  }

  return (
    <main className="flex flex-1 flex-col items-center gap-6 bg-background px-6 py-16 text-foreground">
      <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
        Meus grupos
      </h1>

      <div className="flex w-full max-w-2xl flex-col gap-6">
        {message && (
          <p
            role="alert"
            data-testid="groups-message"
            className="text-sm text-destructive"
          >
            {message}
          </p>
        )}

        {data.kind === "loading" && (
          <p
            data-testid="groups-loading"
            className="text-sm text-muted-foreground"
          >
            Carregando…
          </p>
        )}

        {data.kind === "error" && (
          <div className="flex flex-col items-start gap-2">
            <p
              role="status"
              data-testid="groups-error"
              className="text-sm text-muted-foreground"
            >
              Não foi possível carregar seus grupos agora.
            </p>
            <Button
              type="button"
              variant="outline"
              onClick={() => {
                setData({ kind: "loading" });
                reload();
              }}
              data-testid="groups-retry"
            >
              Tentar de novo
            </Button>
          </div>
        )}

        {data.kind === "ready" && data.invitations.length > 0 && (
          <section
            data-testid="groups-invitations"
            className="flex flex-col gap-3 rounded-lg border border-border bg-card p-6 text-card-foreground"
          >
            <h2 className="font-display text-xl font-semibold uppercase tracking-tight">
              Meus convites
            </h2>
            <ul className="flex flex-col gap-3">
              {data.invitations.map((invitation) => (
                <li
                  key={invitation.groupId}
                  data-testid={`invitation-${invitation.groupId}`}
                  className="flex flex-col gap-2 rounded-lg border border-border p-3"
                >
                  <p className="text-sm">
                    <strong>{invitation.creatorDisplayName}</strong> convidou
                    você para o grupo <strong>{invitation.groupName}</strong>
                  </p>
                  <div className="flex gap-2">
                    <Button
                      type="button"
                      disabled={busy}
                      onClick={() => void respond(invitation.groupId, true)}
                      data-testid={`invitation-accept-${invitation.groupId}`}
                    >
                      Aceitar
                    </Button>
                    <Button
                      type="button"
                      variant="outline"
                      disabled={busy}
                      onClick={() => void respond(invitation.groupId, false)}
                      data-testid={`invitation-decline-${invitation.groupId}`}
                    >
                      Recusar
                    </Button>
                  </div>
                </li>
              ))}
            </ul>
          </section>
        )}

        {data.kind === "ready" && (
          <section className="flex flex-col gap-3 rounded-lg border border-border bg-card p-6 text-card-foreground">
            <h2 className="font-display text-xl font-semibold uppercase tracking-tight">
              Minhas turmas
            </h2>
            {data.groups.length === 0 ? (
              <p
                data-testid="groups-empty"
                className="text-sm text-muted-foreground"
              >
                Você ainda não está em nenhum grupo. Crie o da sua turma abaixo.
              </p>
            ) : (
              <ul data-testid="groups-list" className="flex flex-col gap-2">
                {data.groups.map((group) => (
                  <li key={group.id}>
                    <Link
                      href={`/grupos/${group.id}`}
                      data-testid={`group-item-${group.id}`}
                      className="flex items-center justify-between rounded-lg border border-border p-3 text-sm font-medium hover:bg-muted"
                    >
                      <span>{group.name}</span>
                      <span className="text-xs text-muted-foreground">
                        {group.memberCount}{" "}
                        {group.memberCount === 1 ? "pessoa" : "pessoas"}
                        {group.isCreator ? " · criador" : ""}
                      </span>
                    </Link>
                  </li>
                ))}
              </ul>
            )}
          </section>
        )}

        <form
          onSubmit={handleCreate}
          className="flex flex-col gap-2 rounded-lg border border-border bg-card p-6 text-card-foreground"
        >
          <label htmlFor="group-name" className="text-sm font-semibold">
            Criar um grupo
          </label>
          <div className="flex gap-2">
            <Input
              id="group-name"
              data-testid="groups-create-name"
              value={name}
              maxLength={60}
              placeholder="Ex.: Turma da quinta"
              onChange={(event) => setName(event.target.value)}
            />
            <Button
              type="submit"
              disabled={busy || name.trim().length < 2}
              data-testid="groups-create-submit"
            >
              Criar
            </Button>
          </div>
        </form>
      </div>
    </main>
  );
}
