"use client";

import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type FormEvent,
} from "react";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { Button } from "@/components/ui/button";
import { useAuth } from "@/lib/auth-context";
import {
  DM_MAX_LENGTH,
  REPORT_REASON_MAX_LENGTH,
  fetchMessages,
  reportConversation,
  sendDirectMessage,
  sendErrorMessage,
  setBlocked,
  type DirectMessage,
  type Loaded,
  type DmPage,
} from "@/lib/messages";

const POLL_INTERVAL_MS = 10_000;

type Status = "loading" | "ready" | "gone" | "error";

function mergeById(current: DirectMessage[], incoming: DirectMessage[]) {
  const seen = new Set(current.map((message) => message.id));
  const fresh = incoming.filter((message) => !seen.has(message.id));
  return fresh.length === 0
    ? current
    : [...current, ...fresh].sort((a, b) => a.id - b.id);
}

function formatTime(iso: string): string {
  return new Intl.DateTimeFormat("pt-BR", {
    day: "2-digit",
    month: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    timeZone: "America/Sao_Paulo",
  }).format(new Date(iso));
}

/**
 * Página `/mensagens/[id]` (spec 0027): conversa 1:1 com atualização a cada ~10 s
 * por cursor (pausa com a aba oculta; para no primeiro 404), envio, bloqueio e
 * denúncia. O bloqueio feito pela outra pessoa nunca aparece aqui.
 */
