"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import {
  ArrowLeft,
  CalendarX2,
  Check,
  CircleX,
  Clock,
  Share2,
  User,
} from "lucide-react";
import { useAuth } from "@/lib/auth-context";
import { StartConversationButton } from "@/components/start-conversation-button";
import { apiFetch } from "@/lib/session";
import { ReviewForm } from "@/components/review-form";
import {
  formatRatingSummary,
  isReviewable,
  type OrganizerRating,
} from "@/lib/reviews";
import { readErrorCode } from "@/lib/api-error";
import { getSearchLocation } from "@/lib/search-location";
import { SharePanel } from "@/components/share-panel";
import { shareMatch } from "@/lib/share";
import {
  COMPETITION_LEVEL_LABELS,
  SPORT_CATEGORY_LABELS,
} from "@/lib/match-reference-data";
import {
  MatchLocation,
  type MatchLocationAddress,
} from "@/components/match-location";
import { MatchChat } from "@/components/match-chat";
import { OrganizerMatchActions } from "@/components/organizer-match-actions";
import { OrganizerReservationsPanel } from "@/components/organizer-reservations-panel";
import { Button } from "@/components/ui/button";
import { SectionTitle } from "@/components/ui/page";
import { SlotDot } from "@/components/ui/slot-dot";
import { UserAvatar } from "@/components/ui/user-avatar";
import {
  PAYMENT_LABELS,
  PAYMENT_NOTICE,
  type PaymentStatus,
} from "@/lib/payments";
import { NotificationBell } from "@/components/notification-bell";
import { CoverImage } from "@/components/cover-image";
import { MatchDetailsSkeleton } from "@/components/match-details-skeleton";
import { cn } from "@/lib/utils";

/**
 * Corpo da tela de detalhes da partida (spec 0009,
 * `.plans/0009-match-details-plan.md`, Fatia 2a, R1–R6). Cliente: usa
 * `useAuth`/`apiFetch` como `/explorar`. Visitante anônimo é redirecionado
 * para `/login?redirect=/matches/{id}` e **nunca** chama a API de detalhes
 * (a API exige token; o shell não recebe dado sem sessão — D2).
 *
 * Consome `GET /api/v1/matches/{id}[?occurrenceId=&latitude=&longitude=]`: a coordenada
 * vem de `lib/search-location.ts` (memória, só navegação client-side desde a
 * `/explorar`); sem ela, distância "—". Estados: carregando, detalhes, 404
 * (não encontrada), 410 (cancelada) e erro de rede/5xx com "Tentar
 * novamente".
 *
 * Spec 0010 (`.plans/0010-reservation-request-auto-approval-capacity-plan.md`,
 * Fatia 2): "Quero jogar" chama `POST …/occurrences/{id}/reservations`.
 * Estados do botão: pronto, enviando, confirmada, pendente, time completo
 * (só modo automático: manual lotado ainda aceita pedido pendente, que não
 * consome vaga) e encerrada. O endereço completo vem de `address` (só dono de
 * reserva confirmada/organizador). `already-reserved` conta como sucesso
 * (retry idempotente) e recarrega os detalhes sem piscar a tela.
 *
 * Spec 0011 (`.plans/0011-reservation-manual-review-cancellation-plan.md`,
 * Fatia 3): o participante cancela a própria reserva (`myReservationId`,
 * com confirmação, escondido com a ocorrência encerrada); o organizador
 * (`isOrganizer`) ganha o painel de pedidos; `myLastOutcome` mostra aviso de
 * pedido rejeitado/removido quando não há reserva ativa.
 *
 * Spec 0013 (`.plans/0013-match-recurrence-creation-plan.md`, Fatia 3): a
 * partida pode ter várias datas (ocorrências). `occurrenceId` (query da rota)
 * fixa a data exibida em toda carga/recarga e nos redirects/compartilhamento;
 * a página remonta o componente (`key`) ao trocar de data, o que reinicia o
 * estado local. Com mais de uma data, "Datas da partida" lista as demais.
 *
 * Spec 0014 (`.plans/0014-match-occurrence-independent-editing-plan.md`,
 * Fatia 3b): data cancelada de série ativa (`occurrenceStatus`) conta como
 * encerrada ("Data cancelada") e mostra uma faixa; o organizador ganha a barra
 * de ações (editar, cancelar só esta data ou a série toda). Cancelar a última
 * data ativa cancela a partida (`matchStatus`) e a tela mostra o estado 410.
 */

type MatchDetails = {
  matchId: string;
  occurrenceId: string;
  name: string;
  description: string | null;
  sportCategoryId: string;
  competitionLevelId: string;
  minAge: number | null;
  maxAge: number | null;
  isFree: boolean;
  pricePerParticipant: number | null;
  approvalMode: string;
  additionalInstructions: string | null;
  startsAt: string;
  endsAt: string;
  totalCapacity: number;
  minimumPlayers: number;
  availableSlots: number;
  confirmedCount: number;
  /** Spec 0034: confirmados com foto (e o próprio usuário), sem nome nem id. */
  confirmedParticipants?: ConfirmedParticipant[];
  myReservationStatus: "Pending" | "Confirmed" | "Waitlisted" | null;
  myReservationId: string | null;
  isOrganizer: boolean;
  myLastOutcome: "Rejected" | "Removed" | null;
  /** Spec 0028: só o dono de reserva confirmada em partida paga; senão ausente/`null`. */
  myPaymentStatus?: PaymentStatus | null;
  address: MatchLocationAddress | null;
  organizerDisplayName: string;
  neighborhood: string;
  city: string;
  state: string;
  distanceKm: number | null;
  coverImageUrl: string;
  coverImageSource?: string;
  occurrenceStatus: string;
  occurrenceCount: number;
  occurrences: OccurrenceOption[];
  organizerRating?: OrganizerRating | null;
  /** Spec 0038: código do link curto; ausente em resposta antiga (cai no link do detalhe). */
  shareCode?: string;
};

type ConfirmedParticipant = { photoUrl: string | null; isMe: boolean };

type OccurrenceOption = {
  occurrenceId: string;
  startsAt: string;
  status: string;
  availableSlots: number;
};

type ViewState =
  | { kind: "loading" }
  | { kind: "loaded"; match: MatchDetails; loadedAt: number }
  | { kind: "not-found" }
  | { kind: "cancelled" }
  | { kind: "error" };

type ReservationFeedback = {
  tone: "error" | "success";
  message: string;
  link?: { href: string; label: string };
};

const MAX_VISIBLE_EMPTY_SLOTS = 10;
const MAX_VISIBLE_FILLED_SLOTS = 10;

// Botão redondo sobre a capa (voltar/compartilhar): superfície do tema, alvo de 44 px.
const COVER_BUTTON =
  "flex size-11 items-center justify-center rounded-full bg-background text-foreground shadow-lift outline-none focus-visible:ring-3 focus-visible:ring-ring/50";

