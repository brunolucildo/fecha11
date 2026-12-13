"use client";

import Link from "next/link";
import { useCallback, useEffect, useRef, useState } from "react";
import { Button } from "@/components/ui/button";
import { SectionTitle } from "@/components/ui/page";
import {
  COMPETITION_LEVEL_LABELS,
  SPORT_CATEGORY_LABELS,
} from "@/lib/match-reference-data";
import {
  fetchPlayerStatistics,
  isEmptyStatistics,
  type PlayerStatistics as Statistics,
  type StatisticsCount,
} from "@/lib/statistics";

type State =
  | { kind: "loading" }
  | { kind: "error" }
  | { kind: "loaded"; statistics: Statistics };

function Breakdown({
  title,
  testId,
  items,
  labels,
}: {
  title: string;
  testId: string;
  items: StatisticsCount[];
  labels: Record<string, string>;
}) {
  if (items.length === 0) {
    return null;
  }
  return (
    <div className="flex flex-col gap-2">
      <h3 className="text-sm font-semibold">{title}</h3>
      <ul data-testid={testId} className="flex flex-wrap gap-2">
        {items.map((item) => (
          <li
            key={item.id}
            className="rounded-full bg-muted px-3 py-1 text-xs font-semibold text-muted-foreground"
          >
            {labels[item.id] ?? item.id}: {item.count}
          </li>
        ))}
      </ul>
    </div>
  );
}

function Figure({
  testId,
  value,
  label,
}: {
  testId: string;
  value: number;
  label: string;
}) {
  return (
    <div className="flex flex-col gap-1 rounded-xl border border-border bg-card p-4">
      <span data-testid={testId} className="score text-[40px] leading-none">
        {value}
      </span>
      <span className="text-xs leading-snug text-muted-foreground">
        {label}
      </span>
    </div>
  );
}

/**
 * "Minhas estatísticas" em `/perfil` (spec 0022): jogos, partidas organizadas,
 * sequência e a quebra por categoria e nível. Só do próprio usuário; usuário sem
 * histórico vê o convite para a primeira partida.
 */
export function PlayerStatistics({
  userId,
  onUnauthorized,
}: {
  userId: string;
  onUnauthorized?: () => void;
}) {
  const [state, setState] = useState<State>({ kind: "loading" });
  const [attempt, setAttempt] = useState(0);
  // O pai recria o callback a cada render; a ref evita refazer a consulta por isso.
  const unauthorizedRef = useRef(onUnauthorized);
  useEffect(() => {
    unauthorizedRef.current = onUnauthorized;
  });

  useEffect(() => {
    let active = true;
    void (async () => {
      const result = await fetchPlayerStatistics(userId);
      if (!active) {
        return;
      }
      if (result.kind === "unauthorized") {
        unauthorizedRef.current?.();
        setState({ kind: "error" });
        return;
      }
      setState(
        result.kind === "ok"
          ? { kind: "loaded", statistics: result.statistics }
          : { kind: "error" },
      );
    })();
    return () => {
      active = false;
    };
  }, [userId, attempt]);

  const retry = useCallback(() => {
    setState({ kind: "loading" });
    setAttempt((value) => value + 1);
  }, []);

  return (
    <section
      data-testid="player-statistics"
      className="flex w-full flex-col gap-4"
    >
      <SectionTitle>Minhas estatísticas</SectionTitle>

      {state.kind === "loading" && (
        <p
          data-testid="player-statistics-loading"
          className="text-sm text-muted-foreground"
        >
          Carregando…
        </p>
      )}

      {state.kind === "error" && (
        <div className="flex flex-col items-start gap-2">
          <p
            role="status"
            data-testid="player-statistics-error"
            className="text-sm text-muted-foreground"
          >
            Não foi possível carregar as estatísticas agora.
          </p>
          <Button
            type="button"
            variant="outline"
            onClick={retry}
            data-testid="player-statistics-retry"
          >
            Tentar de novo
          </Button>
        </div>
      )}

      {state.kind === "loaded" && isEmptyStatistics(state.statistics) && (
        <p
          data-testid="player-statistics-empty"
          className="text-sm text-muted-foreground"
        >
          Você ainda não jogou nenhuma partida.{" "}
          <Link
            href="/explorar"
            className="font-semibold text-primary underline underline-offset-4"
          >
            Encontre a sua primeira partida
          </Link>
          .
        </p>
      )}

      {state.kind === "loaded" && !isEmptyStatistics(state.statistics) && (
        <>
          <div className="grid grid-cols-3 gap-3">
            <Figure
              testId="player-statistics-played"
              value={state.statistics.totalPlayed}
              label="jogos"
            />
            <Figure
              testId="player-statistics-organized"
              value={state.statistics.organized}
              label="partidas organizadas"
            />
            <Figure
              testId="player-statistics-streak"
              value={state.statistics.longestStreak}
              label="jogos seguidos (maior sequência)"
            />
          </div>
          <Breakdown
            title="Por categoria"
            testId="player-statistics-categories"
            items={state.statistics.byCategory}
            labels={SPORT_CATEGORY_LABELS}
          />
          <Breakdown
            title="Por nível"
            testId="player-statistics-levels"
            items={state.statistics.byLevel}
            labels={COMPETITION_LEVEL_LABELS}
          />
        </>
      )}
    </section>
  );
}
