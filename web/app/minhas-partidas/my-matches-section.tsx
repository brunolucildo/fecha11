"use client";

import { Fragment, useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { apiFetch } from "@/lib/session";
import { SPORT_CATEGORY_LABELS } from "@/lib/match-reference-data";
import { AlertCircle, Share2 } from "lucide-react";
import { SharePanel } from "@/components/share-panel";
import { Button } from "@/components/ui/button";
import { EmptyState } from "@/components/ui/empty-state";
import { FillBar } from "@/components/ui/fill-bar";
import { SectionTitle } from "@/components/ui/page";
import { StatusPill, type PillTone } from "@/components/ui/status-pill";

/**
 * Subseção de "Minhas partidas" (spec 0012, `.plans/0012-my-matches-plan.md`,
 * Fatia 3, N7): cada subseção tem fetch próprio, skeleton, vazio dedicado,
 * erro com "Tentar de novo" e "Carregar mais" sem duplicar itens por id.
 */

export type MyReservationReason =
  "Cancelled" | "Rejected" | "Removed" | "MatchCancelled" | "Expired";

export type MyReservationItem = {
  reservationId: string;
  status: string;
  reason: MyReservationReason | null;
  matchId: string;
  occurrenceId: string;
  matchName: string;
  sportCategoryId: string;
  startsAt: string;
  city: string;
  state: string;
  matchStatus: string;
  occurrenceStatus: string;
  isOrganizer: boolean;
  availableSlots: number;
  totalCapacity: number;
  confirmedCount: number;
};

export type MyOrganizedItem = {
  matchId: string;
  occurrenceId: string;
  name: string;
  sportCategoryId: string;
  startsAt: string;
  city: string;
  state: string;
  matchStatus: string;
  occurrenceStatus: string;
  totalCapacity: number;
  confirmedCount: number;
  availableSlots: number;
  pendingCount: number;
  shareCode: string;
  neighborhood: string | null;
  isSeries: boolean;
};

type PagedResponse<T> = {
  items: T[];
  page: number;
  pageSize: number;
  hasNextPage: boolean;
};

type ListState<T> =
  | { kind: "loading" }
  | { kind: "error" }
  | { kind: "forbidden" }
  | { kind: "ready"; items: T[]; page: number; hasNextPage: boolean };

const PAGE_SIZE = 20;

const REASON_LABELS: Record<MyReservationReason, string> = {
  Cancelled: "Cancelada por você",
  Rejected: "Pedido recusado",
  Removed: "Removido da partida",
  MatchCancelled: "Partida cancelada",
  Expired: "Pedido sem resposta",
};

const dateTimeFormatter = new Intl.DateTimeFormat("pt-BR", {
  weekday: "short",
  day: "2-digit",
  month: "2-digit",
  hour: "2-digit",
  minute: "2-digit",
  timeZone: "America/Sao_Paulo",
});

function useMyList<T>(
  path: string,
  idOf: (item: T) => string,
  onUnauthorized: () => void,
) {
  const [state, setState] = useState<ListState<T>>({ kind: "loading" });
  const [reloadToken, setReloadToken] = useState(0);
  const [loadingMore, setLoadingMore] = useState(false);
  const [loadMoreFailed, setLoadMoreFailed] = useState(false);
  const loadingMoreRef = useRef(false);
  const idOfRef = useRef(idOf);
  const onUnauthorizedRef = useRef(onUnauthorized);

  useEffect(() => {
    idOfRef.current = idOf;
    onUnauthorizedRef.current = onUnauthorized;
  });

  useEffect(() => {
    const controller = new AbortController();

    async function load() {
      try {
        const response = await apiFetch(
          `${path}&page=1&pageSize=${PAGE_SIZE}`,
          { signal: controller.signal },
        );
        if (controller.signal.aborted) {
          return;
        }
        if (response.status === 401) {
          onUnauthorizedRef.current();
          return;
        }
        if (response.status === 403) {
          setState({ kind: "forbidden" });
          return;
        }
        if (!response.ok) {
          setState({ kind: "error" });
          return;
        }
        const body = (await response.json()) as PagedResponse<T>;
        if (controller.signal.aborted) {
          return;
        }
        setState({
          kind: "ready",
          items: body.items,
          page: body.page,
          hasNextPage: body.hasNextPage,
        });
      } catch {
        if (!controller.signal.aborted) {
          setState({ kind: "error" });
        }
      }
    }

    void load();
    return () => controller.abort();
  }, [path, reloadToken]);

  const retry = useCallback(() => {
    setState({ kind: "loading" });
    setReloadToken((token) => token + 1);
  }, []);

  const loadMore = useCallback(async () => {
    if (state.kind !== "ready" || loadingMoreRef.current) {
      return;
    }
    loadingMoreRef.current = true;
    setLoadingMore(true);
    setLoadMoreFailed(false);
    try {
      const response = await apiFetch(
        `${path}&page=${state.page + 1}&pageSize=${PAGE_SIZE}`,
      );
      if (response.status === 401) {
        onUnauthorizedRef.current();
        return;
      }
      if (!response.ok) {
        setLoadMoreFailed(true);
        return;
      }
      const body = (await response.json()) as PagedResponse<T>;
      setState((current) => {
        if (current.kind !== "ready") {
          return current;
        }
        const seen = new Set(
          current.items.map((item) => idOfRef.current(item)),
        );
        const fresh = body.items.filter(
          (item) => !seen.has(idOfRef.current(item)),
        );
        return {
          kind: "ready",
          items: [...current.items, ...fresh],
          page: body.page,
          hasNextPage: body.hasNextPage,
        };
      });
    } catch {
      setLoadMoreFailed(true);
    } finally {
      loadingMoreRef.current = false;
      setLoadingMore(false);
    }
  }, [path, state]);

  return { state, retry, loadMore, loadingMore, loadMoreFailed };
}

function Skeleton() {
  return (
    <div
      role="status"
      aria-busy="true"
      data-testid="my-matches-skeleton"
      className="grid gap-3 md:grid-cols-2"
    >
      <span className="sr-only">Carregando…</span>
      {[0, 1].map((index) => (
        <div
          key={index}
          aria-hidden="true"
          className="h-[138px] animate-pulse rounded-xl bg-muted"
        />
      ))}
    </div>
  );
}

function Badge({
  children,
  testId,
  tone = "neutral",
}: {
  children: string;
  testId?: string;
  tone?: PillTone;
}) {
  return (
    <StatusPill data-testid={testId} tone={tone}>
      {children}
    </StatusPill>
  );
}

const weekdayFormatter = new Intl.DateTimeFormat("pt-BR", {
  weekday: "short",
  timeZone: "America/Sao_Paulo",
});
const dayFormatter = new Intl.DateTimeFormat("pt-BR", {
  day: "2-digit",
  month: "2-digit",
  timeZone: "America/Sao_Paulo",
});
const timeFormatter = new Intl.DateTimeFormat("pt-BR", {
  hour: "2-digit",
  minute: "2-digit",
  timeZone: "America/Sao_Paulo",
});

// Ocupadas = confirmadas + vagas já preenchidas externas (spec 0033):
// `confirmedCount` só conta reservas, então deriva-se da capacidade.
function occupiedSlots(item: {
  totalCapacity: number;
  availableSlots: number;
}) {
  return Math.max(0, item.totalCapacity - item.availableSlots);
}

function CardShell({
  href,
  testId,
  name,
  sportCategoryId,
  startsAt,
  city,
  state,
  confirmedCount,
  totalCapacity,
  badges,
  notice,
  actions,
}: {
  href: string;
  testId: string;
  name: string;
  sportCategoryId: string;
  startsAt: string;
  city: string;
  state: string;
  confirmedCount: number;
  totalCapacity: number;
  badges: React.ReactNode;
  notice?: React.ReactNode;
  actions?: React.ReactNode;
}) {
  const sportLabel = SPORT_CATEGORY_LABELS[sportCategoryId] ?? sportCategoryId;
  const date = new Date(startsAt);
  return (
    <li
      data-testid={testId}
      className="overflow-hidden rounded-xl border border-border bg-card text-card-foreground shadow-card transition-[transform,box-shadow] duration-200 ease-out-quint focus-within:ring-3 focus-within:ring-ring/50 hover:-translate-y-0.5 hover:shadow-lift"
    >
      <Link href={href} className="flex gap-4 p-4 outline-none">
        <div
          aria-hidden="true"
          className="pitch flex w-16 shrink-0 flex-col items-center justify-center gap-1 rounded-lg py-3 text-white"
        >
          <span className="text-xs font-semibold capitalize">
            {weekdayFormatter.format(date).replace(".", "")}
          </span>
          <span className="score text-[22px]">{dayFormatter.format(date)}</span>
        </div>
        <div className="flex min-w-0 flex-1 flex-col gap-2">
          <div className="flex items-baseline justify-between gap-3">
            <span className="score text-[22px] text-primary">
              {timeFormatter.format(date)}
            </span>
            <span className="truncate text-sm text-muted-foreground">
              {sportLabel}
            </span>
          </div>
          <span className="font-display text-[24px] leading-[1.05] font-bold tracking-tight text-balance">
            {name}
          </span>
          <span className="sr-only">
            {dateTimeFormatter.format(date)} · {city}/{state}
          </span>
          <span aria-hidden="true" className="text-sm text-muted-foreground">
            {city}/{state}
          </span>
          <FillBar
            value={confirmedCount}
            max={totalCapacity}
            label={`${confirmedCount} de ${totalCapacity} confirmados`}
            showCount={false}
          />
          <span className="flex flex-wrap items-center gap-2">
            <span
              data-testid="my-matches-confirmed"
              className="text-sm font-semibold"
            >
              {confirmedCount}/{totalCapacity} confirmados
            </span>
            {badges}
          </span>
          {notice}
        </div>
      </Link>
      {actions && <div className="flex px-4 pb-4">{actions}</div>}
    </li>
  );
}

function statusBadge(status: string) {
  switch (status) {
    case "Confirmed":
      return <Badge tone="success">Confirmada</Badge>;
    case "Pending":
      return <Badge tone="warning">Pendente</Badge>;
    case "Waitlisted":
      return <Badge tone="warning">Lista de espera</Badge>;
    default:
      return null;
  }
}

export function ReservationCard({
  item,
  showReason,
}: {
  item: MyReservationItem;
  showReason: boolean;
}) {
  return (
    <CardShell
      href={`/matches/${item.matchId}?occurrenceId=${item.occurrenceId}`}
      testId={`my-reservation-${item.reservationId}`}
      name={item.matchName}
      sportCategoryId={item.sportCategoryId}
      startsAt={item.startsAt}
      city={item.city}
      state={item.state}
      confirmedCount={occupiedSlots(item)}
      totalCapacity={item.totalCapacity}
      badges={
        <>
          {item.isOrganizer && (
            <Badge tone="accent" testId="my-matches-organizer-badge">
              Você organiza
            </Badge>
          )}
          {!showReason && statusBadge(item.status)}
          {showReason && item.reason !== null && (
            <Badge tone="danger" testId="my-matches-reason">
              {REASON_LABELS[item.reason]}
            </Badge>
          )}
        </>
      }
    />
  );
}

export function OrganizedCard({
  item,
  allowPendingLink,
  shareCode,
  onShareCodeRegenerated,
}: {
  item: MyOrganizedItem;
  allowPendingLink: boolean;
  /** Código vigente quando o organizador gerou novo link (R18); senão o do item. */
  shareCode?: string;
  onShareCodeRegenerated?: (matchId: string, shareCode: string) => void;
}) {
  const [sharing, setSharing] = useState(false);
  const hasPending = allowPendingLink && item.pendingCount > 0;
  const isCancelled =
    item.matchStatus === "Cancelled" || item.occurrenceStatus === "Cancelled";
  return (
    <CardShell
      actions={
        !isCancelled && (
          <>
            <Button
              type="button"
              variant="outline"
              size="sm"
              className="min-h-11"
              data-testid={`my-organized-share-${item.occurrenceId}`}
              onClick={() => setSharing(true)}
            >
              <Share2 aria-hidden="true" />
              Compartilhar
            </Button>
            <SharePanel
              open={sharing}
              onClose={() => setSharing(false)}
              shareCode={shareCode ?? item.shareCode}
              name={item.name}
              startsAt={item.startsAt}
              neighborhood={item.neighborhood}
              city={item.city}
              occurrenceId={item.isSeries ? item.occurrenceId : null}
              canRegenerate
              matchId={item.matchId}
              onRegenerated={(code) =>
                onShareCodeRegenerated?.(item.matchId, code)
              }
            />
          </>
        )
      }
      href={
        hasPending
          ? `/matches/${item.matchId}?occurrenceId=${item.occurrenceId}#pedidos`
          : `/matches/${item.matchId}?occurrenceId=${item.occurrenceId}`
      }
      testId={`my-organized-${item.occurrenceId}`}
      name={item.name}
      sportCategoryId={item.sportCategoryId}
      startsAt={item.startsAt}
      city={item.city}
      state={item.state}
      confirmedCount={occupiedSlots(item)}
      totalCapacity={item.totalCapacity}
      badges={
        <>
          {hasPending && (
            <Badge tone="warning" testId="my-matches-pending">
              {item.pendingCount === 1
                ? "1 pedido pendente"
                : `${item.pendingCount} pedidos pendentes`}
            </Badge>
          )}
          {isCancelled && (
            <Badge tone="danger" testId="my-matches-cancelled">
              Partida cancelada
            </Badge>
          )}
        </>
      }
    />
  );
}

export function MySection<T>({
  title,
  testId,
  path,
  idOf,
  renderItem,
  emptyMessage,
  emptyAction,
  onUnauthorized,
}: {
  title: string;
  testId: string;
  path: string;
  idOf: (item: T) => string;
  renderItem: (item: T) => React.ReactNode;
  emptyMessage: string;
  emptyAction?: { href: string; label: string };
  onUnauthorized: () => void;
}) {
  const { state, retry, loadMore, loadingMore, loadMoreFailed } = useMyList<T>(
    path,
    idOf,
    onUnauthorized,
  );
  const headingId = `${testId}-title`;

  return (
    <section
      aria-labelledby={headingId}
      data-testid={testId}
      className="flex flex-col gap-4"
    >
      <SectionTitle id={headingId}>{title}</SectionTitle>

      {state.kind === "loading" && <Skeleton />}

      {state.kind === "forbidden" && (
        <p
          role="alert"
          data-testid={`${testId}-forbidden`}
          className="flex items-start gap-2 rounded-xl bg-danger-bg px-4 py-3 text-sm font-medium text-danger"
        >
          <AlertCircle aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
          <span>
            Confirme seu e-mail para ver suas partidas.{" "}
            <Link href="/verifique-seu-email" className="underline">
              Confirmar e-mail
            </Link>
          </span>
        </p>
      )}

      {state.kind === "error" && (
        <div
          role="alert"
          data-testid={`${testId}-error`}
          className="flex flex-col items-start gap-3 rounded-xl bg-danger-bg px-4 py-4 text-sm font-medium text-danger"
        >
          <p className="flex items-center gap-2">
            <AlertCircle aria-hidden="true" className="size-4 shrink-0" />
            Não deu pra carregar essa lista agora.
          </p>
          <Button
            type="button"
            variant="outline"
            onClick={retry}
            data-testid={`${testId}-retry`}
          >
            Tentar de novo
          </Button>
        </div>
      )}

      {state.kind === "ready" && state.items.length === 0 && (
        <EmptyState
          data-testid={`${testId}-empty`}
          action={
            emptyAction && (
              <Button asChild size="sm" variant="brand">
                <Link href={emptyAction.href}>{emptyAction.label}</Link>
              </Button>
            )
          }
        >
          <p>{emptyMessage}</p>
        </EmptyState>
      )}

      {state.kind === "ready" && state.items.length > 0 && (
        <ul className="grid gap-3 md:grid-cols-2">
          {state.items.map((item) => (
            <Fragment key={idOf(item)}>{renderItem(item)}</Fragment>
          ))}
        </ul>
      )}

      {state.kind === "ready" && state.hasNextPage && (
        <div className="flex flex-col items-start gap-2">
          {loadMoreFailed && (
            <p role="alert" className="text-sm font-medium text-danger">
              Não deu pra carregar mais agora. Tente de novo.
            </p>
          )}
          <Button
            type="button"
            variant="outline"
            disabled={loadingMore}
            onClick={() => void loadMore()}
            data-testid={`${testId}-load-more`}
          >
            {loadingMore ? "Carregando…" : "Carregar mais"}
          </Button>
        </div>
      )}
    </section>
  );
}
