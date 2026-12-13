"use client";

import { useCallback, useEffect, useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { EmptyState } from "@/components/ui/empty-state";
import {
  PageShell,
  PageTitle,
  SectionTitle,
  Surface,
} from "@/components/ui/page";
import { SlotDot } from "@/components/ui/slot-dot";
import { AlertCircle, ChevronRight } from "lucide-react";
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
      <PageShell className="items-center justify-center">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </PageShell>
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
    <PageShell width="wide">
      <PageTitle
        title="Meus grupos"
        description="A sua turma num só lugar: convide todo mundo de uma vez para as partidas."
      />

      <div className="flex w-full flex-col gap-6">
        {message && (
          <p
            role="alert"
            data-testid="groups-message"
            className="flex items-center gap-2 rounded-xl bg-danger-bg px-4 py-3 text-sm font-medium text-danger"
          >
            <AlertCircle aria-hidden="true" className="size-4 shrink-0" />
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
          <div className="flex flex-col items-start gap-3 rounded-xl bg-danger-bg px-5 py-4">
            <p
              role="status"
              data-testid="groups-error"
              className="text-sm font-medium text-danger"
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
          <Surface data-testid="groups-invitations">
            <SectionTitle>Meus convites</SectionTitle>
            <ul className="grid gap-3 md:grid-cols-2">
              {data.invitations.map((invitation) => (
                <li
                  key={invitation.groupId}
                  data-testid={`invitation-${invitation.groupId}`}
                  className="flex flex-col gap-3 rounded-xl border border-border bg-surface p-4"
                >
                  <p className="text-sm">
                    <strong>{invitation.creatorDisplayName}</strong> convidou
                    você para o grupo <strong>{invitation.groupName}</strong>
                  </p>
                  <div className="flex gap-2">
                    <Button
                      type="button"
                      size="sm"
                      disabled={busy}
                      onClick={() => void respond(invitation.groupId, true)}
                      data-testid={`invitation-accept-${invitation.groupId}`}
                    >
                      Aceitar
                    </Button>
                    <Button
                      type="button"
                      variant="outline"
                      size="sm"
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
          </Surface>
        )}

        {data.kind === "ready" && (
          <section className="flex flex-col gap-4">
            <SectionTitle>Minhas turmas</SectionTitle>
            {data.groups.length === 0 ? (
              <EmptyState
                data-testid="groups-empty"
                title="Sem turma por enquanto"
              >
                Você ainda não está em nenhum grupo. Crie o da sua turma abaixo.
              </EmptyState>
            ) : (
              <ul
                data-testid="groups-list"
                className="grid gap-3 md:grid-cols-2"
              >
                {data.groups.map((group) => (
                  <li key={group.id}>
                    <Link
                      href={`/grupos/${group.id}`}
                      data-testid={`group-item-${group.id}`}
                      className="flex min-h-24 items-center gap-3 rounded-xl border border-border bg-card p-4 shadow-card transition-[transform,box-shadow] duration-200 ease-out-quint outline-none hover:-translate-y-0.5 hover:shadow-lift focus-visible:ring-3 focus-visible:ring-ring/50"
                    >
                      <span className="flex min-w-0 flex-1 flex-col gap-2">
                        <span className="font-display text-2xl leading-none font-bold">
                          {group.name}
                        </span>
                        <span className="text-sm text-muted-foreground">
                          {group.memberCount}{" "}
                          {group.memberCount === 1 ? "pessoa" : "pessoas"}
                          {group.isCreator ? " · criador" : ""}
                        </span>
                        <span aria-hidden="true" className="flex -space-x-2">
                          {Array.from({
                            length: Math.min(group.memberCount, 4),
                          }).map((_, index) => (
                            <SlotDot
                              key={index}
                              kind="filled"
                              label=""
                              className="size-8 border-2 border-card"
                            />
                          ))}
                          <SlotDot
                            kind="empty"
                            className="size-8 border-card bg-card"
                          />
                        </span>
                      </span>
                      <ChevronRight
                        aria-hidden="true"
                        className="size-5 shrink-0 text-muted-foreground"
                      />
                    </Link>
                  </li>
                ))}
              </ul>
            )}
          </section>
        )}

        <form
          onSubmit={handleCreate}
          className="flex flex-col gap-3 rounded-xl border border-border bg-card p-5 text-card-foreground md:p-6"
        >
          <label htmlFor="group-name" className="headline text-2xl">
            Criar um grupo
          </label>
          <div className="flex flex-col gap-2 sm:flex-row">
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
    </PageShell>
  );
}