export function ConversationView() {
  const router = useRouter();
  const auth = useAuth();
  const { id } = useParams<{ id: string }>();
  const authenticated = auth.status === "authenticated";

  const [status, setStatus] = useState<Status>("loading");
  const [messages, setMessages] = useState<DirectMessage[]>([]);
  const [counterpart, setCounterpart] = useState("");
  const [blockedByMe, setBlockedByMe] = useState(false);
  const [canWrite, setCanWrite] = useState(true);
  const [hasOlder, setHasOlder] = useState(false);
  const [text, setText] = useState("");
  const [sending, setSending] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const [reporting, setReporting] = useState(false);
  const [reason, setReason] = useState("");

  const lastIdRef = useRef(0);
  const firstIdRef = useRef<number | null>(null);
  const stoppedRef = useRef(false);
  const readyRef = useRef(false);
  const listRef = useRef<HTMLUListElement | null>(null);
  const stickToBottomRef = useRef(true);

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace(
        `/login?redirect=${encodeURIComponent(`/mensagens/${id}`)}`,
      );
    }
  }, [auth.status, router, id]);

  const absorb = useCallback((incoming: DirectMessage[]) => {
    if (incoming.length === 0) {
      return;
    }
    lastIdRef.current = Math.max(
      lastIdRef.current,
      ...incoming.map((message) => message.id),
    );
    const smallest = Math.min(...incoming.map((message) => message.id));
    firstIdRef.current =
      firstIdRef.current === null
        ? smallest
        : Math.min(firstIdRef.current, smallest);
    setMessages((current) => mergeById(current, incoming));
  }, []);

  const redirectToLogin = useCallback(() => {
    stoppedRef.current = true;
    router.replace(`/login?redirect=${encodeURIComponent(`/mensagens/${id}`)}`);
  }, [router, id]);

  const applyInitial = useCallback(
    (result: Loaded<DmPage>) => {
      if (stoppedRef.current) {
        return;
      }
      if (result.kind === "unauthorized") {
        redirectToLogin();
        return;
      }
      if (result.kind === "gone") {
        stoppedRef.current = true;
        setStatus("gone");
        return;
      }
      if (result.kind === "failed") {
        setStatus("error");
        return;
      }
      absorb(result.value.items);
      setCounterpart(result.value.counterpartName);
      setBlockedByMe(result.value.blockedByMe);
      setCanWrite(result.value.canWrite);
      setHasOlder(result.value.hasMore);
      setStatus("ready");
    },
    [absorb, redirectToLogin],
  );

  const poll = useCallback(async () => {
    let more = true;
    while (more && !stoppedRef.current) {
      const result = await fetchMessages(id, { after: lastIdRef.current });
      if (stoppedRef.current) {
        return;
      }
      if (result.kind === "unauthorized") {
        redirectToLogin();
        return;
      }
      if (result.kind === "gone") {
        stoppedRef.current = true;
        setStatus("gone");
        return;
      }
      if (result.kind === "failed") {
        return;
      }
      absorb(result.value.items);
      setBlockedByMe(result.value.blockedByMe);
      setCanWrite(result.value.canWrite);
      more = result.value.hasMore && result.value.items.length > 0;
    }
  }, [id, absorb, redirectToLogin]);

  useEffect(() => {
    if (!authenticated) {
      return;
    }
    stoppedRef.current = false;
    void (async () => {
      applyInitial(await fetchMessages(id));
    })();
    const timer = window.setInterval(() => {
      if (document.hidden || !readyRef.current) {
        return;
      }
      void poll();
    }, POLL_INTERVAL_MS);
    return () => {
      stoppedRef.current = true;
      window.clearInterval(timer);
    };
  }, [authenticated, id, applyInitial, poll]);

  useEffect(() => {
    // O polling só começa depois da carga inicial.
    readyRef.current = status === "ready";
  }, [status]);

  useEffect(() => {
    const list = listRef.current;
    if (list && stickToBottomRef.current) {
      list.scrollTop = list.scrollHeight;
    }
  }, [messages]);

  if (!authenticated) {
    return (
      <main className="flex flex-1 flex-col items-center justify-center bg-background px-6 py-16 text-foreground">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </main>
    );
  }

  const handleGone = () => {
    stoppedRef.current = true;
    setStatus("gone");
  };

  const loadOlder = async () => {
    const before = firstIdRef.current;
    if (before === null) {
      return;
    }
    const result = await fetchMessages(id, { before });
    if (result.kind === "unauthorized") {
      redirectToLogin();
    } else if (result.kind === "gone") {
      handleGone();
    } else if (result.kind === "ok") {
      stickToBottomRef.current = false;
      absorb(result.value.items);
      setHasOlder(result.value.hasMore);
    }
  };

  const send = async (event: FormEvent) => {
    event.preventDefault();
    const trimmed = text.trim();
    if (trimmed.length === 0 || sending) {
      return;
    }
    setSending(true);
    setNotice(null);
    const result = await sendDirectMessage(id, trimmed);
    setSending(false);
    if (result.kind === "ok") {
      stickToBottomRef.current = true;
      absorb([result.value]);
      setText("");
    } else if (result.kind === "unauthorized") {
      redirectToLogin();
    } else if (result.kind === "gone") {
      handleGone();
    } else {
      setNotice(sendErrorMessage(result.code));
    }
  };

  const toggleBlock = async () => {
    const next = !blockedByMe;
    setNotice(null);
    const result = await setBlocked(id, next);
    if (result.kind === "ok") {
      setBlockedByMe(next);
      setCanWrite(!next);
    } else if (result.kind === "unauthorized") {
      redirectToLogin();
    } else if (result.kind === "gone") {
      handleGone();
    } else {
      setNotice("Não foi possível concluir agora. Tente de novo.");
    }
  };

  const report = async (event: FormEvent) => {
    event.preventDefault();
    setNotice(null);
    const result = await reportConversation(id, reason);
    if (result.kind === "ok") {
      setReporting(false);
      setReason("");
      setNotice("Denúncia enviada. Obrigado por avisar.");
    } else if (result.kind === "unauthorized") {
      redirectToLogin();
    } else if (result.kind === "gone") {
      handleGone();
    } else {
      setNotice(
        result.code === "invalid-report"
          ? "O motivo deve ter até 500 caracteres."
          : "Não foi possível enviar a denúncia agora.",
      );
    }
  };

  return (
    <main className="mx-auto flex w-full max-w-xl flex-1 flex-col gap-4 bg-background px-6 py-10 text-foreground">
      <Link
        href="/mensagens"
        className="text-sm font-medium underline underline-offset-4"
      >
        Mensagens
      </Link>
      <h1
        className="font-display text-3xl font-bold uppercase"
        data-testid="conversation-title"
      >
        {status === "ready" ? counterpart : "Conversa"}
      </h1>

      {status === "loading" && (
        <p
          className="text-sm text-muted-foreground"
          data-testid="conversation-loading"
        >
          Carregando a conversa…
        </p>
      )}

      {status === "error" && (
        <div className="flex flex-col gap-2" role="status">
          <p className="text-sm" data-testid="conversation-error">
            Não deu para carregar a conversa agora.
          </p>
          <Button
            variant="outline"
            size="sm"
            onClick={() => {
              setStatus("loading");
              void (async () => {
                applyInitial(await fetchMessages(id));
              })();
            }}
            data-testid="conversation-retry"
          >
            Tentar de novo
          </Button>
        </div>
      )}

      {status === "gone" && (
        <p className="text-sm" role="status" data-testid="conversation-gone">
          Esta conversa não existe ou você não tem acesso a ela.
        </p>
      )}

      {status === "ready" && (
        <>
          <div className="flex flex-wrap gap-2">
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={() => void toggleBlock()}
              data-testid="conversation-block"
            >
              {blockedByMe ? "Desbloquear" : "Bloquear"}
            </Button>
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={() => setReporting((value) => !value)}
              data-testid="conversation-report-toggle"
            >
              Denunciar
            </Button>
          </div>

          {reporting && (
            <form
              onSubmit={report}
              className="flex flex-col gap-2"
              data-testid="conversation-report-form"
            >
              <label htmlFor="report-reason" className="text-sm font-medium">
                Motivo (opcional)
              </label>
              <textarea
                id="report-reason"
                data-testid="conversation-report-reason"
                value={reason}
                maxLength={REPORT_REASON_MAX_LENGTH}
                rows={2}
                onChange={(event) => setReason(event.target.value)}
                className="rounded-lg border border-border bg-background p-2 text-sm"
              />
              <p className="text-xs text-muted-foreground">
                As últimas mensagens da conversa são enviadas à moderação.
              </p>
              <Button
                type="submit"
                size="sm"
                data-testid="conversation-report-submit"
              >
                Enviar denúncia
              </Button>
            </form>
          )}

          {blockedByMe && (
            <p
              className="text-sm text-muted-foreground"
              data-testid="conversation-blocked"
            >
              Você bloqueou esta pessoa. As mensagens antigas continuam aqui.
            </p>
          )}

          {hasOlder && (
            <Button
              variant="outline"
              size="sm"
              onClick={() => void loadOlder()}
              data-testid="conversation-load-older"
            >
              Ver mensagens anteriores
            </Button>
          )}

          {messages.length === 0 ? (
            <p
              className="text-sm text-muted-foreground"
              data-testid="conversation-empty"
            >
              Nenhuma mensagem ainda. Diga oi!
            </p>
          ) : (
            <ul
              ref={listRef}
              onScroll={(event) => {
                const el = event.currentTarget;
                stickToBottomRef.current =
                  el.scrollHeight - el.scrollTop - el.clientHeight < 48;
              }}
              aria-live="polite"
              className="flex max-h-96 flex-col gap-2 overflow-y-auto"
              data-testid="conversation-messages"
            >
              {messages.map((message) => (
                <li
                  key={message.id}
                  data-testid="conversation-message"
                  className={`flex max-w-[85%] flex-col gap-0.5 rounded-xl px-3 py-2 text-sm ${
                    message.isMine
                      ? "self-end bg-primary/10"
                      : "self-start bg-muted"
                  }`}
                >
                  <span className="text-xs font-semibold text-muted-foreground">
                    {message.isMine ? "Você" : counterpart} ·{" "}
                    {formatTime(message.createdAt)}
                  </span>
                  {message.text === null ? (
                    <span className="italic text-muted-foreground">
                      mensagem removida
                    </span>
                  ) : (
                    <span className="whitespace-pre-wrap break-words">
                      {message.text}
                    </span>
                  )}
                </li>
              ))}
            </ul>
          )}

          {notice && (
            <p
              role="status"
              className="text-sm text-muted-foreground"
              data-testid="conversation-notice"
            >
              {notice}
            </p>
          )}

          {canWrite && (
            <form onSubmit={send} className="flex flex-col gap-2">
              <label htmlFor="dm-input" className="sr-only">
                Mensagem
              </label>
              <textarea
                id="dm-input"
                data-testid="conversation-input"
                value={text}
                maxLength={DM_MAX_LENGTH}
                rows={2}
                disabled={sending}
                onChange={(event) => setText(event.target.value)}
                className="rounded-lg border border-border bg-background p-2 text-sm"
                placeholder="Escreva uma mensagem"
              />
              <div className="flex items-center justify-between gap-2">
                <span className="text-xs text-muted-foreground">
                  {text.length}/{DM_MAX_LENGTH}
                </span>
                <Button
                  type="submit"
                  size="sm"
                  disabled={sending || text.trim().length === 0}
                  data-testid="conversation-send"
                >
                  {sending ? "Enviando…" : "Enviar"}
                </Button>
              </div>
            </form>
          )}
        </>
      )}
    </main>
  );
}
