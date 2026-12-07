"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import Image from "next/image";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { ArrowLeft, Plus, Share2 } from "lucide-react";
import { useAuth } from "@/lib/auth-context";
import { apiFetch } from "@/lib/session";
import { getSearchLocation } from "@/lib/search-location";
import { shareMatch } from "@/lib/share";
import {
  COMPETITION_LEVEL_LABELS,
  SPORT_CATEGORY_LABELS,
} from "@/lib/match-reference-data";
import { MatchLocation } from "@/components/match-location";
import { Button } from "@/components/ui/button";

/**
 * Corpo da tela de detalhes da partida (spec 0009,
 * `.plans/0009-match-details-plan.md`, Fatia 2a, R1–R6). Cliente: usa
 * `useAuth`/`apiFetch` como `/explorar`. Visitante anônimo é redirecionado
 * para `/login?redirect=/matches/{id}` e **nunca** chama a API de detalhes
 * (a API exige token; o shell não recebe dado sem sessão — D2).
 *
 * Consome `GET /api/v1/matches/{id}[?latitude=&longitude=]`: a coordenada
 * vem de `lib/search-location.ts` (memória, só navegação client-side desde a
 * `/explorar`); sem ela, distância "—". Estados: carregando, detalhes, 404
 * (não encontrada), 410 (cancelada) e erro de rede/5xx com "Tentar
 * novamente". "Quero jogar" é só um botão desabilitado ("Em breve", P1) —
 * reservar é a spec 0010.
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
  organizerDisplayName: string;
  neighborhood: string;
  city: string;
  state: string;
  distanceKm: number | null;
  coverImageUrl: string;
};

type ViewState =
  | { kind: "loading" }
  | { kind: "loaded"; match: MatchDetails }
  | { kind: "not-found" }
  | { kind: "cancelled" }
  | { kind: "error" };

const MAX_VISIBLE_EMPTY_SLOTS = 10;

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
  if (minAge !== null && maxAge !== null) {
    return `${minAge}–${maxAge}`;
  }
  if (minAge !== null) {
    return `${minAge}+`;
  }
  if (maxAge !== null) {
    return `até ${maxAge}`;
  }
  return null;
}

function formatApprovalMode(approvalMode: string): string {
  return approvalMode === "Manual"
    ? "aprovação manual"
    : "aprovação automática";
}

function buildDetailsPath(matchId: string): string {
  const params = new URLSearchParams();
  const location = getSearchLocation();
  if (location !== null) {
    params.set("latitude", String(location.latitude));
    params.set("longitude", String(location.longitude));
  }
  const query = params.toString();
  return `/api/v1/matches/${encodeURIComponent(matchId)}${query ? `?${query}` : ""}`;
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

export function MatchDetailsView({ matchId }: { matchId: string }) {
  const router = useRouter();
  const auth = useAuth();
  const [state, setState] = useState<ViewState>({ kind: "loading" });
  const [shareFeedback, setShareFeedback] = useState<string | null>(null);
  const requestIdRef = useRef(0);

  const load = useCallback(
    (signal?: AbortSignal) => {
      const requestId = ++requestIdRef.current;

      // Adiada para microtask (mesmo motivo de `/explorar`): evita setState
      // síncrono dentro de efeito.
      queueMicrotask(() => {
        if (requestId === requestIdRef.current) {
          setState({ kind: "loading" });
        }
      });

      apiFetch(buildDetailsPath(matchId), { signal })
        .then(async (response) => {
          if (requestId !== requestIdRef.current) {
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
            setState({ kind: "loaded", match });
          }
        })
        .catch((error: unknown) => {
          if (error instanceof DOMException && error.name === "AbortError") {
            return;
          }
          if (requestId === requestIdRef.current) {
            setState({ kind: "error" });
          }
        });
    },
    [matchId],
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
        `/login?redirect=${encodeURIComponent(`/matches/${matchId}`)}`,
      );
    }
  }, [auth.status, matchId, router]);

  async function handleShare(name: string) {
    // Sem latitude/longitude: só a origem + caminho da partida.
    const url = `${window.location.origin}/matches/${matchId}`;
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

  const { match } = state;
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

  return (
    <main className="flex flex-1 flex-col bg-background pb-28 text-foreground">
      <div className="relative mx-auto h-64 w-full max-w-2xl overflow-hidden">
        <Image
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
          className="absolute left-4 top-4 flex size-11 items-center justify-center rounded-full bg-[var(--color-brand-band)] text-white outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
        >
          <ArrowLeft aria-hidden="true" className="size-5" />
        </Link>
        <button
          type="button"
          aria-label="Compartilhar partida"
          data-testid="match-details-share"
          onClick={() => void handleShare(match.name)}
          className="absolute right-4 top-4 flex size-11 items-center justify-center rounded-full bg-[var(--color-brand-band)] text-white outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
        >
          <Share2 aria-hidden="true" className="size-5" />
        </button>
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
        </div>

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
              {match.distanceKm !== null
                ? `${distanceFormatter.format(match.distanceKm)} km`
                : "—"}
            </dd>
          </div>
        </dl>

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

        <MatchLocation
          mode="approximate"
          neighborhood={match.neighborhood}
          city={match.city}
          state={match.state}
        />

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

      <div className="fixed inset-x-0 bottom-0 border-t border-border bg-background">
        <div className="mx-auto flex w-full max-w-2xl items-center gap-4 px-6 py-4">
          <div className="flex flex-col">
            <span className="font-display text-2xl font-bold leading-none">
              {price}
            </span>
            {!match.isFree && (
              <span className="text-xs text-muted-foreground">por pessoa</span>
            )}
          </div>
          <Button
            type="button"
            disabled
            data-testid="match-details-reserve"
            className="h-12 flex-1 rounded-full text-base font-semibold"
          >
            Quero jogar · Em breve
          </Button>
        </div>
      </div>
    </main>
  );
}
