"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { apiFetch } from "@/lib/session";
import { readErrorCode } from "@/lib/api-error";
import { Button } from "@/components/ui/button";
import { Chip } from "@/components/ui/chip";
import { SectionTitle, Surface } from "@/components/ui/page";
import { UserAvatar } from "@/components/ui/user-avatar";
import { StatusPill } from "@/components/ui/status-pill";
import {
  PAYMENT_LABELS,
  fetchPaymentSummary,
  formatBrl,
  type PaymentSummary,
  PAYMENT_NOTICE,
  paymentErrorMessage,
  setPaymentStatus,
  type PaymentStatus,
} from "@/lib/payments";
import { StartConversationButton } from "@/components/start-conversation-button";

/**
 * Painel do organizador na tela de detalhes (spec 0011, Fatia 3): pedidos
 * pendentes (aprovar/rejeitar) e confirmados (remover). Lista via
 * `GET …/occurrences/{occId}/reservations?status=&page=&pageSize=`; ações via
 * `POST …/reservations/{id}/(approve|reject|remove)`. Só o nome de exibição
 * chega do back. Depois de sucesso, ou de um 409 que indica que o estado
 * mudou, a lista é recarregada e `onChanged` pede os detalhes de novo
 * (`confirmedCount`/`availableSlots` mudam).
 */

type ReservationTab = "Pending" | "Confirmed" | "Waitlisted";
type ReservationAction = "approve" | "reject" | "remove" | "invite";

type ReservationItem = {
  reservationId: string;
  displayName: string;
  status: ReservationTab;
  createdAt: string;
  isOrganizer: boolean;
  /** Spec 0034: URL pública da foto do solicitante; `null` sem foto. */
  photoUrl?: string | null;
  /** Spec 0028: só em confirmado de partida paga que não é o organizador; senão `null`. */
  paymentStatus?: PaymentStatus | null;
};

type ReservationPage = {
  items: ReservationItem[];
  page: number;
  hasNextPage: boolean;
};

type ListState = {
  phase: "loading" | "ready" | "error";
  items: ReservationItem[];
  page: number;
  hasNextPage: boolean;
};

type ActionFeedback = {
  tone: "success" | "error";
  message: string;
  link?: { href: string; label: string };
};

const PAGE_SIZE = 20;

const TAB_LABELS: Record<ReservationTab, string> = {
  Pending: "Pedidos pendentes",
  Confirmed: "Confirmados",
  Waitlisted: "Lista de espera",
};

const EMPTY_LABELS: Record<ReservationTab, string> = {
  Pending: "Nenhum pedido no momento.",
  Confirmed: "Nenhum jogador confirmado ainda.",
  Waitlisted: "Ninguém na espera ainda.",
};

const ACTION_SUCCESS: Record<ReservationAction, string> = {
  approve: "Pedido aprovado. A vaga foi confirmada.",
  reject: "Pedido rejeitado.",
  remove: "Jogador removido. A vaga voltou a ficar livre.",
  invite: "Convite feito. A vaga foi confirmada.",
};

const GENERIC_ACTION_ERROR = "Não deu pra concluir agora. Tente de novo.";

// 409 que significam "o estado mudou": recarrega lista e detalhes.
const STALE_CODES = new Set([
  "reservation-not-pending",
  "reservation-not-confirmed",
  "reservation-not-waitlisted",
  "reservation-not-found",
  "occurrence-full",
  "occurrence-closed",
]);

function buildActionError(
  status: number,
  code: string | null,
  action: ReservationAction,
): ActionFeedback {
  const isInvite = action === "invite";
  if (status === 403 && code !== "not-organizer") {
    return {
      tone: "error",
      message: "Confirme seu e-mail para gerenciar pedidos.",
      link: { href: "/verifique-seu-email", label: "Confirmar e-mail" },
    };
  }
  switch (code) {
    case "not-organizer":
      return {
        tone: "error",
        message: "Só o organizador da partida pode fazer isso.",
      };
    case "reservation-not-pending":
      return {
        tone: "error",
        message: "Esse pedido já foi respondido. Atualizamos a lista.",
      };
    case "reservation-not-confirmed":
      return {
        tone: "error",
        message: "Esse jogador não está mais confirmado. Atualizamos a lista.",
      };
    case "reservation-not-waitlisted":
      return {
        tone: "error",
        message:
          "Essa pessoa já não está na lista de espera. Atualizamos a lista.",
      };
    case "reservation-not-found":
      return {
        tone: "error",
        message: "Pedido não encontrado. Atualizamos a lista.",
      };
    case "occurrence-full":
      return {
        tone: "error",
        message: isInvite
          ? "Não há vaga agora. Libere uma vaga para convidar."
          : "Time completo. Não há vaga livre para aprovar esse pedido.",
      };
    case "occurrence-closed":
      return {
        tone: "error",
        message: "Essa partida já foi encerrada ou cancelada.",
      };
    case "cannot-remove-organizer":
      return {
        tone: "error",
        message: "O organizador não pode ser removido da própria partida.",
      };
    case "age-not-allowed":
      return {
        tone: "error",
        message: isInvite
          ? "Essa pessoa não atende à faixa de idade da partida."
          : "Esse jogador está fora da faixa de idade da partida.",
      };
    case "birth-date-required":
      return {
        tone: "error",
        message: isInvite
          ? "Essa pessoa precisa completar o perfil (data de nascimento) para ser convidada."
          : "Esse jogador ainda não informou a data de nascimento, exigida por essa partida.",
      };
    default:
      return { tone: "error", message: GENERIC_ACTION_ERROR };
  }
}

