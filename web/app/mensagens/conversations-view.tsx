"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { AlertCircle } from "lucide-react";
import { Button } from "@/components/ui/button";
import { EmptyState } from "@/components/ui/empty-state";
import { PageShell, PageTitle } from "@/components/ui/page";
import { UserAvatar } from "@/components/ui/user-avatar";
import { useAuth } from "@/lib/auth-context";
import { fetchConversations, type ConversationItem } from "@/lib/messages";

type State =
  | { kind: "loading" }
  | { kind: "error" }
  | { kind: "ready"; items: ConversationItem[] };

function formatWhen(iso: string): string {
  return new Intl.DateTimeFormat("pt-BR", {
    day: "2-digit",
    month: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    timeZone: "America/Sao_Paulo",
  }).format(new Date(iso));
}

/**
 * Página `/mensagens` (spec 0027): lista de conversas diretas, a mais recente
 * primeiro, com indicador de não lida. Não há botão "nova conversa": conversas
 * começam pelo contexto (partida, grupo, painel do organizador).
 */
export function ConversationsView() {
  const router = useRouter();
  const auth = useAuth();
  const authenticated = auth.status === "authenticated";
  const [state, setState] = useState<State>({ kind: "loading" });
  const [attempt, setAttempt] = useState(0);
  const reload = useCallback(() => {
    setState({ kind: "loading" });
    setAttempt((value) => value + 1);
  }, []);

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace("/login?redirect=%2Fmensagens");
    }
  }, [auth.status, router]);

  useEffect(() => {
    if (!authenticated) {
      return;
    }
    let active = true;
    void (async () => {
      const result = await fetchConversations();
      if (!active) {
        return;
      }
      if (result.kind === "unauthorized") {
        router.replace("/login?redirect=%2Fmensagens");
        return;
      }
      setState(
        result.kind === "ok"
          ? { kind: "ready", items: result.value }
          : { kind: "error" },
      );
    })();
    return () => {
      active = false;
    };
  }, [authenticated, router, attempt]);

  if (!authenticated) {
    return (
      <PageShell className="items-center justify-center">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </PageShell>
    );
  }

  return (
    <PageShell>
      <PageTitle
        title="Mensagens"
        actions={
          <Link
            href="/perfil"
            className="inline-flex min-h-11 items-center text-sm font-semibold text-primary underline-offset-4 hover:underline"
          >
            Meu perfil
          </Link>
        }
      />

      {state.kind === "loading" && (
        <p
          className="text-sm text-muted-foreground"
          data-testid="conversations-loading"
        >
          Carregando…
        </p>
      )}

      {state.kind === "error" && (
        <div
          className="flex flex-col items-start gap-3 rounded-xl bg-danger-bg px-5 py-4 text-danger"
          role="status"
        >
          <p
            className="flex items-center gap-2 text-sm font-medium"
            data-testid="conversations-error"
          >
            <AlertCircle aria-hidden="true" className="size-4 shrink-0" />
            Não deu para carregar as conversas agora.
          </p>
          <Button
            variant="outline"
            size="sm"
            onClick={reload}
            data-testid="conversations-retry"
          >
            Tentar de novo
          </Button>
        </div>
      )}

      {state.kind === "ready" && state.items.length === 0 && (
        <EmptyState
          title="Ninguém puxou papo ainda"
          data-testid="conversations-empty"
        >
          Você ainda não tem conversas. Para falar com alguém, use o botão
          &quot;Enviar mensagem&quot; na tela da partida ou do grupo.
        </EmptyState>
      )}

      {state.kind === "ready" && state.items.length > 0 && (
        <ul
          className="flex flex-col overflow-hidden rounded-xl border border-border bg-card"
          data-testid="conversations-list"
        >
          {state.items.map((item) => (
            <li
              key={item.id}
              className="border-b border-border last:border-b-0"
            >
              <Link
                href={`/mensagens/${item.id}`}
                data-testid={`conversation-${item.id}`}
                className="flex min-h-[72px] items-center gap-3 px-4 py-3 outline-none transition-colors hover:bg-muted focus-visible:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50 focus-visible:ring-inset"
              >
                <UserAvatar
                  photoUrl={item.counterpartPhotoUrl}
                  name={item.counterpartName}
                  emphasis={item.unread}
                  className="size-12"
                />
                <span className="flex min-w-0 flex-1 flex-col gap-0.5">
                  <span className="flex items-baseline justify-between gap-2">
                    <span
                      className={`truncate text-[15px] ${item.unread ? "font-bold" : "font-semibold"}`}
                    >
                      {item.counterpartName}
                      {item.blockedByMe ? " · bloqueada" : ""}
                    </span>
                    <span className="shrink-0 text-xs text-muted-foreground">
                      {item.lastMessageAt ? formatWhen(item.lastMessageAt) : ""}
                    </span>
                  </span>
                  <span className="flex items-center justify-between gap-2">
                    <span
                      className={`truncate text-sm ${item.unread ? "text-foreground" : "text-muted-foreground"}`}
                    >
                      {item.preview ?? "Diga oi"}
                    </span>
                    {item.unread && (
                      <span
                        className="shrink-0 rounded-full bg-primary px-2.5 py-1 text-xs leading-none font-semibold text-primary-foreground"
                        data-testid={`conversation-unread-${item.id}`}
                      >
                        Nova
                      </span>
                    )}
                  </span>
                </span>
              </Link>
            </li>
          ))}
        </ul>
      )}
    </PageShell>
  );
}
