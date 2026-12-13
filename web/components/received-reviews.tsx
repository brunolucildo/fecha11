"use client";

import { useCallback, useEffect, useState } from "react";
import { Button } from "@/components/ui/button";
import { SectionTitle } from "@/components/ui/page";
import {
  fetchReceivedReviews,
  formatRating,
  type ReceivedReview,
  type ReceivedReviewsPage,
} from "@/lib/reviews";

const dateFormatter = new Intl.DateTimeFormat("pt-BR", {
  day: "2-digit",
  month: "2-digit",
  year: "numeric",
});

type State =
  | { kind: "loading" }
  | { kind: "error" }
  | { kind: "loaded"; items: ReceivedReview[]; page: ReceivedReviewsPage };

/**
 * "Avaliações recebidas" em `/perfil` (spec 0021): média, total e a lista paginada
 * (nota, comentário privado, partida e data). Nunca mostra quem avaliou.
 */
export function ReceivedReviews() {
  const [state, setState] = useState<State>({ kind: "loading" });
  const [loadingMore, setLoadingMore] = useState(false);

  useEffect(() => {
    let active = true;
    void (async () => {
      const result = await fetchReceivedReviews(1);
      if (!active) {
        return;
      }
      if (result === null || result === "unauthorized") {
        setState({ kind: "error" });
        return;
      }
      setState({ kind: "loaded", items: result.items, page: result });
    })();
    return () => {
      active = false;
    };
  }, []);

  const loadMore = useCallback(async () => {
    if (state.kind !== "loaded") {
      return;
    }
    setLoadingMore(true);
    const result = await fetchReceivedReviews(state.page.page + 1);
    setLoadingMore(false);
    if (result === null || result === "unauthorized") {
      return;
    }
    setState({
      kind: "loaded",
      items: [...state.items, ...result.items],
      page: result,
    });
  }, [state]);

  return (
    <section
      data-testid="received-reviews"
      className="flex w-full flex-col gap-4"
    >
      <SectionTitle>Avaliações recebidas</SectionTitle>

      {state.kind === "loading" && (
        <p className="text-sm text-muted-foreground">Carregando…</p>
      )}
      {state.kind === "error" && (
        <p
          role="status"
          data-testid="received-reviews-error"
          className="text-sm text-muted-foreground"
        >
          Não foi possível carregar as avaliações agora.
        </p>
      )}

      {state.kind === "loaded" && state.page.totalCount === 0 && (
        <p
          data-testid="received-reviews-empty"
          className="text-sm text-muted-foreground"
        >
          Sem avaliações ainda.
        </p>
      )}

      {state.kind === "loaded" && state.page.totalCount > 0 && (
        <>
          <p
            data-testid="received-reviews-average"
            className="flex items-baseline gap-2 text-sm text-muted-foreground"
          >
            Média{" "}
            <strong className="score text-[40px] leading-none text-foreground">
              {formatRating(state.page.average ?? 0)}
            </strong>{" "}
            · {state.page.totalCount}{" "}
            {state.page.totalCount === 1 ? "avaliação" : "avaliações"}
          </p>
          <ul className="flex flex-col gap-3">
            {state.items.map((item, index) => (
              <li
                key={`${item.createdAt}-${index}`}
                data-testid="received-review"
                className="flex flex-col gap-1 rounded-xl border border-border bg-card p-4"
              >
                <p className="text-sm font-semibold">
                  <span
                    aria-label={`${item.rating} de 5`}
                    className="text-warning"
                  >
                    {"★".repeat(item.rating)}
                    {"☆".repeat(5 - item.rating)}
                  </span>{" "}
                  · {item.matchName}
                </p>
                {item.comment && <p className="text-sm">{item.comment}</p>}
                <p className="text-xs text-muted-foreground">
                  {dateFormatter.format(new Date(item.createdAt))}
                </p>
              </li>
            ))}
          </ul>
          {state.page.hasNextPage && (
            <div>
              <Button
                type="button"
                variant="outline"
                onClick={loadMore}
                disabled={loadingMore}
                data-testid="received-reviews-more"
              >
                {loadingMore ? "Carregando…" : "Ver mais"}
              </Button>
            </div>
          )}
        </>
      )}
    </section>
  );
}