const STRIP_TONES = {
  success: {
    box: "border-success/25 bg-success-bg text-success",
    icon: "bg-success text-success-bg",
  },
  warning: {
    box: "border-warning/25 bg-warning-bg text-warning",
    icon: "bg-warning text-warning-bg",
  },
  danger: {
    box: "border-danger/25 bg-danger-bg text-danger",
    icon: "bg-danger text-danger-bg",
  },
} as const;

/** Faixa de status no topo da folha (confirmada, pendente, espera, cancelada). */
function StatusStrip({
  tone,
  icon,
  title,
  body,
  className,
  ...props
}: Omit<React.ComponentProps<"div">, "title"> & {
  tone: keyof typeof STRIP_TONES;
  icon: React.ReactNode;
  title: string;
  body?: string | null;
}) {
  const styles = STRIP_TONES[tone];
  return (
    <div
      role="status"
      className={cn(
        "flex items-center gap-3 rounded-xl border px-3.5 py-3 outline-none focus-visible:ring-3 focus-visible:ring-ring/50",
        styles.box,
        className,
      )}
      {...props}
    >
      <span
        aria-hidden="true"
        className={cn(
          "flex size-9 shrink-0 items-center justify-center rounded-full",
          styles.icon,
        )}
      >
        {icon}
      </span>
      <div className="flex min-w-0 flex-col">
        <b className="text-[15px] font-semibold">{title}</b>
        {body ? (
          <>
            {" "}
            <span className="text-[13px]">{body}</span>
          </>
        ) : null}
      </div>
    </div>
  );
}

const GENERIC_RESERVATION_ERROR =
  "Não deu pra enviar seu pedido agora. Tente de novo.";

const GENERIC_CANCEL_ERROR =
  "Não deu pra cancelar sua vaga agora. Tente de novo.";

const GENERIC_JOIN_WAITLIST_ERROR =
  "Não deu pra entrar na lista de espera agora. Tente de novo.";

const GENERIC_LEAVE_WAITLIST_ERROR =
  "Não deu pra sair da lista de espera agora. Tente de novo.";

const OUTCOME_NOTICES = {
  Rejected: "Seu pedido não foi aceito desta vez.",
  Removed: "Você foi removido desta partida.",
} as const;

const weekdayDateFormatter = new Intl.DateTimeFormat("pt-BR", {
  weekday: "long",
  day: "2-digit",
  month: "2-digit",
  timeZone: "America/Sao_Paulo",
});
const timeFormatter = new Intl.DateTimeFormat("pt-BR", {
  hour: "2-digit",
  minute: "2-digit",
  timeZone: "America/Sao_Paulo",
});
const currencyFormatter = new Intl.NumberFormat("pt-BR", {
  style: "currency",
  currency: "BRL",
});
const distanceFormatter = new Intl.NumberFormat("pt-BR", {
  minimumFractionDigits: 1,
  maximumFractionDigits: 1,
});

function capitalize(value: string): string {
  return value.charAt(0).toUpperCase() + value.slice(1);
}

function formatPrice(match: MatchDetails): string {
  return match.isFree
    ? "Gratuito"
    : currencyFormatter.format(match.pricePerParticipant ?? 0);
}

function formatAgeRange(
  minAge: number | null,
  maxAge: number | null,
): string | null {
  if (minAge != null && maxAge != null) {
    return `${minAge}–${maxAge}`;
  }
  if (minAge != null) {
    return `${minAge}+`;
  }
  if (maxAge != null) {
    return `até ${maxAge}`;
  }
  return null;
}

function formatApprovalMode(approvalMode: string): string {
  return approvalMode === "Manual"
    ? "aprovação manual"
    : "aprovação automática";
}

function buildPagePath(matchId: string, occurrenceId: string | null): string {
  return occurrenceId === null
    ? `/matches/${matchId}`
    : `/matches/${matchId}?occurrenceId=${encodeURIComponent(occurrenceId)}`;
}

function formatOccurrenceStatus(option: OccurrenceOption): string {
  if (option.status === "Cancelled") {
    return "Cancelada";
  }
  if (option.availableSlots === 0) {
    return "Time completo";
  }
  return option.availableSlots === 1
    ? "1 vaga"
    : `${option.availableSlots} vagas`;
}

function buildDetailsPath(
  matchId: string,
  occurrenceId: string | null,
): string {
  const params = new URLSearchParams();
  if (occurrenceId !== null) {
    params.set("occurrenceId", occurrenceId);
  }
  const location = getSearchLocation();
  if (location !== null) {
    params.set("latitude", String(location.latitude));
    params.set("longitude", String(location.longitude));
  }
  const query = params.toString();
  return `/api/v1/matches/${encodeURIComponent(matchId)}${query ? `?${query}` : ""}`;
}

function buildReservationErrorFeedback(
  status: number,
  code: string | null,
  ageRange: string | null,
): ReservationFeedback {
  if (status === 403) {
    return {
      tone: "error",
      message: "Confirme seu e-mail para entrar numa partida.",
      link: { href: "/verifique-seu-email", label: "Confirmar e-mail" },
    };
  }
  switch (code) {
    case "occurrence-full":
      return {
        tone: "error",
        message: "Time completo. A última vaga acabou de ser fechada.",
      };
    case "occurrence-closed":
      return {
        tone: "error",
        message: "Essa partida já foi encerrada ou cancelada.",
      };
    case "age-not-allowed":
      return {
        tone: "error",
        message:
          ageRange !== null
            ? `Essa partida é para jogadores de ${ageRange} anos. Você está fora da faixa.`
            : "Você está fora da faixa de idade dessa partida.",
      };
    case "birth-date-required":
      return {
        tone: "error",
        message:
          "Essa partida tem faixa de idade. Informe sua data de nascimento no perfil para pedir vaga.",
        link: { href: "/perfil/dados", label: "Completar perfil" },
      };
    default:
      return { tone: "error", message: GENERIC_RESERVATION_ERROR };
  }
}

function buildCancelErrorFeedback(
  status: number,
  code: string | null,
): ReservationFeedback {
  if (status === 403 && code !== "not-reservation-owner") {
    return {
      tone: "error",
      message: "Confirme seu e-mail para gerenciar sua vaga.",
      link: { href: "/verifique-seu-email", label: "Confirmar e-mail" },
    };
  }
  switch (code) {
    case "not-reservation-owner":
      return {
        tone: "error",
        message: "Essa reserva não é sua.",
      };
    case "reservation-not-active":
      return {
        tone: "error",
        message: "Sua vaga já não está ativa. Atualizamos a tela.",
      };
    case "reservation-not-found":
      return {
        tone: "error",
        message: "Reserva não encontrada. Atualizamos a tela.",
      };
    case "occurrence-closed":
      return {
        tone: "error",
        message: "Essa partida já foi encerrada ou cancelada.",
      };
    default:
      return { tone: "error", message: GENERIC_CANCEL_ERROR };
  }
}

