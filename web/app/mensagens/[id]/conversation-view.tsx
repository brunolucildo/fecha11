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
import { ArrowLeft, AlertCircle, SendHorizontal } from "lucide-react";
import { Button } from "@/components/ui/button";
import { PageShell } from "@/components/ui/page";
import { UserAvatar } from "@/components/ui/user-avatar";
import { textareaClassName } from "@/components/match-form-fields";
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
  const [counterpartPhotoUrl, setCounterpartPhotoUrl] = useState<string | null>(
    null,
  );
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
      setCounterpartPhotoUrl(result.value.counterpartPhotoUrl ?? null);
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
      <PageShell className="items-center justify-center">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </PageShell>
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
    <PageShell className="gap-4 pt-4 md:pt-8">
      <div className="flex items-center gap-3">
        <Link
          href="/mensagens"
          className="inline-flex size-11 shrink-0 items-center justify-center rounded-full border border-border bg-card outline-none hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50"
        >
          <ArrowLeft aria-hidden="true" className="size-5" />
          <span className="sr-only">Mensagens</span>
        </Link>
        {status === "ready" && (
          <UserAvatar
            photoUrl={counterpartPhotoUrl}
            name={counterpart}
            className="size-12"
          />
        )}
        <h1
          className="headline min-w-0 truncate text-3xl"
          data-testid="conversation-title"
        >
          {status === "ready" ? counterpart : "Conversa"}
        </h1>
      </div>

      {status === "loading" && (
        <p
          className="text-sm text-muted-foreground"
          data-testid="conversation-loading"
        >
          Carregando a conversa…
        </p>
      )}

      {status === "error" && (
        <div
          className="flex flex-col items-start gap-3 rounded-xl bg-danger-bg px-5 py-4 text-danger"
          role="status"
        >
          <p
            className="flex items-center gap-2 text-sm font-medium"
            data-testid="conversation-error"
          >
            <AlertCircle aria-hidden="true" className="size-4 shrink-0" />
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
        <p
          className="rounded-xl border-2 border-dashed border-border px-5 py-6 text-sm text-muted-foreground"
          role="status"
          data-testid="conversation-gone"
        >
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
              className="flex flex-col gap-3 rounded-xl border border-border bg-card p-4"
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
                className={textareaClassName}
              />
              <p className="text-sm text-muted-foreground">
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
              className="rounded-xl bg-warning-bg px-4 py-3 text-sm font-medium text-warning"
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
              className="rounded-xl border-2 border-dashed border-border px-5 py-6 text-sm text-muted-foreground"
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
              className="flex max-h-[calc(100dvh-24rem)] min-h-48 flex-col gap-2 overflow-y-auto py-1"
              data-testid="conversation-messages"
            >
              {messages.map((message) => (
                <li
                  key={message.id}
                  data-testid="conversation-message"
                  className={`flex max-w-[85%] flex-col gap-1 px-4 py-2.5 text-[15px] ${
                    message.isMine
                      ? "self-end rounded-2xl rounded-br-md bg-brand-band text-brand-on-band"
                      : "self-start rounded-2xl rounded-bl-md border border-border bg-card"
                  }`}
                >
                  <span
                    className={`text-xs font-semibold ${message.isMine ? "text-brand-on-band/70" : "text-muted-foreground"}`}
                  >
                    {message.isMine ? "Você" : counterpart} ·{" "}
                    {formatTime(message.createdAt)}
                  </span>
                  {message.text === null ? (
                    <span className="italic opacity-70">mensagem removida</span>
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
              className="rounded-xl bg-muted px-4 py-3 text-sm text-foreground"
              data-testid="conversation-notice"
            >
              {notice}
            </p>
          )}

          {canWrite && (
            <form
              onSubmit={send}
              className="sticky bottom-(--app-bottom-nav-h) z-10 -mx-5 flex flex-col gap-1 bg-background px-5 py-3 shadow-bar md:static md:mx-0 md:p-0 md:shadow-none"
            >
              <label htmlFor="dm-input" className="sr-only">
                Mensagem
              </label>
              <div className="flex items-end gap-2">
                <textarea
                  id="dm-input"
                  data-testid="conversation-input"
                  value={text}
                  maxLength={DM_MAX_LENGTH}
                  rows={1}
                  disabled={sending}
                  onChange={(event) => setText(event.target.value)}
                  className={`${textareaClassName} max-h-32 min-h-12 flex-1 rounded-3xl py-3`}
                  placeholder="Escreva uma mensagem"
                />
                <Button
                  type="submit"
                  size="icon-lg"
                  disabled={sending || text.trim().length === 0}
                  data-testid="conversation-send"
                  variant="brand"
                >
                  <SendHorizontal aria-hidden="true" />
                  <span className="sr-only">
                    {sending ? "Enviando…" : "Enviar"}
                  </span>
                </Button>
              </div>
              <span className="px-2 text-xs text-muted-foreground">
                {text.length}/{DM_MAX_LENGTH}
              </span>
            </form>
          )}
        </>
      )}
    </PageShell>
  );
}
