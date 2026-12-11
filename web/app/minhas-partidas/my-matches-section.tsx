"use client";

import { Fragment, useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { apiFetch } from "@/lib/session";
import { SPORT_CATEGORY_LABELS } from "@/lib/match-reference-data";
import { Button } from "@/components/ui/button";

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
      className="flex flex-col gap-2"
    >
      <span className="sr-only">Carregando…</span>
      {[0, 1].map((index) => (
        <div
          key={index}
          aria-hidden="true"
          className="h-20 animate-pulse rounded-lg bg-muted"
        />
      ))}
    </div>
  );
}

function Badge({
  children,
  testId,
  tone = "muted",
}: {
  children: string;
  testId?: string;
  tone?: "muted" | "accent";
}) {
  return (
    <span
      data-testid={testId}
      className={
        tone === "accent"
          ? "rounded-full bg-primary px-2.5 py-0.5 text-xs font-semibold text-primary-foreground"
          : "rounded-full bg-muted px-2.5 py-0.5 text-xs font-semibold text-muted-foreground"
      }
    >
      {children}
    </span>
  );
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
}) {
  const sportLabel = SPORT_CATEGORY_LABELS[sportCategoryId] ?? sportCategoryId;
  return (
    <li
      data-testid={testId}
      className="overflow-hidden rounded-lg border border-border bg-card text-card-foreground transition-colors hover:bg-muted"
    >
      <Link
        href={href}
        className="flex flex-col gap-1.5 p-4 outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
      >
        <span className="text-sm font-medium text-muted-foreground">
          {sportLabel}
        </span>
        <span className="font-display text-lg font-semibold uppercase tracking-tight">
          {name}
        </span>
        <span className="text-sm text-muted-foreground">
          {dateTimeFormatter.format(new Date(startsAt))} · {city}/{state}
        </span>
        <span className="flex flex-wrap items-center gap-2 pt-1">
          <span
            data-testid="my-matches-confirmed"
            className="text-sm font-semibold"
          >
            {confirmedCount}/{totalCapacity} confirmados
          </span>
          {badges}
        </span>
      </Link>
    </li>
  );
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
      confirmedCount={item.confirmedCount}
      totalCapacity={item.totalCapacity}
      badges={
        <>
          {item.isOrganizer && (
            <Badge tone="accent" testId="my-matches-organizer-badge">
              Você organiza
            </Badge>
          )}
          {showReason && item.reason !== null && (
            <Badge testId="my-matches-reason">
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
}: {
  item: MyOrganizedItem;
  allowPendingLink: boolean;
}) {
  const hasPending = allowPendingLink && item.pendingCount > 0;
  const isCancelled =
    item.matchStatus === "Cancelled" || item.occurrenceStatus === "Cancelled";
  return (
    <CardShell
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
      confirmedCount={item.confirmedCount}
      totalCapacity={item.totalCapacity}
      badges={
        <>
          {hasPending && (
            <Badge tone="accent" testId="my-matches-pending">
              {item.pendingCount === 1
                ? "1 pedido pendente"
                : `${item.pendingCount} pedidos pendentes`}
            </Badge>
          )}
          {isCancelled && (
            <Badge testId="my-matches-cancelled">Partida cancelada</Badge>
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
      className="flex flex-col gap-3"
    >
      <h2
        id={headingId}
        className="font-display text-xl font-bold uppercase tracking-tight"
      >
        {title}
      </h2>

      {state.kind === "loading" && <Skeleton />}

      {state.kind === "forbidden" && (
        <p
          role="alert"
          data-testid={`${testId}-forbidden`}
          className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
        >
          Confirme seu e-mail para ver suas partidas.{" "}
          <Link href="/verifique-seu-email" className="underline">
            Confirmar e-mail
          </Link>
        </p>
      )}

      {state.kind === "error" && (
        <div
          role="alert"
          data-testid={`${testId}-error`}
          className="flex flex-col items-start gap-3 rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
        >
          <p>Não deu pra carregar essa lista agora.</p>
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
        <div
          data-testid={`${testId}-empty`}
          className="flex flex-col items-start gap-2 rounded-lg border border-dashed border-border p-4 text-sm text-muted-foreground"
        >
          <p>{emptyMessage}</p>
          {emptyAction && (
            <Link
              href={emptyAction.href}
              className="font-medium text-foreground underline underline-offset-4"
            >
              {emptyAction.label}
            </Link>
          )}
        </div>
      )}

      {state.kind === "ready" && state.items.length > 0 && (
        <ul className="flex flex-col gap-3">
          {state.items.map((item) => (
            <Fragment key={idOf(item)}>{renderItem(item)}</Fragment>
          ))}
        </ul>
      )}

      {state.kind === "ready" && state.hasNextPage && (
        <div className="flex flex-col items-start gap-2">
          {loadMoreFailed && (
            <p
              role="alert"
              className="text-sm font-medium text-[var(--color-danger)]"
            >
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
