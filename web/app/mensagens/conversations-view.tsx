"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { Button } from "@/components/ui/button";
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
      <main className="flex flex-1 flex-col items-center justify-center bg-background px-6 py-16 text-foreground">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </main>
    );
  }

  return (
    <main className="mx-auto flex w-full max-w-xl flex-1 flex-col gap-4 bg-background px-6 py-10 text-foreground">
      <Link
        href="/perfil"
        className="text-sm font-medium underline underline-offset-4"
      >
        Meu perfil
      </Link>
      <h1 className="font-display text-3xl font-bold uppercase">Mensagens</h1>

      {state.kind === "loading" && (
        <p
          className="text-sm text-muted-foreground"
          data-testid="conversations-loading"
        >
          Carregando…
        </p>
      )}

      {state.kind === "error" && (
        <div className="flex flex-col gap-2" role="status">
          <p className="text-sm" data-testid="conversations-error">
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
        <p
          className="text-sm text-muted-foreground"
          data-testid="conversations-empty"
        >
          Você ainda não tem conversas. Para falar com alguém, use o botão
          &quot;Enviar mensagem&quot; na tela da partida ou do grupo.
        </p>
      )}

      {state.kind === "ready" && state.items.length > 0 && (
        <ul className="flex flex-col gap-2" data-testid="conversations-list">
          {state.items.map((item) => (
            <li key={item.id}>
              <Link
                href={`/mensagens/${item.id}`}
                data-testid={`conversation-${item.id}`}
                className="flex flex-col gap-0.5 rounded-lg border border-border bg-card p-3 text-sm hover:bg-muted"
              >
                <span className="flex items-center justify-between gap-2">
                  <span className="font-semibold">
                    {item.counterpartName}
                    {item.blockedByMe ? " · bloqueada" : ""}
                  </span>
                  <span className="flex items-center gap-2 text-xs text-muted-foreground">
                    {item.unread && (
                      <span
                        className="rounded-full bg-primary px-2 py-0.5 text-primary-foreground"
                        data-testid={`conversation-unread-${item.id}`}
                      >
                        Nova
                      </span>
                    )}
                    {item.lastMessageAt ? formatWhen(item.lastMessageAt) : ""}
                  </span>
                </span>
                <span className="truncate text-muted-foreground">
                  {item.preview ?? "Diga oi"}
                </span>
              </Link>
            </li>
          ))}
        </ul>
      )}
    </main>
  );
}
