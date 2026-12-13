"use client";

import { useCallback, useEffect, useRef, useState } from "react";

import { Button } from "@/components/ui/button";
import { SectionTitle, Surface } from "@/components/ui/page";
import {
  CHAT_MAX_LENGTH,
  chatSendErrorMessage,
  fetchChat,
  sendChatMessage,
  type ChatListAction,
  type ChatMessage,
} from "@/lib/chat";

const POLL_INTERVAL_MS = 10_000;

type Status = "loading" | "ready" | "gone" | "error";

function mergeById(current: ChatMessage[], incoming: ChatMessage[]) {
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
 * Chat da ocorrência na tela de detalhes (spec 0026, ADR 0030). Mostrado só a
 * quem tem acesso (organizador ou participante confirmado). Atualiza sozinho a
 * cada ~10 s por cursor (`after`), pausa com a aba oculta e para no primeiro
 * `404` (acesso perdido). Texto nulo = mensagem removida.
 */
export function MatchChat({
  matchId,
  occurrenceId,
  onUnauthorized,
}: {
  matchId: string;
  occurrenceId: string;
  onUnauthorized: () => void;
}) {
  const [status, setStatus] = useState<Status>("loading");
  const [messages, setMessages] = useState<ChatMessage[]>([]);
  const [canWrite, setCanWrite] = useState(false);
  const [hasOlder, setHasOlder] = useState(false);
  const [text, setText] = useState("");
  const [sending, setSending] = useState(false);
  const [sendError, setSendError] = useState<string | null>(null);

  const lastIdRef = useRef(0);
  const firstIdRef = useRef<number | null>(null);
  const stoppedRef = useRef(false);
  const readyRef = useRef(false);
  const unauthorizedRef = useRef(onUnauthorized);
  const listRef = useRef<HTMLUListElement | null>(null);
  const stickToBottomRef = useRef(true);

  useEffect(() => {
    unauthorizedRef.current = onUnauthorized;
  }, [onUnauthorized]);

  const absorb = useCallback((incoming: ChatMessage[]) => {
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

  const applyInitial = useCallback(
    (result: ChatListAction) => {
      if (stoppedRef.current) {
        return;
      }
      if (result.kind === "unauthorized") {
        stoppedRef.current = true;
        unauthorizedRef.current();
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
      absorb(result.page.items);
      setCanWrite(result.page.canWrite);
      setHasOlder(result.page.hasMore);
      setStatus("ready");
    },
    [absorb],
  );

  const poll = useCallback(async () => {
    let more = true;
    while (more && !stoppedRef.current) {
      const result = await fetchChat(matchId, occurrenceId, {
        after: lastIdRef.current,
      });
      if (stoppedRef.current) {
        return;
      }
      if (result.kind === "unauthorized") {
        stoppedRef.current = true;
        unauthorizedRef.current();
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
      absorb(result.page.items);
      setCanWrite(result.page.canWrite);
      more = result.page.hasMore && result.page.items.length > 0;
    }
  }, [matchId, occurrenceId, absorb]);

  useEffect(() => {
    stoppedRef.current = false;
    void (async () => {
      applyInitial(await fetchChat(matchId, occurrenceId));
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
  }, [applyInitial, matchId, occurrenceId, poll]);

  useEffect(() => {
    // O polling só começa depois da carga inicial.
    readyRef.current = status === "ready";
  }, [status]);

  useEffect(() => {
    if (status === "ready" && window.location.hash === "#chat") {
      document.getElementById("chat")?.scrollIntoView();
    }
  }, [status]);

  useEffect(() => {
    const list = listRef.current;
    if (list && stickToBottomRef.current) {
      list.scrollTop = list.scrollHeight;
    }
  }, [messages]);

  const loadOlder = async () => {
    const before = firstIdRef.current;
    if (before === null) {
      return;
    }
    const result = await fetchChat(matchId, occurrenceId, { before });
    if (result.kind === "unauthorized") {
      unauthorizedRef.current();
      return;
    }
    if (result.kind === "gone") {
      stoppedRef.current = true;
      setStatus("gone");
      return;
    }
    if (result.kind === "ok") {
      stickToBottomRef.current = false;
      absorb(result.page.items);
      setHasOlder(result.page.hasMore);
    }
  };

  const send = async (event: React.FormEvent) => {
    event.preventDefault();
    const trimmed = text.trim();
    if (trimmed.length === 0 || sending) {
      return;
    }
    setSending(true);
    setSendError(null);
    const result = await sendChatMessage(matchId, occurrenceId, trimmed);
    setSending(false);
    if (result.kind === "ok") {
      stickToBottomRef.current = true;
      absorb([result.message]);
      setText("");
      return;
    }
    if (result.kind === "unauthorized") {
      unauthorizedRef.current();
      return;
    }
    if (result.kind === "gone") {
      stoppedRef.current = true;
      setStatus("gone");
      return;
    }
    if (result.kind === "closed") {
      setCanWrite(false);
      return;
    }
    setSendError(chatSendErrorMessage(result.code));
  };

  return (
    <Surface
      id="chat"
      aria-labelledby="match-chat-title"
      data-testid="match-chat"
      className="gap-3"
    >
      <SectionTitle id="match-chat-title" className="text-[22px]">
        Conversa da partida
      </SectionTitle>

      {status === "loading" && (
        <p className="text-sm text-muted-foreground" data-testid="chat-loading">
          Carregando a conversa…
        </p>
      )}

      {status === "error" && (
        <div className="flex flex-col gap-2" role="status">
          <p className="text-sm" data-testid="chat-load-error">
            Não deu para carregar a conversa agora.
          </p>
          <Button
            variant="outline"
            size="sm"
            className="self-start"
            onClick={() => {
              setStatus("loading");
              void (async () => {
                applyInitial(await fetchChat(matchId, occurrenceId));
              })();
            }}
            data-testid="chat-retry"
          >
            Tentar de novo
          </Button>
        </div>
      )}

      {status === "gone" && (
        <p className="text-sm" role="status" data-testid="chat-gone">
          Você não participa mais deste chat.
        </p>
      )}

      {status === "ready" && (
        <>
          {hasOlder && (
            <Button
              variant="outline"
              size="sm"
              className="self-center"
              onClick={() => void loadOlder()}
              data-testid="chat-load-older"
            >
              Ver mensagens anteriores
            </Button>
          )}

          {messages.length === 0 ? (
            <p
              className="text-sm text-muted-foreground"
              data-testid="chat-empty"
            >
              Nenhuma mensagem ainda. Comece a conversa!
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
              className="flex max-h-96 flex-col gap-2 overflow-y-auto overscroll-contain"
              data-testid="chat-messages"
            >
              {messages.map((message) => (
                <li
                  key={message.id}
                  data-testid="chat-message"
                  className={`flex max-w-[85%] flex-col gap-0.5 rounded-2xl px-3.5 py-2.5 text-sm ${
                    message.isMine
                      ? "self-end rounded-br-md bg-primary text-primary-foreground"
                      : "self-start rounded-bl-md bg-muted"
                  }`}
                >
                  <span
                    className={`text-xs font-semibold ${
                      message.isMine
                        ? "text-primary-foreground/80"
                        : "text-muted-foreground"
                    }`}
                  >
                    {message.isMine ? "Você" : message.authorName} ·{" "}
                    {formatTime(message.createdAt)}
                  </span>
                  {message.text === null ? (
                    <span className="italic opacity-80">mensagem removida</span>
                  ) : (
                    <span className="whitespace-pre-wrap break-words">
                      {message.text}
                    </span>
                  )}
                </li>
              ))}
            </ul>
          )}

          {canWrite ? (
            <form onSubmit={send} className="flex flex-col gap-2">
              <label htmlFor="chat-input" className="sr-only">
                Mensagem
              </label>
              <textarea
                id="chat-input"
                data-testid="chat-input"
                value={text}
                maxLength={CHAT_MAX_LENGTH}
                rows={2}
                disabled={sending}
                onChange={(event) => setText(event.target.value)}
                className="min-h-16 w-full rounded-xl border border-border bg-surface px-4 py-3 text-base text-foreground outline-none placeholder:text-muted-foreground hover:border-muted-foreground/50 focus-visible:border-ring focus-visible:bg-background focus-visible:ring-3 focus-visible:ring-ring/40 disabled:opacity-50"
                placeholder="Escreva uma mensagem"
              />
              {sendError && (
                <p
                  role="alert"
                  className="text-sm font-medium text-danger"
                  data-testid="chat-send-error"
                >
                  {sendError}
                </p>
              )}
              <div className="flex items-center justify-between gap-2">
                <span className="text-xs text-muted-foreground">
                  {text.length}/{CHAT_MAX_LENGTH}
                </span>
                <Button
                  type="submit"
                  size="sm"
                  disabled={sending || text.trim().length === 0}
                  data-testid="chat-send"
                >
                  {sending ? "Enviando…" : "Enviar"}
                </Button>
              </div>
            </form>
          ) : (
            <p
              className="text-sm text-muted-foreground"
              data-testid="chat-closed"
            >
              Chat encerrado: só leitura.
            </p>
          )}
        </>
      )}
    </Surface>
  );
}