export function OrganizerReservationsPanel({
  matchId,
  occurrenceId,
  closed,
  availableSlots,
  reloadToken,
  onChanged,
}: {
  matchId: string;
  occurrenceId: string;
  closed: boolean;
  availableSlots: number;
  reloadToken: number;
  onChanged: () => void;
}) {
  const router = useRouter();
  const [tab, setTab] = useState<ReservationTab>("Pending");
  const tabsRef = useRef<HTMLDivElement>(null);
  const [moreEnd, setMoreEnd] = useState(false);

  // Indício de mais abas à direita: só quando há overflow e ainda não chegou ao fim.
  useEffect(() => {
    const el = tabsRef.current;
    if (!el) return;
    const update = () =>
      setMoreEnd(el.scrollLeft + el.clientWidth < el.scrollWidth - 1);
    let active = true;
    const refresh = () => {
      if (active) update();
    };
    update();
    el.addEventListener("scroll", refresh, { passive: true });
    const observer =
      typeof ResizeObserver === "undefined"
        ? null
        : new ResizeObserver(refresh);
    // O scrollWidth muda com o conteúdo (ex.: troca da fonte web) mesmo sem o
    // contêiner mudar de tamanho; por isso observa também os filhos.
    observer?.observe(el);
    Array.from(el.children).forEach((child) => observer?.observe(child));
    void document.fonts?.ready.then(refresh);
    return () => {
      active = false;
      el.removeEventListener("scroll", refresh);
      observer?.disconnect();
    };
  }, []);
  const [list, setList] = useState<ListState>({
    phase: "loading",
    items: [],
    page: 1,
    hasNextPage: false,
  });
  const [loadingMore, setLoadingMore] = useState(false);
  const [busy, setBusy] = useState<string | null>(null);
  const [confirmRemoveId, setConfirmRemoveId] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<ActionFeedback | null>(null);
  const [summary, setSummary] = useState<PaymentSummary | null>(null);
  const listRequestRef = useRef(0);
  const actionRef = useRef(false);

  const basePath = `/api/v1/matches/${encodeURIComponent(matchId)}/occurrences/${encodeURIComponent(occurrenceId)}/reservations`;

  // Ref: mantém `redirectToLogin` estável mesmo se `useRouter` devolver outro objeto.
  const routerRef = useRef(router);
  useEffect(() => {
    routerRef.current = router;
  }, [router]);
  const redirectToLogin = useCallback(() => {
    routerRef.current.replace(
      `/login?redirect=${encodeURIComponent(`/matches/${matchId}?occurrenceId=${occurrenceId}`)}`,
    );
  }, [matchId, occurrenceId]);

  // Carrega a página `page` da aba. Sem `append` troca a lista (página 1);
  // com `append` acrescenta. Resposta de uma chamada antiga é descartada.
  const fetchPage = useCallback(
    async (status: ReservationTab, page: number, append: boolean) => {
      const requestId = ++listRequestRef.current;
      try {
        const response = await apiFetch(
          `${basePath}?status=${status}&page=${page}&pageSize=${PAGE_SIZE}`,
        );
        if (requestId !== listRequestRef.current) {
          return;
        }
        if (response.status === 401) {
          redirectToLogin();
          return;
        }
        if (!response.ok) {
          setList((current) => ({ ...current, phase: "error" }));
          return;
        }
        const body = (await response.json()) as ReservationPage;
        if (requestId !== listRequestRef.current) {
          return;
        }
        setList((current) => ({
          phase: "ready",
          items: append ? [...current.items, ...body.items] : body.items,
          page: body.page,
          hasNextPage: body.hasNextPage,
        }));
      } catch {
        if (requestId === listRequestRef.current) {
          setList((current) => ({ ...current, phase: "error" }));
        }
      }
    },
    [basePath, redirectToLogin],
  );

  useEffect(() => {
    // Adiada para microtask (mesmo padrão da tela): evita setState síncrono
    // dentro de efeito.
    queueMicrotask(() => void fetchPage(tab, 1, false));
  }, [fetchPage, tab, reloadToken]);

  useEffect(() => {
    if (tab !== "Confirmed") {
      return;
    }
    let active = true;
    void (async () => {
      const result = await fetchPaymentSummary(matchId, occurrenceId);
      if (active) {
        setSummary(result);
      }
    })();
    return () => {
      active = false;
    };
  }, [tab, reloadToken, matchId, occurrenceId]);

  function selectTab(next: ReservationTab) {
    if (next === tab) {
      return;
    }
    setConfirmRemoveId(null);
    setFeedback(null);
    setList({ phase: "loading", items: [], page: 1, hasNextPage: false });
    setTab(next);
  }

  function retry() {
    setList((current) => ({ ...current, phase: "loading" }));
    void fetchPage(tab, 1, false);
  }

  async function loadMore() {
    setLoadingMore(true);
    await fetchPage(tab, list.page + 1, true);
    setLoadingMore(false);
  }

  async function refreshSummary() {
    setSummary(await fetchPaymentSummary(matchId, occurrenceId));
  }

  async function runPayment(item: ReservationItem, status: PaymentStatus) {
    if (actionRef.current) {
      return;
    }
    actionRef.current = true;
    setBusy(item.reservationId);
    setFeedback(null);
    try {
      const result = await setPaymentStatus(
        matchId,
        occurrenceId,
        item.reservationId,
        status,
      );
      if (result.kind === "ok") {
        void refreshSummary();
        setList((current) => ({
          ...current,
          items: current.items.map((row) =>
            row.reservationId === item.reservationId
              ? { ...row, paymentStatus: result.status }
              : row,
          ),
        }));
      } else if (result.kind === "unauthorized") {
        redirectToLogin();
      } else {
        setFeedback({
          tone: "error",
          message: paymentErrorMessage(result.code),
        });
        void fetchPage(tab, 1, false);
      }
    } finally {
      actionRef.current = false;
      setBusy(null);
    }
  }

  async function runAction(item: ReservationItem, action: ReservationAction) {
    // Ref (não só estado): o segundo clique do mesmo tick não cria outra chamada.
    if (actionRef.current) {
      return;
    }
    actionRef.current = true;
    setBusy(item.reservationId);
    setFeedback(null);
    setConfirmRemoveId(null);

    try {
      const response = await apiFetch(
        action === "invite"
          ? `${basePath}/waitlist/${encodeURIComponent(item.reservationId)}/invite`
          : `${basePath}/${encodeURIComponent(item.reservationId)}/${action}`,
        { method: "POST" },
      );

      if (response.ok) {
        setFeedback({ tone: "success", message: ACTION_SUCCESS[action] });
        void fetchPage(tab, 1, false);
        onChanged();
        return;
      }

      if (response.status === 401) {
        redirectToLogin();
        return;
      }

      const code = await readErrorCode(response);
      setFeedback(buildActionError(response.status, code, action));
      if (code !== null && STALE_CODES.has(code)) {
        void fetchPage(tab, 1, false);
        onChanged();
      }
    } catch {
      setFeedback({ tone: "error", message: GENERIC_ACTION_ERROR });
    } finally {
      actionRef.current = false;
      setBusy(null);
    }
  }

  return (
    <Surface
      id="pedidos"
      aria-labelledby="match-details-organizer-panel-title"
      data-testid="match-details-organizer-panel"
      className="scroll-mt-4 gap-3 p-4 md:p-5"
    >
      <SectionTitle
        id="match-details-organizer-panel-title"
        tabIndex={-1}
        className="text-[22px] outline-none"
      >
        Pedidos e jogadores
      </SectionTitle>

      <div
        ref={tabsRef}
        data-testid="organizer-tabs"
        data-more-end={moreEnd ? "true" : undefined}
        // Foco por teclado traz o chip para a área visível, fora da zona esmaecida.
        onFocus={(event) =>
          event.target.scrollIntoView({ inline: "nearest", block: "nearest" })
        }
        className="no-scrollbar scroll-fade-end -mx-4 -my-1 flex gap-2 overflow-x-auto px-4 py-1 md:mx-0 md:px-0"
      >
        {(Object.keys(TAB_LABELS) as ReservationTab[]).map((key) => (
          <Chip
            key={key}
            selected={tab === key}
            aria-pressed={tab === key}
            onClick={() => selectTab(key)}
            data-testid={`organizer-tab-${key.toLowerCase()}`}
          >
            {TAB_LABELS[key]}
          </Chip>
        ))}
      </div>

      <div
        role="status"
        aria-live="polite"
        data-testid="organizer-panel-feedback"
        className="empty:hidden"
      >
        {feedback !== null && (
          <p
            role={feedback.tone === "error" ? "alert" : undefined}
            className={`flex flex-wrap items-center gap-x-3 gap-y-1 rounded-xl px-4 py-3 text-sm font-medium ${
              feedback.tone === "error"
                ? "bg-danger-bg text-danger"
                : "bg-success-bg text-success"
            }`}
          >
            <span>{feedback.message}</span>
            {feedback.link && (
              <Link
                href={feedback.link.href}
                className="inline-flex min-h-11 items-center font-semibold underline underline-offset-4"
              >
                {feedback.link.label}
              </Link>
            )}
          </p>
        )}
      </div>

      {list.phase === "loading" && (
        <p
          data-testid="organizer-list-loading"
          className="text-sm text-muted-foreground"
        >
          Carregando…
        </p>
      )}

      {list.phase === "error" && (
        <div
          role="alert"
          data-testid="organizer-list-error"
          className="flex flex-col items-start gap-3 rounded-xl bg-danger-bg px-4 py-3 text-sm font-medium text-danger"
        >
          <p>Não foi possível carregar a lista agora. Tente novamente.</p>
          <Button
            type="button"
            variant="outline"
            onClick={retry}
            data-testid="organizer-list-retry"
          >
            Tentar novamente
          </Button>
        </div>
      )}

      {list.phase === "ready" && list.items.length === 0 && (
        <p
          data-testid="organizer-list-empty"
          className="text-sm text-muted-foreground"
        >
          {EMPTY_LABELS[tab]}
        </p>
      )}

      {tab === "Waitlisted" &&
        list.phase !== "loading" &&
        list.items.length > 0 &&
        (closed || availableSlots === 0) && (
          <p
            data-testid="organizer-invite-hint"
            className="text-sm text-muted-foreground"
          >
            {closed
              ? "Partida encerrada: não dá mais pra convidar."
              : "Sem vaga livre agora. Libere uma vaga para convidar alguém da fila."}
          </p>
        )}

      {list.phase !== "loading" && list.items.length > 0 && (
        <>
          {tab === "Confirmed" && summary?.applicable && (
            <dl
              className="grid grid-cols-2 divide-x divide-border py-1 text-center text-sm"
              data-testid="payment-summary"
            >
              <div>
                <dt className="text-xs text-muted-foreground">Pagaram</dt>
                <dd
                  className="score text-lg"
                  data-testid="payment-summary-paid"
                >
                  {summary.paidCount} ({formatBrl(summary.amountPaid)})
                </dd>
              </div>
              <div>
                <dt className="text-xs text-muted-foreground">Faltam</dt>
                <dd
                  className="score text-lg"
                  data-testid="payment-summary-pending"
                >
                  {summary.pendingCount} ({formatBrl(summary.amountPending)})
                </dd>
              </div>
            </dl>
          )}
          {tab === "Confirmed" &&
            list.items.some((item) => item.paymentStatus != null) && (
              <p
                className="text-xs text-muted-foreground"
                data-testid="payment-notice"
              >
                {PAYMENT_NOTICE}
              </p>
            )}
          <ul className="flex flex-col divide-y divide-border">
            {list.items.map((item) => {
              const id = item.reservationId;
              const rowBusy = busy === id;
              return (
                <li
                  key={id}
                  data-testid={`reservation-item-${id}`}
                  className="flex flex-col gap-3 py-4 first:pt-1 last:pb-1"
                >
                  <div className="flex items-center gap-3">
                    <span aria-hidden="true" className="contents">
                      <UserAvatar
                        photoUrl={item.photoUrl}
                        name={item.displayName}
                        className="size-10"
                      />
                    </span>
                    <p className="min-w-0 flex-1 text-[15px] leading-tight font-semibold">
                      {item.displayName}
                      {item.isOrganizer && (
                        <span className="ml-2 text-xs font-medium text-muted-foreground">
                          (organizador)
                        </span>
                      )}
                    </p>
                    {!item.isOrganizer && (
                      <StartConversationButton
                        target={{
                          kind: "MatchParticipant",
                          matchId,
                          reservationId: id,
                        }}
                        label="Mensagem"
                        ariaLabel={`Enviar mensagem para ${item.displayName}`}
                        testId={`reservation-message-${id}`}
                        variant="outline"
                      />
                    )}
                  </div>
                  <div className="flex flex-wrap items-center gap-2 empty:hidden">
                    {!closed && (
                      <>
                        {tab === "Pending" && (
                          <>
                            <Button
                              type="button"
                              size="sm"
                              disabled={busy !== null}
                              aria-busy={rowBusy}
                              aria-label={`Aprovar pedido de ${item.displayName}`}
                              onClick={() => void runAction(item, "approve")}
                              data-testid={`reservation-approve-${id}`}
                            >
                              {rowBusy ? "Enviando…" : "Aprovar"}
                            </Button>
                            <Button
                              type="button"
                              variant="outline"
                              size="sm"
                              disabled={busy !== null}
                              aria-label={`Rejeitar pedido de ${item.displayName}`}
                              onClick={() => void runAction(item, "reject")}
                              data-testid={`reservation-reject-${id}`}
                            >
                              Rejeitar
                            </Button>
                          </>
                        )}
                        {tab === "Confirmed" && !item.isOrganizer && (
                          <Button
                            type="button"
                            variant="outline"
                            size="sm"
                            disabled={busy !== null}
                            aria-label={`Remover ${item.displayName} da partida`}
                            onClick={() => setConfirmRemoveId(id)}
                            data-testid={`reservation-remove-${id}`}
                          >
                            Remover
                          </Button>
                        )}
                      </>
                    )}
                    {tab === "Waitlisted" && (
                      <Button
                        type="button"
                        size="sm"
                        disabled={
                          busy !== null || closed || availableSlots === 0
                        }
                        aria-busy={rowBusy}
                        aria-label={`Convidar ${item.displayName} para a partida`}
                        onClick={() => void runAction(item, "invite")}
                        data-testid={`reservation-invite-${id}`}
                      >
                        {rowBusy ? "Enviando…" : "Convidar"}
                      </Button>
                    )}
                  </div>
                  {tab === "Confirmed" && item.paymentStatus != null && (
                    <div className="flex flex-wrap items-center gap-2 text-sm">
                      <StatusPill
                        tone={
                          item.paymentStatus === "Paid" ? "success" : "neutral"
                        }
                        data-testid={`payment-badge-${id}`}
                      >
                        {PAYMENT_LABELS[item.paymentStatus]}
                      </StatusPill>
                      <Button
                        type="button"
                        variant="outline"
                        size="sm"
                        disabled={busy !== null}
                        aria-busy={rowBusy}
                        aria-label={
                          item.paymentStatus === "Paid"
                            ? `Marcar ${item.displayName} como pendente`
                            : `Marcar ${item.displayName} como pago`
                        }
                        onClick={() =>
                          void runPayment(
                            item,
                            item.paymentStatus === "Paid" ? "Pending" : "Paid",
                          )
                        }
                        data-testid={`payment-toggle-${id}`}
                      >
                        {rowBusy
                          ? "Salvando…"
                          : item.paymentStatus === "Paid"
                            ? "Marcar como pendente"
                            : "Marcar como pago"}
                      </Button>
                    </div>
                  )}
                  {confirmRemoveId === id && (
                    <div
                      role="group"
                      aria-label={`Confirmar remoção de ${item.displayName}`}
                      className="flex flex-wrap items-center gap-2 text-sm"
                    >
                      <span className="w-full font-medium">
                        Tem certeza? A vaga volta a ficar livre.
                      </span>
                      <Button
                        type="button"
                        variant="destructive"
                        size="sm"
                        disabled={busy !== null}
                        onClick={() => void runAction(item, "remove")}
                        data-testid={`reservation-remove-confirm-${id}`}
                      >
                        {rowBusy ? "Removendo…" : "Sim, remover"}
                      </Button>
                      <Button
                        type="button"
                        variant="outline"
                        size="sm"
                        onClick={() => setConfirmRemoveId(null)}
                        data-testid={`reservation-remove-dismiss-${id}`}
                      >
                        Voltar
                      </Button>
                    </div>
                  )}
                </li>
              );
            })}
          </ul>
        </>
      )}

      {list.phase === "ready" && list.hasNextPage && (
        <Button
          type="button"
          variant="outline"
          size="sm"
          disabled={loadingMore}
          onClick={() => void loadMore()}
          data-testid="organizer-list-load-more"
        >
          {loadingMore ? "Carregando…" : "Carregar mais"}
        </Button>
      )}
    </Surface>
  );
}
