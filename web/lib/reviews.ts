import { readErrorCode } from "@/lib/api-error";
import { apiFetch } from "@/lib/session";

/**
 * Avaliação do organizador (spec 0021). Contrato do back:
 * `POST/GET .../matches/{id}/occurrences/{occurrenceId}/reviews[/mine]` e
 * `GET /api/v1/me/reviews/received`. O comentário é privado: só o organizador
 * avaliado (sem o autor) e o próprio autor o leem; a nota entra na média pública.
 */

export const MAX_COMMENT_LENGTH = 500;

export type OrganizerRating = { average: number; count: number };

export type MyReview = {
  rating: number;
  comment: string | null;
  createdAt: string;
  canEditUntil: string;
  canEdit: boolean;
};

export type MyReviewState = {
  canReview: boolean;
  reason: string | null;
  review: MyReview | null;
};

export type ReceivedReview = {
  rating: number;
  comment: string | null;
  createdAt: string;
  matchName: string;
  occurrenceStartsAt: string | null;
};

export type ReceivedReviewsPage = {
  items: ReceivedReview[];
  page: number;
  pageSize: number;
  totalCount: number;
  average: number | null;
  hasNextPage: boolean;
};

export type SubmitReviewResult =
  | { kind: "created" | "updated"; review: MyReview }
  | { kind: "unauthorized" }
  | { kind: "error"; message: string };

const reviewsPath = (matchId: string, occurrenceId: string) =>
  `/api/v1/matches/${matchId}/occurrences/${occurrenceId}/reviews`;

const ERROR_MESSAGES: Record<string, string> = {
  "invalid-review":
    "Escolha uma nota de 1 a 5 e um comentário de até 500 caracteres.",
  "review-own-match": "Você não pode avaliar a sua própria partida.",
  "review-not-participant": "Só quem jogou a partida pode avaliar.",
  "review-occurrence-cancelled":
    "Esta data foi cancelada e não pode ser avaliada.",
  "review-occurrence-not-ended": "A avaliação abre quando a partida terminar.",
  "review-edit-window-closed":
    "O prazo de 7 dias para alterar a avaliação acabou.",
  "rate-limited": "Muitas tentativas. Aguarde um instante e tente de novo.",
};

export const GENERIC_REVIEW_ERROR =
  "Não foi possível enviar a avaliação agora. Tente de novo em instantes.";

/** Média com vírgula e 1 casa, ex.: `4,3`. */
export function formatRating(average: number): string {
  return average.toFixed(1).replace(".", ",");
}

/** Texto curto para cards e detalhes, ex.: `4,3 (12 avaliações)`. */
export function formatRatingSummary(rating: OrganizerRating): string {
  const noun = rating.count === 1 ? "avaliação" : "avaliações";
  return `${formatRating(rating.average)} (${rating.count} ${noun})`;
}

/** O formulário só aparece para quem jogou, depois do término e sem ser o organizador (A11). */
export function isReviewable(input: {
  endsAt: string;
  myReservationStatus: string | null;
  isOrganizer: boolean;
  occurrenceStatus: string;
  now?: number;
}): boolean {
  return (
    !input.isOrganizer &&
    input.myReservationStatus === "Confirmed" &&
    input.occurrenceStatus !== "Cancelled" &&
    new Date(input.endsAt).getTime() <= (input.now ?? Date.now())
  );
}

export async function fetchMyReview(
  matchId: string,
  occurrenceId: string,
): Promise<MyReviewState | "unauthorized" | null> {
  try {
    const response = await apiFetch(
      `${reviewsPath(matchId, occurrenceId)}/mine`,
    );
    if (response.status === 401) {
      return "unauthorized";
    }
    if (!response.ok) {
      return null;
    }
    return (await response.json()) as MyReviewState;
  } catch {
    return null;
  }
}

export async function submitReview(
  matchId: string,
  occurrenceId: string,
  rating: number,
  comment: string,
): Promise<SubmitReviewResult> {
  try {
    const response = await apiFetch(reviewsPath(matchId, occurrenceId), {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        rating,
        comment: comment.trim() === "" ? null : comment,
      }),
    });
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (response.status === 201 || response.status === 200) {
      const body = (await response.json()) as {
        rating: number;
        comment: string | null;
        createdAt: string;
        canEditUntil: string;
      };
      return {
        kind: response.status === 201 ? "created" : "updated",
        review: { ...body, canEdit: true },
      };
    }
    if (response.status === 429) {
      return { kind: "error", message: ERROR_MESSAGES["rate-limited"] };
    }
    const code = await readErrorCode(response);
    return {
      kind: "error",
      message: (code && ERROR_MESSAGES[code]) || GENERIC_REVIEW_ERROR,
    };
  } catch {
    return { kind: "error", message: GENERIC_REVIEW_ERROR };
  }
}

export async function fetchReceivedReviews(
  page: number,
): Promise<ReceivedReviewsPage | "unauthorized" | null> {
  try {
    const response = await apiFetch(
      `/api/v1/me/reviews/received?page=${page}&pageSize=10`,
    );
    if (response.status === 401) {
      return "unauthorized";
    }
    if (!response.ok) {
      return null;
    }
    return (await response.json()) as ReceivedReviewsPage;
  } catch {
    return null;
  }
}