function buildJoinWaitlistErrorFeedback(
  status: number,
  code: string | null,
  ageRange: string | null,
): ReservationFeedback {
  if (status === 403) {
    return {
      tone: "error",
      message: "Confirme seu e-mail para entrar na lista de espera.",
      link: { href: "/verifique-seu-email", label: "Confirmar e-mail" },
    };
  }
  switch (code) {
    case "seats-available":
      return {
        tone: "error",
        message: "Abriu vaga! Peça a sua agora, sem precisar de fila.",
      };
    case "occurrence-closed":
      return {
        tone: "error",
        message: "Essa partida já foi encerrada ou cancelada.",
      };
    case "age-not-allowed":
      return {
        tone: "error",
        message:
          ageRange !== null
            ? `Essa partida é para jogadores de ${ageRange} anos. Você está fora da faixa.`
            : "Você está fora da faixa de idade dessa partida.",
      };
    case "birth-date-required":
      return {
        tone: "error",
        message:
          "Essa partida tem faixa de idade. Informe sua data de nascimento no perfil para entrar na lista de espera.",
        link: { href: "/perfil/dados", label: "Completar perfil" },
      };
    default:
      return { tone: "error", message: GENERIC_JOIN_WAITLIST_ERROR };
  }
}

function buildLeaveWaitlistErrorFeedback(
  status: number,
  code: string | null,
): ReservationFeedback {
  if (status === 403 && code !== "not-reservation-owner") {
    return {
      tone: "error",
      message: "Confirme seu e-mail para gerenciar sua vaga.",
      link: { href: "/verifique-seu-email", label: "Confirmar e-mail" },
    };
  }
  switch (code) {
    case "not-reservation-owner":
      return { tone: "error", message: "Essa reserva não é sua." };
    case "reservation-not-found":
      return {
        tone: "error",
        message: "Reserva não encontrada. Atualizamos a tela.",
      };
    default:
      return { tone: "error", message: GENERIC_LEAVE_WAITLIST_ERROR };
  }
}

function CenteredMessage({
  testId,
  title,
  children,
}: {
  testId: string;
  title: string;
  children?: React.ReactNode;
}) {
  return (
    <main className="mx-auto flex w-full max-w-md flex-1 flex-col justify-center px-5 py-16 text-foreground">
      <div
        data-testid={testId}
        className="flex flex-col items-start gap-5 rounded-2xl border-2 border-dashed border-border px-5 py-8"
      >
        <h1 className="headline text-[34px]">{title}</h1>
        {children}
      </div>
    </main>
  );
}

