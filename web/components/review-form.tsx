"use client";

import {
  useCallback,
  useEffect,
  useId,
  useRef,
  useState,
  type FormEvent,
  type KeyboardEvent,
} from "react";
import { Button } from "@/components/ui/button";
import { SectionTitle, Surface } from "@/components/ui/page";
import {
  MAX_COMMENT_LENGTH,
  fetchMyReview,
  submitReview,
  type MyReview,
  type MyReviewState,
} from "@/lib/reviews";

const STAR_LABELS = ["Ruim", "Fraca", "Regular", "Boa", "Ótima"];

const dateFormatter = new Intl.DateTimeFormat("pt-BR", {
  day: "2-digit",
  month: "2-digit",
});

type Props = {
  matchId: string;
  occurrenceId: string;
  onUnauthorized: () => void;
};

type LoadState =
  | { kind: "loading" }
  | { kind: "error" }
  | { kind: "ready"; state: MyReviewState };

/**
 * Avaliação do organizador na tela de detalhes (spec 0021): nota de 1 a 5 em um
 * radiogroup acessível (setas do teclado) e comentário opcional de até 500
 * caracteres. Depois de enviada, dá para editar por 7 dias; passado o prazo fica
 * só leitura. Não promete anonimato: o organizador lê o comentário, sem o seu nome.
 */
