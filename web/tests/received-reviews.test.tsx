import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/react";
import { ReceivedReviews } from "@/components/received-reviews";
import { MatchCard, type MatchListItem } from "@/components/match-card";

const apiFetch = vi.fn();
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetch(...args),
}));

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

const page = (overrides: Record<string, unknown>) => ({
  items: [],
  page: 1,
  pageSize: 10,
  totalCount: 0,
  average: null,
  hasNextPage: false,
  ...overrides,
});

describe("ReceivedReviews (spec 0021)", () => {
  beforeEach(() => apiFetch.mockReset());

  it("estado vazio", async () => {
    apiFetch.mockResolvedValueOnce(json(200, page({})));
    render(<ReceivedReviews />);
    expect(
      (await screen.findByTestId("received-reviews-empty")).textContent,
    ).toBe("Sem avaliações ainda.");
  });

  it("lista nota, comentário e partida sem autor, e carrega mais", async () => {
    apiFetch
      .mockResolvedValueOnce(
        json(
          200,
          page({
            items: [
              {
                rating: 5,
                comment: "ótimo jogo",
                createdAt: "2026-01-02T12:00:00Z",
                matchName: "Racha de quinta",
                occurrenceStartsAt: null,
              },
            ],
            totalCount: 2,
            average: 4.5,
            hasNextPage: true,
          }),
        ),
      )
      .mockResolvedValueOnce(
        json(
          200,
          page({
            page: 2,
            items: [
              {
                rating: 4,
                comment: null,
                createdAt: "2026-01-01T12:00:00Z",
                matchName: "Society",
                occurrenceStartsAt: null,
              },
            ],
            totalCount: 2,
            average: 4.5,
          }),
        ),
      );
    render(<ReceivedReviews />);

    expect(
      (await screen.findByTestId("received-reviews-average")).textContent,
    ).toContain("4,5");
    expect(screen.getAllByTestId("received-review")).toHaveLength(1);
    expect(screen.getByText("ótimo jogo")).toBeTruthy();

    fireEvent.click(screen.getByTestId("received-reviews-more"));
    expect(await screen.findByText(/Society/)).toBeTruthy();
    expect(screen.getAllByTestId("received-review")).toHaveLength(2);
    expect(screen.queryByTestId("received-reviews-more")).toBeNull();
  });

  it("falha ao carregar mostra aviso", async () => {
    apiFetch.mockResolvedValueOnce(new Response(null, { status: 500 }));
    render(<ReceivedReviews />);
    expect(await screen.findByTestId("received-reviews-error")).toBeTruthy();
  });
});

describe("MatchCard — nota do organizador", () => {
  const item: MatchListItem = {
    matchId: "m",
    occurrenceId: "o",
    name: "Racha",
    sportCategoryId: "Society",
    competitionLevelId: "Rachao",
    startsAt: "2030-01-01T20:00:00Z",
    endsAt: "2030-01-01T22:00:00Z",
    isFree: true,
    pricePerParticipant: null,
    totalCapacity: 10,
    availableSlots: 4,
    coverImageUrl: "/x.png",
    distanceKm: null,
    latitude: 0,
    longitude: 0,
  };

  it("mostra a média quando existe e omite quando não há avaliações", () => {
    const { rerender } = render(
      <MatchCard
        item={{ ...item, organizerRating: { average: 4.3, count: 12 } }}
      />,
    );
    expect(screen.getByTestId("match-card-rating").textContent).toContain(
      "4,3 (12 avaliações)",
    );
    rerender(<MatchCard item={{ ...item, organizerRating: null }} />);
    expect(screen.queryByTestId("match-card-rating")).toBeNull();
    rerender(<MatchCard item={item} />);
    expect(screen.queryByTestId("match-card-rating")).toBeNull();
  });
});
