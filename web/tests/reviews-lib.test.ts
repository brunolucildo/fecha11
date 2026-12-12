import { beforeEach, describe, expect, it, vi } from "vitest";

const apiFetch = vi.fn();
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetch(...args),
}));

import {
  fetchMyReview,
  fetchReceivedReviews,
  formatRating,
  formatRatingSummary,
  isReviewable,
  submitReview,
} from "@/lib/reviews";

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

describe("reviews lib (spec 0021)", () => {
  beforeEach(() => apiFetch.mockReset());

  it("formata a média com vírgula e o plural", () => {
    expect(formatRating(4.3)).toBe("4,3");
    expect(formatRating(5)).toBe("5,0");
    expect(formatRatingSummary({ average: 4.3, count: 1 })).toBe(
      "4,3 (1 avaliação)",
    );
    expect(formatRatingSummary({ average: 4.3, count: 12 })).toBe(
      "4,3 (12 avaliações)",
    );
  });

  it("só libera o formulário a quem jogou, depois do término", () => {
    const base = {
      endsAt: "2026-01-01T10:00:00Z",
      myReservationStatus: "Confirmed",
      isOrganizer: false,
      occurrenceStatus: "Active",
      now: new Date("2026-01-01T10:00:00Z").getTime(),
    };
    expect(isReviewable(base)).toBe(true);
    expect(isReviewable({ ...base, now: base.now - 1000 })).toBe(false);
    expect(isReviewable({ ...base, isOrganizer: true })).toBe(false);
    expect(isReviewable({ ...base, myReservationStatus: "Pending" })).toBe(
      false,
    );
    expect(isReviewable({ ...base, myReservationStatus: null })).toBe(false);
    expect(isReviewable({ ...base, occurrenceStatus: "Cancelled" })).toBe(
      false,
    );
  });

  it("envia a nota e distingue criada de atualizada", async () => {
    const body = {
      rating: 4,
      comment: null,
      createdAt: "2026-01-01T00:00:00Z",
      canEditUntil: "2026-01-08T00:00:00Z",
    };
    apiFetch
      .mockResolvedValueOnce(json(201, body))
      .mockResolvedValueOnce(json(200, body));
    expect((await submitReview("m", "o", 4, "  ")).kind).toBe("created");
    expect((await submitReview("m", "o", 4, "ok")).kind).toBe("updated");
    const sent = JSON.parse(
      (apiFetch.mock.calls[0][1] as { body: string }).body,
    );
    expect(sent).toEqual({ rating: 4, comment: null });
    expect(apiFetch.mock.calls[0][0]).toBe(
      "/api/v1/matches/m/occurrences/o/reviews",
    );
  });

  it("traduz o código de erro em mensagem e trata 401 e 429", async () => {
    apiFetch.mockResolvedValueOnce(
      json(409, {
        type: "https://fecha11.app/errors/review-occurrence-not-ended",
      }),
    );
    const refused = await submitReview("m", "o", 5, "");
    expect(refused).toEqual({
      kind: "error",
      message: "A avaliação abre quando a partida terminar.",
    });

    apiFetch.mockResolvedValueOnce(new Response(null, { status: 429 }));
    expect((await submitReview("m", "o", 5, "")).kind).toBe("error");

    apiFetch.mockResolvedValueOnce(new Response(null, { status: 401 }));
    expect(await submitReview("m", "o", 5, "")).toEqual({
      kind: "unauthorized",
    });

    apiFetch.mockRejectedValueOnce(new Error("rede"));
    expect((await submitReview("m", "o", 5, "")).kind).toBe("error");
  });

  it("consulta a própria avaliação e as recebidas", async () => {
    apiFetch.mockResolvedValueOnce(
      json(200, { canReview: true, reason: null, review: null }),
    );
    expect(await fetchMyReview("m", "o")).toEqual({
      canReview: true,
      reason: null,
      review: null,
    });
    expect(apiFetch.mock.calls[0][0]).toBe(
      "/api/v1/matches/m/occurrences/o/reviews/mine",
    );

    apiFetch.mockResolvedValueOnce(new Response(null, { status: 401 }));
    expect(await fetchMyReview("m", "o")).toBe("unauthorized");
    apiFetch.mockResolvedValueOnce(new Response(null, { status: 500 }));
    expect(await fetchMyReview("m", "o")).toBeNull();

    apiFetch.mockResolvedValueOnce(
      json(200, {
        items: [],
        page: 2,
        pageSize: 10,
        totalCount: 0,
        average: null,
        hasNextPage: false,
      }),
    );
    await fetchReceivedReviews(2);
    expect(apiFetch.mock.calls[3][0]).toBe(
      "/api/v1/me/reviews/received?page=2&pageSize=10",
    );
  });
});
