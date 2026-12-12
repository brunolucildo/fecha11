"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { Button } from "@/components/ui/button";
import {
  countUnlocked,
  fetchMyBadges,
  formatUnlockedAt,
  type Badge,
} from "@/lib/badges";

type State =
  { kind: "loading" } | { kind: "error" } | { kind: "loaded"; badges: Badge[] };

/**
 * "Meus emblemas" em `/perfil` (spec 0023): o catálogo inteiro, com os
 * bloqueados visíveis (acinzentados) e a descrição de como conquistar. Abrir a
 * seção é o gatilho que concede o que o usuário já merece; erro fica isolado,
 * com retry, sem derrubar o restante do perfil.
 */
export function Badges({ onUnauthorized }: { onUnauthorized?: () => void }) {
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
      const result = await fetchMyBadges();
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
          ? { kind: "loaded", badges: result.badges }
          : { kind: "error" },
      );
    })();
    return () => {
      active = false;
    };
  }, [attempt]);

  const retry = useCallback(() => {
    setState({ kind: "loading" });
    setAttempt((value) => value + 1);
  }, []);

  return (
    <section
      data-testid="badges"
      className="flex w-full flex-col gap-4 rounded-lg border border-border bg-card p-6 text-card-foreground"
    >
      <h2 className="font-display text-xl font-semibold uppercase tracking-tight">
        Meus emblemas
      </h2>

      {state.kind === "loading" && (
        <p
          data-testid="badges-loading"
          className="text-sm text-muted-foreground"
        >
          Carregando…
        </p>
      )}

      {state.kind === "error" && (
        <div className="flex flex-col items-start gap-2">
          <p
            role="status"
            data-testid="badges-error"
            className="text-sm text-muted-foreground"
          >
            Não foi possível carregar os emblemas agora.
          </p>
          <Button
            type="button"
            variant="outline"
            onClick={retry}
            data-testid="badges-retry"
          >
            Tentar de novo
          </Button>
        </div>
      )}

      {state.kind === "loaded" && (
        <>
          <p
            data-testid="badges-summary"
            className="text-sm text-muted-foreground"
          >
            {countUnlocked(state.badges)} de {state.badges.length} conquistados
          </p>
          <ul className="grid grid-cols-2 gap-3 sm:grid-cols-4">
            {state.badges.map((badge) => (
              <li
                key={badge.id}
                data-testid={`badge-${badge.id}`}
                data-unlocked={badge.unlocked ? "true" : "false"}
                className={`flex flex-col items-center gap-1 rounded-lg border border-border p-3 text-center ${
                  badge.unlocked ? "" : "opacity-50 grayscale"
                }`}
              >
                <span aria-hidden="true" className="text-3xl">
                  {badge.icon}
                </span>
                <span className="text-sm font-semibold">{badge.name}</span>
                <span className="text-xs text-muted-foreground">
                  {badge.unlocked && badge.unlockedAt
                    ? `Desbloqueado em ${formatUnlockedAt(badge.unlockedAt)}`
                    : badge.description}
                </span>
                <span className="sr-only">
                  {badge.unlocked ? "Conquistado" : "Bloqueado"}
                </span>
              </li>
            ))}
          </ul>
        </>
      )}
    </section>
  );
}