export function MatchDetailsView({
  matchId,
  occurrenceId = null,
}: {
  matchId: string;
  occurrenceId?: string | null;
}) {
  const router = useRouter();
  const auth = useAuth();
  const [state, setState] = useState<ViewState>({ kind: "loading" });
  const [shareFeedback, setShareFeedback] = useState<string | null>(null);
  const [sharePanelOpen, setSharePanelOpen] = useState(false);
  const requestIdRef = useRef(0);
  // Sem `occurrenceId` na URL, a carga inicial usa a próxima data; depois dela a
  // data exibida fica fixa (recargas, redirects e compartilhar não "pulam").
  const pinnedOccurrenceRef = useRef<string | null>(null);
  const reservingRef = useRef(false);
  const cancellingRef = useRef(false);
  const statusBannerRef = useRef<HTMLDivElement>(null);
  const feedbackRef = useRef<HTMLDivElement>(null);
  const [reserving, setReserving] = useState(false);
  const [feedback, setFeedback] = useState<ReservationFeedback | null>(null);
  const [focusBanner, setFocusBanner] = useState(false);
  const [focusFeedback, setFocusFeedback] = useState(false);
  const [cancelling, setCancelling] = useState(false);
  const [confirmingCancel, setConfirmingCancel] = useState(false);
  const [panelReloadToken, setPanelReloadToken] = useState(0);
  const waitlistBusyRef = useRef(false);
  const [joiningWaitlist, setJoiningWaitlist] = useState(false);
  const [leavingWaitlist, setLeavingWaitlist] = useState(false);
  const [confirmingLeave, setConfirmingLeave] = useState(false);
  const effectiveOccurrenceId =
    occurrenceId ??
    (state.kind === "loaded" && state.match.occurrenceCount > 1
      ? state.match.occurrenceId
      : null);

  const load = useCallback(
    (signal?: AbortSignal, silent = false) => {
      const requestId = ++requestIdRef.current;

      // Adiada para microtask (mesmo motivo de `/explorar`): evita setState
      // síncrono dentro de efeito. Recarga silenciosa (pós-reserva) mantém a
      // tela atual e, se falhar, não a troca por erro.
      if (!silent) {
        queueMicrotask(() => {
          if (requestId === requestIdRef.current) {
            setState({ kind: "loading" });
          }
        });
      }

      apiFetch(
        buildDetailsPath(matchId, occurrenceId ?? pinnedOccurrenceRef.current),
        { signal },
      )
        .then(async (response) => {
          if (requestId !== requestIdRef.current) {
            return;
          }
          if (silent && !response.ok) {
            return;
          }
          if (response.status === 404) {
            setState({ kind: "not-found" });
            return;
          }
          if (response.status === 410) {
            setState({ kind: "cancelled" });
            return;
          }
          if (!response.ok) {
            setState({ kind: "error" });
            return;
          }
          const match = (await response.json()) as MatchDetails;
          if (requestId === requestIdRef.current) {
            // Partida de uma data só: URLs e recargas ficam como antes (sem parâmetro).
            pinnedOccurrenceRef.current =
              match.occurrenceCount > 1 ? match.occurrenceId : null;
            setState({ kind: "loaded", match, loadedAt: Date.now() });
          }
        })
        .catch((error: unknown) => {
          if (error instanceof DOMException && error.name === "AbortError") {
            return;
          }
          if (!silent && requestId === requestIdRef.current) {
            setState({ kind: "error" });
          }
        });
    },
    [matchId, occurrenceId],
  );

  useEffect(() => {
    if (auth.status !== "authenticated") {
      return;
    }
    const controller = new AbortController();
    load(controller.signal);
    return () => controller.abort();
  }, [auth.status, load]);

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace(
        `/login?redirect=${encodeURIComponent(buildPagePath(matchId, effectiveOccurrenceId))}`,
      );
    }
  }, [auth.status, matchId, effectiveOccurrenceId, router]);

  const pedidosScrolledRef = useRef(false);
  const pedidosTarget =
    state.kind === "loaded" && state.match.isOrganizer
      ? state.match.matchId
      : null;

  // `#pedidos` (spec 0012, I8): vindo de "Minhas partidas", leva o organizador
  // ao painel de pedidos, uma única vez, e move o foco para o título dele.
  useEffect(() => {
    if (
      pedidosTarget === null ||
      pedidosScrolledRef.current ||
      window.location.hash !== "#pedidos"
    ) {
      return;
    }
    const section = document.getElementById("pedidos");
    if (!section) {
      return;
    }
    pedidosScrolledRef.current = true;
    section.scrollIntoView();
    document.getElementById("match-details-organizer-panel-title")?.focus();
  }, [pedidosTarget]);

  useEffect(() => {
    if (focusBanner && statusBannerRef.current) {
      statusBannerRef.current.focus();
      setFocusBanner(false);
    }
  }, [focusBanner, state]);

  useEffect(() => {
    if (focusFeedback && feedbackRef.current) {
      feedbackRef.current.focus();
      setFocusFeedback(false);
    }
  }, [focusFeedback, state]);

  async function handleCancel(match: MatchDetails, loadedAt: number) {
    const reservationId = match.myReservationId;
    if (reservationId == null || cancellingRef.current) {
      return;
    }
    cancellingRef.current = true;
    setCancelling(true);
    setFeedback(null);
    setConfirmingCancel(false);

    try {
      const response = await apiFetch(
        `/api/v1/matches/${encodeURIComponent(match.matchId)}/occurrences/${encodeURIComponent(match.occurrenceId)}/reservations/${encodeURIComponent(reservationId)}/cancel`,
        { method: "POST" },
      );

      if (response.status === 401) {
        router.replace(
          `/login?redirect=${encodeURIComponent(buildPagePath(matchId, effectiveOccurrenceId))}`,
        );
        return;
      }

      if (response.ok) {
        setState({
          kind: "loaded",
          match: {
            ...match,
            myReservationStatus: null,
            myReservationId: null,
          },
          loadedAt,
        });
        setFeedback({
          tone: "success",
          message: "Vaga cancelada. Você pode pedir de novo quando quiser.",
        });
        setFocusFeedback(true);
        setPanelReloadToken((token) => token + 1);
        load(undefined, true);
        return;
      }

      const code = await readErrorCode(response);
      setFeedback(buildCancelErrorFeedback(response.status, code));
      setFocusFeedback(true);
      if (
        code === "reservation-not-active" ||
        code === "reservation-not-found" ||
        code === "occurrence-closed"
      ) {
        load(undefined, true);
      }
    } catch {
      setFeedback({ tone: "error", message: GENERIC_CANCEL_ERROR });
      setFocusFeedback(true);
    } finally {
      cancellingRef.current = false;
      setCancelling(false);
    }
  }

  async function handleReserve(match: MatchDetails, loadedAt: number) {
    // Ref (não só estado): o segundo clique do mesmo tick não cria outra chamada.
    if (reservingRef.current) {
      return;
    }
    reservingRef.current = true;
    setReserving(true);
    setFeedback(null);
    setConfirmingCancel(false);

    try {
      const response = await apiFetch(
        `/api/v1/matches/${encodeURIComponent(match.matchId)}/occurrences/${encodeURIComponent(match.occurrenceId)}/reservations`,
        { method: "POST" },
      );

      if (response.status === 401) {
        router.replace(
          `/login?redirect=${encodeURIComponent(buildPagePath(matchId, effectiveOccurrenceId))}`,
        );
        return;
      }

      if (response.status === 201) {
        const body = (await response.json()) as {
          status: "Pending" | "Confirmed";
        };
        setState({
          kind: "loaded",
          match: { ...match, myReservationStatus: body.status },
          loadedAt,
        });
        setFocusBanner(true);
        // Traz endereço e vagas atualizados.
        load(undefined, true);
        return;
      }

      const code = await readErrorCode(response);

      if (code === "already-reserved" || code === "already-waitlisted") {
        // Retry de pedido que já tinha passado (ou usuário já na fila): só recarrega.
        setFocusBanner(true);
        load(undefined, true);
        return;
      }

      setFeedback(
        buildReservationErrorFeedback(
          response.status,
          code,
          formatAgeRange(match.minAge, match.maxAge),
        ),
      );
      if (code === "occurrence-full" || code === "occurrence-closed") {
        load(undefined, true);
      }
    } catch {
      setFeedback({ tone: "error", message: GENERIC_RESERVATION_ERROR });
    } finally {
      reservingRef.current = false;
      setReserving(false);
    }
  }

  async function handleJoinWaitlist(match: MatchDetails, loadedAt: number) {
    if (waitlistBusyRef.current) {
      return;
    }
    waitlistBusyRef.current = true;
    setJoiningWaitlist(true);
    setFeedback(null);
    setConfirmingCancel(false);
    setConfirmingLeave(false);

    try {
      const response = await apiFetch(
        `/api/v1/matches/${encodeURIComponent(match.matchId)}/occurrences/${encodeURIComponent(match.occurrenceId)}/reservations/waitlist`,
        { method: "POST" },
      );

      if (response.status === 401) {
        redirectToLogin();
        return;
      }

      if (response.status === 201) {
        setState({
          kind: "loaded",
          match: { ...match, myReservationStatus: "Waitlisted" },
          loadedAt,
        });
        setFocusBanner(true);
        // Traz o id da reserva e as vagas atualizadas.
        load(undefined, true);
        return;
      }

      const code = await readErrorCode(response);

      if (code === "already-waitlisted" || code === "already-reserved") {
        setFocusBanner(true);
        load(undefined, true);
        return;
      }

      setFeedback(
        buildJoinWaitlistErrorFeedback(
          response.status,
          code,
          formatAgeRange(match.minAge, match.maxAge),
        ),
      );
      setFocusFeedback(true);
      if (code === "seats-available" || code === "occurrence-closed") {
        load(undefined, true);
      }
    } catch {
      setFeedback({ tone: "error", message: GENERIC_JOIN_WAITLIST_ERROR });
      setFocusFeedback(true);
    } finally {
      waitlistBusyRef.current = false;
      setJoiningWaitlist(false);
    }
  }

  async function handleLeaveWaitlist(match: MatchDetails, loadedAt: number) {
    const reservationId = match.myReservationId;
    if (reservationId == null || waitlistBusyRef.current) {
      return;
    }
    waitlistBusyRef.current = true;
    setLeavingWaitlist(true);
    setFeedback(null);
    setConfirmingLeave(false);

    try {
      const response = await apiFetch(
        `/api/v1/matches/${encodeURIComponent(match.matchId)}/occurrences/${encodeURIComponent(match.occurrenceId)}/reservations/waitlist/${encodeURIComponent(reservationId)}/leave`,
        { method: "POST" },
      );

      if (response.status === 401) {
        redirectToLogin();
        return;
      }

      if (response.ok) {
        setState({
          kind: "loaded",
          match: {
            ...match,
            myReservationStatus: null,
            myReservationId: null,
          },
          loadedAt,
        });
        setFeedback({
          tone: "success",
          message: "Você saiu da lista de espera.",
        });
        setFocusFeedback(true);
        setPanelReloadToken((token) => token + 1);
        load(undefined, true);
        return;
      }

      const code = await readErrorCode(response);
      if (code === "reservation-not-waitlisted") {
        // O convite ganhou a corrida: recarrega e mostra o estado real.
        setFocusBanner(true);
        load(undefined, true);
        return;
      }
      setFeedback(buildLeaveWaitlistErrorFeedback(response.status, code));
      setFocusFeedback(true);
      if (code === "reservation-not-found") {
        load(undefined, true);
      }
    } catch {
      setFeedback({ tone: "error", message: GENERIC_LEAVE_WAITLIST_ERROR });
      setFocusFeedback(true);
    } finally {
      waitlistBusyRef.current = false;
      setLeavingWaitlist(false);
    }
  }

  function redirectToLogin() {
    router.replace(
      `/login?redirect=${encodeURIComponent(buildPagePath(matchId, effectiveOccurrenceId))}`,
    );
  }

  function handleOrganizerCancelled(matchStatus: string) {
    if (matchStatus === "Cancelled") {
      setState({ kind: "cancelled" });
      return;
    }
    // Série segue ativa: recarrega mantendo a data (`occurrenceId` fixado).
    load();
  }

  function handleShareCodeRegenerated(shareCode: string) {
    setState((current) =>
      current.kind === "loaded"
        ? { ...current, match: { ...current.match, shareCode } }
        : current,
    );
  }

  async function handleShare(match: MatchDetails) {
    if (match.shareCode) {
      setSharePanelOpen(true);
      return;
    }
    // Resposta sem código: link do detalhe, sem latitude/longitude.
    const { name } = match;
    const url = `${window.location.origin}${buildPagePath(matchId, effectiveOccurrenceId)}`;
    const outcome = await shareMatch({ name, url });
    if (outcome === "copied") {
      setShareFeedback("Link copiado");
    } else if (outcome === "failed") {
      setShareFeedback("Não foi possível compartilhar o link");
    } else {
      setShareFeedback(null);
    }
  }

  if (auth.status !== "authenticated" || state.kind === "loading") {
    return <MatchDetailsSkeleton testId="match-details-loading" />;
  }

  if (state.kind === "not-found") {
    return (
      <CenteredMessage
        testId="match-details-not-found"
        title="Partida não encontrada"
      >
        <Button asChild>
          <Link href="/explorar">Explorar partidas</Link>
        </Button>
      </CenteredMessage>
    );
  }

  if (state.kind === "cancelled") {
    return (
      <CenteredMessage
        testId="match-details-cancelled"
        title="Esta partida foi cancelada"
      >
        <Button asChild>
          <Link href="/explorar">Explorar partidas</Link>
        </Button>
      </CenteredMessage>
    );
  }

  if (state.kind === "error") {
    return (
      <main className="mx-auto flex w-full max-w-md flex-1 flex-col justify-center px-5 py-16 text-foreground">
        <div
          role="alert"
          data-testid="match-details-error"
          className="flex flex-col items-start gap-4 rounded-xl border border-danger/25 bg-danger-bg p-5 text-[15px] font-medium text-danger"
        >
          <p>Não foi possível carregar a partida agora. Tente novamente.</p>
          <Button
            type="button"
            variant="outline"
            onClick={() => load()}
            data-testid="match-details-retry"
          >
            Tentar novamente
          </Button>
        </div>
      </main>
    );
  }

  const { match, loadedAt } = state;
  const sportCategoryLabel =
    SPORT_CATEGORY_LABELS[match.sportCategoryId] ?? match.sportCategoryId;
  const competitionLevelLabel =
    COMPETITION_LEVEL_LABELS[match.competitionLevelId] ??
    match.competitionLevelId;
  const ageRange = formatAgeRange(match.minAge, match.maxAge);
  const emptySlotCount = Math.min(
    match.availableSlots,
    MAX_VISIBLE_EMPTY_SLOTS,
  );
  const hiddenSlotCount = match.availableSlots - emptySlotCount;
  // Ocupadas = confirmadas + vagas já preenchidas externas (spec 0033).
  const occupiedCount = Math.max(0, match.totalCapacity - match.availableSlots);
  const filledShown = Math.min(occupiedCount, MAX_VISIBLE_FILLED_SLOTS);
  const filledHidden = occupiedCount - filledShown;
  // Spec 0034: só confirmados com foto (e o próprio usuário) vêm identificados;
  // as demais ocupadas (sem foto e externas) ficam genéricas.
  const identifiedSlots = (match.confirmedParticipants ?? []).slice(
    0,
    filledShown,
  );
  const startsAt = new Date(match.startsAt);
  const endsAt = new Date(match.endsAt);
  const price = formatPrice(match);
  const reservationStatus = match.myReservationStatus;
  const isOccurrenceCancelled = match.occurrenceStatus === "Cancelled";
  const isPast = startsAt.getTime() <= loadedAt;
  const isClosed = isPast || isOccurrenceCancelled;
  const isSoldOut = match.availableSlots === 0;
  const isManual = match.approvalMode === "Manual";
  const isFull = isSoldOut && !isManual;
  const isWaitlisted = reservationStatus === "Waitlisted";
  const hasActiveReservation =
    reservationStatus === "Pending" || reservationStatus === "Confirmed";
  // Lotada e sem reserva ativa/na fila: a espera é o caminho (spec 0017).
  const canJoinWaitlist = isSoldOut && reservationStatus == null && !isClosed;
  // Modo manual lotado: só a espera (decisão do responsável); some "Quero jogar".
  const showReserveButton = !(canJoinWaitlist && isManual);
  const reserveLabel = isOccurrenceCancelled
    ? "Data cancelada"
    : reservationStatus === "Confirmed"
      ? "Vaga confirmada"
      : reservationStatus === "Pending"
        ? "Aguardando o organizador"
        : isClosed
          ? "Partida encerrada"
          : isWaitlisted
            ? "Na lista de espera"
            : isFull
              ? "Time completo"
              : reserving
                ? "Enviando…"
                : "Quero jogar";
  const canCancel =
    hasActiveReservation && match.myReservationId != null && !isClosed;
  const showWaitlistBanner = isWaitlisted && !isClosed;
  const canLeaveWaitlist = showWaitlistBanner && match.myReservationId != null;
  const outcomeNotice =
    reservationStatus == null && match.myLastOutcome != null
      ? OUTCOME_NOTICES[match.myLastOutcome]
      : null;
  const reserveDisabled =
    reservationStatus != null ||
    isClosed ||
    isFull ||
    reserving ||
    joiningWaitlist ||
    leavingWaitlist;
  // Confirmada e ainda cancelável: a barra vira "Cancelar vaga" + "Chamar a
  // galera" (tela aprovada); o botão de reserva segue no DOM só para leitores
  // de tela, com o rótulo "Vaga confirmada".
  const confirmedBar = reservationStatus === "Confirmed" && canCancel;
  const ctaSize = showReserveButton && canJoinWaitlist ? "default" : "lg";
  const otherDateAlive =
    isOccurrenceCancelled &&
    match.occurrences.some(
      (o) => o.occurrenceId !== match.occurrenceId && o.status !== "Cancelled",
    );

  // Rótulo de estado (reservado, encerrado, lotado): legível, sem os 50% de opacidade.
  const informativeReserve = reserveDisabled && !reserving;

  const reserveButton = (
    <Button
      type="button"
      variant={informativeReserve ? "secondary" : "default"}
      size={confirmedBar ? "default" : ctaSize}
      disabled={reserveDisabled}
      aria-busy={reserving}
      onClick={() => void handleReserve(match, loadedAt)}
      data-testid="match-details-reserve"
      className={cn(
        confirmedBar ? "sr-only" : "w-full",
        informativeReserve && "disabled:opacity-100",
      )}
    >
      {reserveLabel}
    </Button>
  );

  const cancelConfirm = (
    <div
      role="group"
      aria-label="Confirmar cancelamento da vaga"
      className="flex w-full flex-col gap-3 text-sm"
    >
      <span className="font-medium">
        Tem certeza? Você perde sua vaga nessa partida.
      </span>
      <div className="flex gap-3">
        <Button
          type="button"
          variant="outline"
          className="flex-1"
          onClick={() => setConfirmingCancel(false)}
          data-testid="match-details-cancel-reservation-dismiss"
        >
          Voltar
        </Button>
        <Button
          type="button"
          variant="destructive"
          className="flex-1"
          disabled={cancelling}
          aria-busy={cancelling}
          onClick={() => void handleCancel(match, loadedAt)}
          data-testid="match-details-cancel-reservation-confirm"
        >
          {cancelling ? "Cancelando…" : "Sim, cancelar vaga"}
        </Button>
      </div>
    </div>
  );

  return (
    <main className="flex flex-1 flex-col bg-background pb-32 text-foreground md:pb-28">
      <div className="mx-auto w-full max-w-2xl">
        <div className="relative h-[210px] overflow-hidden md:mt-6 md:h-72 md:rounded-t-3xl">
          <CoverImage
            src={match.coverImageUrl}
            alt=""
            width={640}
            height={256}
            priority
            data-testid="match-details-cover"
            className="h-full w-full object-cover"
          />
          <Link
            href="/explorar"
            aria-label="Voltar para explorar partidas"
            data-testid="match-details-back"
            className={`${COVER_BUTTON} absolute left-4 top-4`}
          >
            <ArrowLeft aria-hidden="true" className="size-5" />
          </Link>
          <div className="absolute right-4 top-4 flex gap-2 [&>button]:bg-background [&>button]:text-foreground">
            <NotificationBell variant="cover" />
            {!isOccurrenceCancelled && (
              <button
                type="button"
                aria-label="Compartilhar partida"
                data-testid="match-details-share"
                onClick={() => void handleShare(match)}
                className={COVER_BUTTON}
              >
                <Share2 aria-hidden="true" className="size-5" />
              </button>
            )}
          </div>
        </div>
      </div>

      <div className="relative mx-auto -mt-6 flex w-full max-w-2xl flex-1 flex-col gap-5 rounded-t-[26px] bg-background px-5 pt-5">
        <div className="flex flex-col gap-3 empty:hidden">
          {outcomeNotice !== null && (
            <StatusStrip
              tone="danger"
              icon={<CircleX aria-hidden="true" className="size-[18px]" />}
              title={outcomeNotice}
              data-testid="match-details-outcome-notice"
            />
          )}

          {isOccurrenceCancelled && (
            <StatusStrip
              tone="danger"
              icon={<CalendarX2 aria-hidden="true" className="size-[18px]" />}
              title="Esta data foi cancelada."
              body={
                otherDateAlive
                  ? "As outras datas da partida seguem de pé."
                  : null
              }
              data-testid="match-details-occurrence-cancelled"
            />
          )}

          {showWaitlistBanner && (
            <StatusStrip
              ref={statusBannerRef}
              tabIndex={-1}
              tone="warning"
              icon={<Clock aria-hidden="true" className="size-[18px]" />}
              title="Você está na lista de espera"
              data-testid="match-details-waitlist-banner"
            />
          )}

          {hasActiveReservation && (
            <StatusStrip
              ref={statusBannerRef}
              tabIndex={-1}
              tone={reservationStatus === "Confirmed" ? "success" : "warning"}
              icon={
                reservationStatus === "Confirmed" ? (
                  <Check
                    aria-hidden="true"
                    className="size-[18px]"
                    strokeWidth={3}
                  />
                ) : (
                  <Clock aria-hidden="true" className="size-[18px]" />
                )
              }
              title={
                reservationStatus === "Confirmed"
                  ? "Você tá dentro!"
                  : "Pedido enviado."
              }
              body={
                reservationStatus === "Confirmed"
                  ? "Te vemos na quadra."
                  : "O organizador vai confirmar sua vaga."
              }
              data-testid={
                reservationStatus === "Confirmed"
                  ? "match-details-confirmed-banner"
                  : "match-details-pending-banner"
              }
            />
          )}

          {showWaitlistBanner && !isSoldOut && (
            <p
              role="status"
              data-testid="match-details-waitlist-open-notice"
              className="text-sm text-muted-foreground"
            >
              Abriu vaga: saia da lista e peça, ou aguarde o convite.
            </p>
          )}

          {canLeaveWaitlist &&
            (confirmingLeave ? (
              <div
                role="group"
                aria-label="Confirmar saída da lista de espera"
                className="flex flex-col gap-3 text-sm"
              >
                <span className="font-medium">
                  Tem certeza? Você perde seu lugar na fila.
                </span>
                <div className="flex gap-3">
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    onClick={() => setConfirmingLeave(false)}
                    data-testid="match-details-leave-waitlist-dismiss"
                  >
                    Voltar
                  </Button>
                  <Button
                    type="button"
                    variant="destructive"
                    size="sm"
                    disabled={leavingWaitlist}
                    aria-busy={leavingWaitlist}
                    onClick={() => void handleLeaveWaitlist(match, loadedAt)}
                    data-testid="match-details-leave-waitlist-confirm"
                  >
                    {leavingWaitlist ? "Saindo…" : "Sim, sair da lista"}
                  </Button>
                </div>
              </div>
            ) : (
              <Button
                type="button"
                variant="outline"
                size="sm"
                disabled={leavingWaitlist}
                onClick={() => setConfirmingLeave(true)}
                data-testid="match-details-leave-waitlist"
                className="self-start"
              >
                Sair da lista de espera
              </Button>
            ))}

          {canCancel &&
            !confirmedBar &&
            (confirmingCancel ? (
              cancelConfirm
            ) : (
              <Button
                type="button"
                variant="outline"
                size="sm"
                disabled={cancelling}
                onClick={() => setConfirmingCancel(true)}
                data-testid="match-details-cancel-reservation"
                className="self-start"
              >
                Cancelar vaga
              </Button>
            ))}
        </div>

        <div className="flex flex-col gap-1.5">
          <p className="flex flex-wrap items-center gap-x-2 font-display text-[15px] font-bold uppercase tracking-[0.1em] text-primary">
            <span data-testid="match-details-category">
              {sportCategoryLabel}
            </span>
            <span aria-hidden="true">·</span>
            <span data-testid="match-details-level">
              {competitionLevelLabel}
            </span>
            {ageRange !== null && (
              <>
                <span aria-hidden="true">·</span>
                <span data-testid="match-details-age">{ageRange}</span>
              </>
            )}
          </p>
          <h1
            data-testid="match-details-name"
            className="headline text-[38px] md:text-6xl"
          >
            {match.name}
          </h1>
          <p className="text-sm text-muted-foreground">
            Organizado por{" "}
            <strong
              data-testid="match-details-organizer"
              className="font-semibold text-foreground"
            >
              {match.organizerDisplayName}
            </strong>{" "}
            · {formatApprovalMode(match.approvalMode)}
          </p>
          {match.organizerRating && (
            <p
              data-testid="match-details-rating"
              className="text-sm text-muted-foreground"
            >
              <span aria-hidden="true" className="text-primary">
                ★
              </span>{" "}
              Organizador: {formatRatingSummary(match.organizerRating)}
            </p>
          )}
          {!match.isOrganizer && (
            <StartConversationButton
              target={{ kind: "MatchOrganizer", matchId }}
              label="Enviar mensagem ao organizador"
              testId="match-details-message-organizer"
              variant="link"
              className="self-start px-0"
            />
          )}
        </div>

        {match.isOrganizer && !isOccurrenceCancelled && (
          <OrganizerMatchActions
            key={`actions-${match.occurrenceId}`}
            matchId={match.matchId}
            occurrenceId={match.occurrenceId}
            occurrenceCount={match.occurrenceCount}
            isPast={isPast}
            onCancelled={handleOrganizerCancelled}
            onUnauthorized={redirectToLogin}
            onStale={() => load(undefined, true)}
          />
        )}

        <dl className="grid grid-cols-3 divide-x divide-border rounded-xl border border-border bg-card py-3 text-center">
          <div
            className="flex flex-col items-center gap-1 px-2"
            data-testid="match-details-datetime"
          >
            <dt className="text-xs text-muted-foreground">
              {capitalize(weekdayDateFormatter.format(startsAt))}
            </dt>
            <dd className="score text-2xl font-extrabold">
              {timeFormatter.format(startsAt)}
              <span
                data-testid="match-details-endtime"
                className="text-base font-bold text-muted-foreground"
              >
                –{timeFormatter.format(endsAt)}
              </span>
            </dd>
          </div>
          <div className="flex flex-col items-center gap-1 px-2">
            <dt className="text-xs text-muted-foreground">Por pessoa</dt>
            <dd
              data-testid="match-details-price"
              className="score text-2xl font-extrabold"
            >
              {price}
            </dd>
          </div>
          <div className="flex flex-col items-center gap-1 px-2">
            <dt className="text-xs text-muted-foreground">Distância</dt>
            <dd
              data-testid="match-details-distance"
              className="score text-2xl font-extrabold"
            >
              {match.distanceKm != null
                ? `${distanceFormatter.format(match.distanceKm)} km`
                : "—"}
            </dd>
          </div>
        </dl>

        {match.occurrenceCount > 1 && (
          <section
            aria-labelledby="match-details-occurrences-title"
            data-testid="match-occurrence-picker"
            className="flex flex-col gap-3"
          >
            <SectionTitle
              id="match-details-occurrences-title"
              className="text-[22px]"
            >
              Datas da partida
            </SectionTitle>
            <ul className="flex flex-col gap-2">
              {match.occurrences.map((option) => {
                const optionStart = new Date(option.startsAt);
                const isCurrent = option.occurrenceId === match.occurrenceId;
                return (
                  <li key={option.occurrenceId}>
                    <Link
                      href={buildPagePath(match.matchId, option.occurrenceId)}
                      aria-current={isCurrent ? "date" : undefined}
                      data-testid={`match-occurrence-link-${option.occurrenceId}`}
                      className={`flex min-h-12 items-center justify-between gap-3 rounded-xl border px-4 py-2.5 text-sm outline-none transition-colors duration-150 focus-visible:ring-3 focus-visible:ring-ring/50 ${
                        isCurrent
                          ? "border-primary bg-card font-semibold"
                          : "border-border hover:bg-muted"
                      }`}
                    >
                      <span>
                        {capitalize(weekdayDateFormatter.format(optionStart))} ·{" "}
                        {timeFormatter.format(optionStart)}
                      </span>
                      <span
                        className={`text-xs font-semibold ${
                          option.status === "Cancelled"
                            ? "text-danger"
                            : option.availableSlots === 0
                              ? "text-muted-foreground"
                              : "text-primary"
                        }`}
                      >
                        {formatOccurrenceStatus(option)}
                      </span>
                    </Link>
                  </li>
                );
              })}
            </ul>
          </section>
        )}

        <section
          aria-labelledby="match-details-lineup-title"
          className="flex flex-col gap-3"
        >
          <div className="flex items-baseline justify-between gap-3">
            <SectionTitle
              id="match-details-lineup-title"
              className="text-[22px]"
            >
              Escalação
            </SectionTitle>
            <span
              data-testid="match-details-slots"
              className="text-[13px] font-semibold text-primary"
            >
              {match.availableSlots} vagas
            </span>
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            {Array.from({ length: filledShown }, (_, index) => {
              const participant = identifiedSlots[index];
              if (participant?.photoUrl) {
                return (
                  <span
                    key={index}
                    data-testid="match-details-filled-slot"
                    className="inline-flex"
                  >
                    <UserAvatar
                      photoUrl={participant.photoUrl}
                      emphasis={participant.isMe}
                      className="size-8"
                      data-testid="match-details-slot-photo"
                      fallback={
                        <span
                          aria-hidden="true"
                          className={`inline-flex size-8 items-center justify-center rounded-full ${
                            participant.isMe
                              ? "bg-primary text-primary-foreground"
                              : "bg-muted text-foreground"
                          }`}
                        >
                          <User className="size-4" />
                        </span>
                      }
                    />
                  </span>
                );
              }
              return (
                <span
                  key={index}
                  data-testid="match-details-filled-slot"
                  aria-hidden="true"
                  className={`inline-flex size-8 items-center justify-center rounded-full ${
                    participant?.isMe
                      ? "bg-primary text-primary-foreground"
                      : "bg-muted text-foreground"
                  }`}
                >
                  <User className="size-4" />
                </span>
              );
            })}
            {filledHidden > 0 && (
              <span
                data-testid="match-details-more-confirmed"
                className="score inline-flex h-8 min-w-8 items-center justify-center rounded-full bg-muted px-2 text-xs text-foreground"
              >
                +{filledHidden}
              </span>
            )}
            {Array.from({ length: emptySlotCount }, (_, index) => (
              <span
                key={index}
                data-testid="match-details-empty-slot"
                className="inline-flex"
              >
                <SlotDot kind="empty" className="size-8" />
              </span>
            ))}
            {hiddenSlotCount > 0 && (
              <span
                data-testid="match-details-more-slots"
                className="score inline-flex h-8 min-w-8 items-center justify-center rounded-full border-2 border-dashed border-primary/70 px-2 text-xs text-primary"
              >
                +{hiddenSlotCount}
              </span>
            )}
          </div>
          <p className="flex flex-wrap items-center gap-x-2 text-[13px] text-muted-foreground">
            <span data-testid="match-details-confirmed-count">
              {occupiedCount} de {match.totalCapacity} confirmados
            </span>
            {match.availableSlots > 0 && (
              <>
                <span aria-hidden="true">·</span>
                <span data-testid="match-details-missing-count">
                  faltam {match.availableSlots}
                </span>
              </>
            )}
            <span aria-hidden="true">·</span>
            <span data-testid="match-details-min-players">
              mín. {match.minimumPlayers} jogadores
            </span>
          </p>
        </section>

        {match.address != null ? (
          <MatchLocation
            mode="full"
            address={match.address}
            neighborhood={match.neighborhood}
            city={match.city}
            state={match.state}
          />
        ) : (
          <MatchLocation
            mode="approximate"
            neighborhood={match.neighborhood}
            city={match.city}
            state={match.state}
          />
        )}

        {reservationStatus === "Confirmed" && match.myPaymentStatus && (
          <div
            className="flex flex-col gap-1 rounded-xl border border-border bg-card px-4 py-3 text-sm"
            data-testid="match-details-payment"
          >
            <p>
              <span className="text-muted-foreground">Pagamento: </span>
              <strong
                className="font-semibold"
                data-testid="match-details-payment-status"
              >
                {PAYMENT_LABELS[match.myPaymentStatus]}
              </strong>
            </p>
            <p className="text-xs text-muted-foreground">{PAYMENT_NOTICE}</p>
          </div>
        )}

        {match.isOrganizer && (
          <OrganizerReservationsPanel
            key={`panel-${match.occurrenceId}`}
            matchId={match.matchId}
            occurrenceId={match.occurrenceId}
            closed={isClosed}
            availableSlots={match.availableSlots}
            reloadToken={panelReloadToken}
            onChanged={() => load(undefined, true)}
          />
        )}

        {match.description && (
          <section className="flex flex-col gap-2">
            <SectionTitle className="text-[22px]">Sobre a partida</SectionTitle>
            <p
              data-testid="match-details-description"
              className="whitespace-pre-line text-[15px] leading-relaxed text-muted-foreground"
            >
              {match.description}
            </p>
          </section>
        )}

        {match.additionalInstructions && (
          <section className="flex flex-col gap-2">
            <SectionTitle className="text-[22px]">
              Instruções adicionais
            </SectionTitle>
            <p
              data-testid="match-details-instructions"
              className="whitespace-pre-line text-[15px] leading-relaxed text-muted-foreground"
            >
              {match.additionalInstructions}
            </p>
          </section>
        )}

        {isReviewable({
          endsAt: match.endsAt,
          myReservationStatus: match.myReservationStatus,
          isOrganizer: match.isOrganizer,
          occurrenceStatus: match.occurrenceStatus,
        }) && (
          <ReviewForm
            key={`review-${match.occurrenceId}`}
            matchId={match.matchId}
            occurrenceId={match.occurrenceId}
            onUnauthorized={redirectToLogin}
          />
        )}

        {(match.isOrganizer || match.myReservationStatus === "Confirmed") && (
          <MatchChat
            key={`chat-${match.occurrenceId}`}
            matchId={match.matchId}
            occurrenceId={match.occurrenceId}
            onUnauthorized={redirectToLogin}
          />
        )}
      </div>

      {match.shareCode && (
        <SharePanel
          open={sharePanelOpen}
          onClose={() => setSharePanelOpen(false)}
          shareCode={match.shareCode}
          name={match.name}
          startsAt={match.startsAt}
          neighborhood={match.neighborhood}
          city={match.city}
          occurrenceId={effectiveOccurrenceId}
          canRegenerate={match.isOrganizer}
          matchId={match.matchId}
          onRegenerated={handleShareCodeRegenerated}
        />
      )}

      <div className="fixed inset-x-0 bottom-(--app-bottom-nav-h) z-30 border-t border-border bg-background shadow-bar md:bottom-0">
        <p
          role="status"
          data-testid="match-details-share-feedback"
          className="mx-auto w-full max-w-2xl px-5 pt-3 text-sm font-semibold text-primary empty:hidden"
        >
          {shareFeedback}
        </p>
        <div
          ref={feedbackRef}
          tabIndex={-1}
          role="status"
          aria-live="polite"
          data-testid="match-details-reserve-feedback"
          className="mx-auto w-full max-w-2xl px-5 outline-none empty:hidden"
        >
          {feedback !== null && (
            <p
              role={feedback.tone === "error" ? "alert" : undefined}
              className={`mt-3 flex flex-wrap items-center gap-x-3 gap-y-1 rounded-xl px-4 py-3 text-sm font-medium ${
                feedback.tone === "error"
                  ? "bg-danger-bg text-danger"
                  : "bg-success-bg text-success"
              }`}
            >
              <span>{feedback.message}</span>
              {feedback.link && (
                <Link
                  href={feedback.link.href}
                  data-testid="match-details-reserve-feedback-link"
                  className="inline-flex min-h-11 items-center font-semibold underline underline-offset-4"
                >
                  {feedback.link.label}
                </Link>
              )}
            </p>
          )}
        </div>
        <div className="mx-auto flex w-full max-w-2xl items-center gap-3 px-5 pt-3 pb-3">
          {confirmedBar ? (
            <>
              {reserveButton}
              {confirmingCancel ? (
                cancelConfirm
              ) : (
                <>
                  <Button
                    type="button"
                    variant="outline"
                    size="lg"
                    className="min-w-0 flex-1 px-3"
                    disabled={cancelling}
                    onClick={() => setConfirmingCancel(true)}
                    data-testid="match-details-cancel-reservation"
                  >
                    Cancelar vaga
                  </Button>
                  <Button
                    type="button"
                    variant="brand"
                    size="lg"
                    className="min-w-0 flex-1 px-3"
                    onClick={() => void handleShare(match)}
                    data-testid="match-details-invite"
                  >
                    Chamar a galera
                  </Button>
                </>
              )}
            </>
          ) : (
            <>
              <div className="flex shrink-0 flex-col">
                <span className="score text-[26px] font-extrabold">
                  {price}
                </span>
                {!match.isFree && (
                  <span className="text-xs text-muted-foreground">
                    por pessoa
                  </span>
                )}
              </div>
              <div className="flex min-w-0 flex-1 flex-col gap-2">
                {showReserveButton && reserveButton}
                {canJoinWaitlist && (
                  <Button
                    type="button"
                    size={ctaSize}
                    variant={isManual ? "default" : "outline"}
                    disabled={joiningWaitlist || reserving || leavingWaitlist}
                    aria-busy={joiningWaitlist}
                    onClick={() => void handleJoinWaitlist(match, loadedAt)}
                    data-testid="match-details-join-waitlist"
                    className="w-full"
                  >
                    {joiningWaitlist
                      ? "Entrando…"
                      : "Entrar na lista de espera"}
                  </Button>
                )}
              </div>
            </>
          )}
        </div>
      </div>
    </main>
  );
}
