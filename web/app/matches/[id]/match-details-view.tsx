"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { ArrowLeft, Check, Clock, Plus, Share2 } from "lucide-react";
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
import {
  PAYMENT_LABELS,
  PAYMENT_NOTICE,
  type PaymentStatus,
} from "@/lib/payments";
import { NotificationBell } from "@/components/notification-bell";
import { MatchDetailsCover } from "@/components/match-details-cover";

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
};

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
        link: { href: "/perfil", label: "Completar perfil" },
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
        link: { href: "/perfil", label: "Completar perfil" },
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
    <main className="flex flex-1 flex-col items-center justify-center gap-4 bg-background px-6 py-16 text-center text-foreground">
      <div data-testid={testId} className="flex flex-col items-center gap-4">
        <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
          {title}
        </h1>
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

  async function handleShare(name: string) {
    // Sem latitude/longitude: só a origem + caminho da partida.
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
    return (
      <main className="flex flex-1 flex-col items-center justify-center bg-background px-6 py-16 text-foreground">
        <p
          data-testid="match-details-loading"
          className="text-sm text-muted-foreground"
        >
          Carregando…
        </p>
      </main>
    );
  }

  if (state.kind === "not-found") {
    return (
      <CenteredMessage
        testId="match-details-not-found"
        title="Partida não encontrada"
      >
        <Link
          href="/explorar"
          className="text-sm font-semibold text-primary underline-offset-4 hover:underline"
        >
          Explorar partidas
        </Link>
      </CenteredMessage>
    );
  }

  if (state.kind === "cancelled") {
    return (
      <CenteredMessage
        testId="match-details-cancelled"
        title="Esta partida foi cancelada"
      >
        <Link
          href="/explorar"
          className="text-sm font-semibold text-primary underline-offset-4 hover:underline"
        >
          Explorar partidas
        </Link>
      </CenteredMessage>
    );
  }

  if (state.kind === "error") {
    return (
      <main className="flex flex-1 flex-col items-center justify-center gap-4 bg-background px-6 py-16 text-foreground">
        <div
          role="alert"
          data-testid="match-details-error"
          className="flex flex-col items-start gap-3 rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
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

  return (
    <main className="flex flex-1 flex-col bg-background pb-28 text-foreground">
      <div className="relative mx-auto h-64 w-full max-w-2xl overflow-hidden">
        <MatchDetailsCover
          matchId={match.matchId}
          coverImageUrl={match.coverImageUrl}
          coverImageSource={match.coverImageSource}
        />
        <Link
          href="/explorar"
          aria-label="Voltar para explorar partidas"
          data-testid="match-details-back"
          className="absolute left-4 top-4 flex size-11 items-center justify-center rounded-full bg-[var(--color-brand-band)] text-white outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
        >
          <ArrowLeft aria-hidden="true" className="size-5" />
        </Link>
        <div className="absolute right-4 top-4 flex gap-2">
          <NotificationBell variant="cover" />
          <button
            type="button"
            aria-label="Compartilhar partida"
            data-testid="match-details-share"
            onClick={() => void handleShare(match.name)}
            className="flex size-11 items-center justify-center rounded-full bg-[var(--color-brand-band)] text-white outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
          >
            <Share2 aria-hidden="true" className="size-5" />
          </button>
        </div>
      </div>

      <div className="relative mx-auto -mt-6 flex w-full max-w-2xl flex-1 flex-col gap-5 rounded-t-3xl bg-background px-6 pt-6">
        <p
          role="status"
          data-testid="match-details-share-feedback"
          className="min-h-0 text-sm font-semibold text-primary empty:hidden"
        >
          {shareFeedback}
        </p>

        <div className="flex flex-col gap-1">
          <p className="flex flex-wrap items-center gap-x-2 font-display text-base font-semibold uppercase tracking-wide text-primary">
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
            className="font-display text-4xl font-bold uppercase leading-none tracking-tight"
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
          {!match.isOrganizer && (
            <StartConversationButton
              target={{ kind: "MatchOrganizer", matchId }}
              label="Enviar mensagem ao organizador"
              testId="match-details-message-organizer"
            />
          )}
          {match.organizerRating && (
            <p
              data-testid="match-details-rating"
              className="text-sm text-muted-foreground"
            >
              <span aria-hidden="true">★</span> Organizador:{" "}
              {formatRatingSummary(match.organizerRating)}
            </p>
          )}
        </div>

        {outcomeNotice !== null && (
          <p
            role="status"
            data-testid="match-details-outcome-notice"
            className="rounded-2xl bg-[var(--color-warning-bg)] px-4 py-3 text-sm font-semibold text-[var(--color-warning)]"
          >
            {outcomeNotice}
          </p>
        )}

        {isOccurrenceCancelled && (
          <p
            role="status"
            data-testid="match-details-occurrence-cancelled"
            className="rounded-2xl bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-semibold text-[var(--color-danger)]"
          >
            Esta data foi cancelada.
            {match.occurrences.some(
              (o) =>
                o.occurrenceId !== match.occurrenceId &&
                o.status !== "Cancelled",
            ) && " As outras datas da partida seguem de pé."}
          </p>
        )}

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

        {showWaitlistBanner && (
          <div className="flex flex-col gap-3">
            <div
              ref={statusBannerRef}
              tabIndex={-1}
              role="status"
              data-testid="match-details-waitlist-banner"
              className="flex items-start gap-3 rounded-2xl bg-[var(--color-warning-bg)] px-4 py-3 text-sm font-semibold text-[var(--color-warning)] outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
            >
              <Clock aria-hidden="true" className="mt-0.5 size-5 shrink-0" />
              <p>Você está na lista de espera</p>
            </div>
            {!isSoldOut && (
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
                  className="flex flex-wrap items-center gap-2 text-sm"
                >
                  <span>Tem certeza? Você perde seu lugar na fila.</span>
                  <Button
                    type="button"
                    disabled={leavingWaitlist}
                    aria-busy={leavingWaitlist}
                    onClick={() => void handleLeaveWaitlist(match, loadedAt)}
                    data-testid="match-details-leave-waitlist-confirm"
                  >
                    {leavingWaitlist ? "Saindo…" : "Sim, sair da lista"}
                  </Button>
                  <Button
                    type="button"
                    variant="outline"
                    onClick={() => setConfirmingLeave(false)}
                    data-testid="match-details-leave-waitlist-dismiss"
                  >
                    Voltar
                  </Button>
                </div>
              ) : (
                <Button
                  type="button"
                  variant="outline"
                  disabled={leavingWaitlist}
                  onClick={() => setConfirmingLeave(true)}
                  data-testid="match-details-leave-waitlist"
                  className="self-start"
                >
                  Sair da lista de espera
                </Button>
              ))}
          </div>
        )}

        {hasActiveReservation && (
          <div className="flex flex-col gap-3">
            <div
              ref={statusBannerRef}
              tabIndex={-1}
              role="status"
              data-testid={
                reservationStatus === "Confirmed"
                  ? "match-details-confirmed-banner"
                  : "match-details-pending-banner"
              }
              className={`flex items-start gap-3 rounded-2xl px-4 py-3 text-sm font-semibold outline-none focus-visible:ring-3 focus-visible:ring-ring/50 ${
                reservationStatus === "Confirmed"
                  ? "bg-[var(--color-success-bg)] text-[var(--color-success)]"
                  : "bg-[var(--color-warning-bg)] text-[var(--color-warning)]"
              }`}
            >
              {reservationStatus === "Confirmed" ? (
                <Check aria-hidden="true" className="mt-0.5 size-5 shrink-0" />
              ) : (
                <Clock aria-hidden="true" className="mt-0.5 size-5 shrink-0" />
              )}
              <p>
                {reservationStatus === "Confirmed"
                  ? "Você tá dentro! Te vemos na quadra."
                  : "Pedido enviado. O organizador vai confirmar sua vaga."}
              </p>
            </div>
            {reservationStatus === "Confirmed" && match.myPaymentStatus && (
              <div
                className="flex flex-col gap-1 rounded-2xl border border-border px-4 py-3 text-sm"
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
                <p className="text-xs text-muted-foreground">
                  {PAYMENT_NOTICE}
                </p>
              </div>
            )}
            {canCancel &&
              (confirmingCancel ? (
                <div
                  role="group"
                  aria-label="Confirmar cancelamento da vaga"
                  className="flex flex-wrap items-center gap-2 text-sm"
                >
                  <span>Tem certeza? Você perde sua vaga nessa partida.</span>
                  <Button
                    type="button"
                    disabled={cancelling}
                    aria-busy={cancelling}
                    onClick={() => void handleCancel(match, loadedAt)}
                    data-testid="match-details-cancel-reservation-confirm"
                  >
                    {cancelling ? "Cancelando…" : "Sim, cancelar vaga"}
                  </Button>
                  <Button
                    type="button"
                    variant="outline"
                    onClick={() => setConfirmingCancel(false)}
                    data-testid="match-details-cancel-reservation-dismiss"
                  >
                    Voltar
                  </Button>
                </div>
              ) : (
                <Button
                  type="button"
                  variant="outline"
                  disabled={cancelling}
                  onClick={() => setConfirmingCancel(true)}
                  data-testid="match-details-cancel-reservation"
                  className="self-start"
                >
                  Cancelar vaga
                </Button>
              ))}
          </div>
        )}

        <dl className="grid grid-cols-3 divide-x divide-border rounded-2xl border border-border bg-card py-3 text-center">
          <div
            className="flex flex-col gap-1 px-2"
            data-testid="match-details-datetime"
          >
            <dt className="text-xs text-muted-foreground">
              {capitalize(weekdayDateFormatter.format(startsAt))}
            </dt>
            <dd className="font-display text-2xl font-bold">
              {timeFormatter.format(startsAt)}
              <span
                data-testid="match-details-endtime"
                className="text-base font-semibold text-muted-foreground"
              >
                –{timeFormatter.format(endsAt)}
              </span>
            </dd>
          </div>
          <div className="flex flex-col gap-1 px-2">
            <dt className="text-xs text-muted-foreground">Por pessoa</dt>
            <dd
              data-testid="match-details-price"
              className="font-display text-2xl font-bold"
            >
              {price}
            </dd>
          </div>
          <div className="flex flex-col gap-1 px-2">
            <dt className="text-xs text-muted-foreground">Distância</dt>
            <dd
              data-testid="match-details-distance"
              className="font-display text-2xl font-bold"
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
            <h2
              id="match-details-occurrences-title"
              className="font-display text-xl font-bold uppercase"
            >
              Datas da partida
            </h2>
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
                      className={`flex items-center justify-between gap-3 rounded-2xl border px-4 py-3 text-sm outline-none focus-visible:ring-3 focus-visible:ring-ring/50 ${
                        isCurrent
                          ? "border-primary bg-card font-semibold"
                          : "border-border hover:bg-muted"
                      }`}
                    >
                      <span>
                        {capitalize(weekdayDateFormatter.format(optionStart))} ·{" "}
                        {timeFormatter.format(optionStart)}
                      </span>
                      <span className="text-xs font-semibold text-muted-foreground">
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
          <div className="flex items-baseline justify-between">
            <h2
              id="match-details-lineup-title"
              className="font-display text-2xl font-bold uppercase"
            >
              Escalação
            </h2>
            <span
              data-testid="match-details-slots"
              className="text-sm font-semibold text-primary"
            >
              {match.availableSlots} vagas
            </span>
          </div>
          <p
            data-testid="match-details-confirmed-count"
            className="text-sm text-muted-foreground"
          >
            {match.confirmedCount} de {match.totalCapacity} confirmados
          </p>
          <p
            data-testid="match-details-min-players"
            className="text-xs text-muted-foreground"
          >
            mín. {match.minimumPlayers} jogadores
          </p>
          <div className="flex flex-wrap gap-2">
            {Array.from({ length: emptySlotCount }, (_, index) => (
              <span
                key={index}
                data-testid="match-details-empty-slot"
                aria-hidden="true"
                className="flex size-8 items-center justify-center rounded-full border-2 border-dashed border-primary text-primary"
              >
                <Plus className="size-4" />
              </span>
            ))}
            {hiddenSlotCount > 0 && (
              <span
                data-testid="match-details-more-slots"
                className="flex h-8 items-center justify-center rounded-full bg-muted px-3 text-xs font-semibold text-muted-foreground"
              >
                +{hiddenSlotCount}
              </span>
            )}
          </div>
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
          <section className="flex flex-col gap-1">
            <h2 className="font-display text-xl font-bold uppercase">
              Sobre a partida
            </h2>
            <p
              data-testid="match-details-description"
              className="whitespace-pre-line text-sm leading-relaxed text-muted-foreground"
            >
              {match.description}
            </p>
          </section>
        )}

        {match.additionalInstructions && (
          <section className="flex flex-col gap-1">
            <h2 className="font-display text-xl font-bold uppercase">
              Instruções adicionais
            </h2>
            <p
              data-testid="match-details-instructions"
              className="whitespace-pre-line text-sm leading-relaxed text-muted-foreground"
            >
              {match.additionalInstructions}
            </p>
          </section>
        )}
      </div>

      <div className="fixed inset-x-0 bottom-(--app-bottom-nav-h) z-30 border-t border-border bg-background md:bottom-0">
        <div
          ref={feedbackRef}
          tabIndex={-1}
          role="status"
          aria-live="polite"
          data-testid="match-details-reserve-feedback"
          className="mx-auto w-full max-w-2xl px-6 outline-none empty:hidden"
        >
          {feedback !== null && (
            <p
              role={feedback.tone === "error" ? "alert" : undefined}
              className={`mt-3 flex flex-wrap items-center gap-x-3 gap-y-1 rounded-md px-4 py-3 text-sm font-medium ${
                feedback.tone === "error"
                  ? "bg-[var(--color-danger-bg)] text-[var(--color-danger)]"
                  : "bg-[var(--color-success-bg)] text-[var(--color-success)]"
              }`}
            >
              <span>{feedback.message}</span>
              {feedback.link && (
                <Link
                  href={feedback.link.href}
                  data-testid="match-details-reserve-feedback-link"
                  className="font-semibold underline underline-offset-4"
                >
                  {feedback.link.label}
                </Link>
              )}
            </p>
          )}
        </div>
        <div className="mx-auto flex w-full max-w-2xl items-center gap-4 px-6 py-4">
          <div className="flex flex-col">
            <span className="font-display text-2xl font-bold leading-none">
              {price}
            </span>
            {!match.isFree && (
              <span className="text-xs text-muted-foreground">por pessoa</span>
            )}
          </div>
          <div className="flex flex-1 flex-col gap-2">
            {showReserveButton && (
              <Button
                type="button"
                disabled={reserveDisabled}
                aria-busy={reserving}
                onClick={() => void handleReserve(match, loadedAt)}
                data-testid="match-details-reserve"
                className="h-12 w-full rounded-full text-base font-semibold"
              >
                {reserveLabel}
              </Button>
            )}
            {canJoinWaitlist && (
              <Button
                type="button"
                variant={isManual ? "default" : "outline"}
                disabled={joiningWaitlist || reserving || leavingWaitlist}
                aria-busy={joiningWaitlist}
                onClick={() => void handleJoinWaitlist(match, loadedAt)}
                data-testid="match-details-join-waitlist"
                className="h-12 w-full rounded-full text-base font-semibold"
              >
                {joiningWaitlist ? "Entrando…" : "Entrar na lista de espera"}
              </Button>
            )}
          </div>
        </div>
      </div>
    </main>
  );
}