export function ReviewForm({
  matchId,
  occurrenceId,
  onUnauthorized: onUnauthorizedProp,
}: Props) {
  // O pai recria o callback a cada render; a ref evita refazer a consulta por isso.
  const unauthorizedRef = useRef(onUnauthorizedProp);
  useEffect(() => {
    unauthorizedRef.current = onUnauthorizedProp;
  });
  const onUnauthorized = useCallback(() => unauthorizedRef.current(), []);
  const [load, setLoad] = useState<LoadState>({ kind: "loading" });
  const [rating, setRating] = useState(0);
  const [comment, setComment] = useState("");
  const [busy, setBusy] = useState(false);
  const [feedback, setFeedback] = useState<{
    tone: "ok" | "error";
    message: string;
  } | null>(null);
  const [editing, setEditing] = useState(false);
  const groupId = useId();

  useEffect(() => {
    let active = true;
    void (async () => {
      const result = await fetchMyReview(matchId, occurrenceId);
      if (!active) {
        return;
      }
      if (result === "unauthorized") {
        onUnauthorized();
        return;
      }
      if (result === null) {
        setLoad({ kind: "error" });
        return;
      }
      setLoad({ kind: "ready", state: result });
      if (result.review) {
        setRating(result.review.rating);
        setComment(result.review.comment ?? "");
      }
    })();
    return () => {
      active = false;
    };
  }, [matchId, occurrenceId, onUnauthorized]);

  const handleSubmit = useCallback(
    async (event: FormEvent) => {
      event.preventDefault();
      if (rating < 1 || busy) {
        return;
      }
      setBusy(true);
      setFeedback(null);
      const result = await submitReview(matchId, occurrenceId, rating, comment);
      setBusy(false);
      if (result.kind === "unauthorized") {
        onUnauthorized();
        return;
      }
      if (result.kind === "error") {
        setFeedback({ tone: "error", message: result.message });
        return;
      }
      setLoad({
        kind: "ready",
        state: { canReview: true, reason: null, review: result.review },
      });
      setEditing(false);
      setFeedback({
        tone: "ok",
        message:
          result.kind === "created"
            ? "Avaliação enviada. Obrigado!"
            : "Avaliação atualizada.",
      });
    },
    [busy, comment, matchId, occurrenceId, onUnauthorized, rating],
  );

  const handleKeyDown = (event: KeyboardEvent<HTMLButtonElement>) => {
    if (event.key === "ArrowRight" || event.key === "ArrowUp") {
      event.preventDefault();
      setRating((current) => Math.min(5, current + 1));
    } else if (event.key === "ArrowLeft" || event.key === "ArrowDown") {
      event.preventDefault();
      setRating((current) => Math.max(1, current - 1));
    }
  };

  if (load.kind === "loading") {
    return null;
  }
  if (load.kind === "error") {
    return (
      <p
        role="status"
        data-testid="review-load-error"
        className="rounded-xl border border-border bg-card px-4 py-3 text-sm text-muted-foreground"
      >
        Não foi possível carregar a sua avaliação agora.
      </p>
    );
  }

  const { state } = load;
  const review: MyReview | null = state.review;

  // Sem direito de avaliar e sem avaliação feita: nada a mostrar.
  if (!state.canReview && !review) {
    return null;
  }

  const readOnly = review !== null && (!review.canEdit || !editing);
  if (review !== null && readOnly) {
    return (
      <Surface data-testid="review-section" className="gap-3">
        <SectionTitle className="text-[22px]">Sua avaliação</SectionTitle>
        <p data-testid="review-summary" className="text-[15px]">
          Você deu <strong>{review.rating} de 5</strong>
          {review.comment ? ` — “${review.comment}”` : ""}
        </p>
        {feedback && (
          <p
            role="status"
            data-testid="review-feedback"
            className="text-sm font-semibold text-primary"
          >
            {feedback.message}
          </p>
        )}
        {review.canEdit ? (
          <div className="flex flex-col items-start gap-2">
            <Button
              type="button"
              variant="outline"
              size="sm"
              data-testid="review-edit"
              onClick={() => setEditing(true)}
            >
              Editar avaliação
            </Button>
            <p className="text-xs text-muted-foreground">
              Você pode alterar até{" "}
              {dateFormatter.format(new Date(review.canEditUntil))}.
            </p>
          </div>
        ) : (
          <p
            className="text-xs text-muted-foreground"
            data-testid="review-closed"
          >
            O prazo para alterar esta avaliação já acabou.
          </p>
        )}
      </Surface>
    );
  }

  return (
    <Surface data-testid="review-section" className="gap-3">
      <SectionTitle className="text-[22px]">Avalie o organizador</SectionTitle>
      <form onSubmit={handleSubmit} className="flex flex-col gap-3" noValidate>
        <div
          role="radiogroup"
          aria-labelledby={`${groupId}-label`}
          data-testid="review-stars"
          className="flex items-center"
        >
          <span id={`${groupId}-label`} className="sr-only">
            Nota de 1 a 5
          </span>
          {[1, 2, 3, 4, 5].map((value) => (
            <button
              key={value}
              type="button"
              role="radio"
              aria-checked={rating === value}
              aria-label={`${value} de 5 — ${STAR_LABELS[value - 1]}`}
              tabIndex={
                rating === value || (rating === 0 && value === 1) ? 0 : -1
              }
              data-testid={`review-star-${value}`}
              onClick={() => setRating(value)}
              onKeyDown={handleKeyDown}
              className={`flex size-11 items-center justify-center rounded-full text-3xl leading-none outline-none focus-visible:ring-3 focus-visible:ring-ring/50 ${
                value <= rating ? "text-primary" : "text-muted-foreground"
              }`}
            >
              {value <= rating ? "★" : "☆"}
            </button>
          ))}
        </div>

        <div className="flex flex-col gap-2">
          <label
            htmlFor={`${groupId}-comment`}
            className="text-sm font-semibold"
          >
            Comentário (opcional)
          </label>
          <textarea
            id={`${groupId}-comment`}
            data-testid="review-comment"
            value={comment}
            maxLength={MAX_COMMENT_LENGTH}
            rows={3}
            onChange={(event) => setComment(event.target.value)}
            className="min-h-24 w-full rounded-xl border border-border bg-surface px-4 py-3 text-base text-foreground outline-none hover:border-muted-foreground/50 focus-visible:border-ring focus-visible:bg-background focus-visible:ring-3 focus-visible:ring-ring/40"
          />
          <p className="text-xs text-muted-foreground">
            <span data-testid="review-counter">
              {comment.length}/{MAX_COMMENT_LENGTH}
            </span>{" "}
            · O organizador lê o comentário, sem o seu nome. A nota entra na
            média pública.
          </p>
        </div>

        {feedback && (
          <p
            role={feedback.tone === "error" ? "alert" : "status"}
            data-testid="review-feedback"
            className={`text-sm font-semibold ${
              feedback.tone === "error" ? "text-danger" : "text-primary"
            }`}
          >
            {feedback.message}
          </p>
        )}

        <div>
          <Button
            type="submit"
            disabled={
              rating < 1 ||
              busy ||
              (review !== null &&
                rating === review.rating &&
                comment === (review.comment ?? ""))
            }
            data-testid="review-submit"
          >
            {busy
              ? "Enviando…"
              : review
                ? "Salvar alterações"
                : "Enviar avaliação"}
          </Button>
        </div>
      </form>
    </Surface>
  );
}
