import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { installDuplicateKeyGuard } from "./support/duplicate-key-guard";
import { render, screen, waitFor } from "@testing-library/react";
import { MatchDetailsView } from "@/app/matches/[id]/match-details-view";

/**
 * Tester, Fatia 3 da spec 0012 (`.plans/0012-my-matches-plan.md`, I8): efeito
 * do hash `#pedidos` em `/matches/[id]`. Com `#pedidos`, organizador, detalhes
 * carregados: rola até o painel uma vez e move o foco para o título dele.
 * Sem hash, ou para não organizador, nada acontece.
 */

const USER_ID = "11111111-2222-3333-4444-555555555555";
const EMAIL = "maria@example.com";
const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCCURRENCE_ID = "aaaaaaaa-0000-0000-0000-000000000001";
const DETAILS_PATH = `/api/v1/matches/${MATCH_ID}`;
const LIST_PATH = `${DETAILS_PATH}/occurrences/${OCCURRENCE_ID}/reservations`;
const FUTURE_STARTS = "2026-12-20T22:00:00+00:00";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  useSearchParams: () => new URLSearchParams(),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => ({
    status: "authenticated",
    user: { id: USER_ID, email: EMAIL },
    logout: vi.fn(),
  }),
}));

function jsonResponse(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function detailsBody(isOrganizer: boolean) {
  return {
    matchId: MATCH_ID,
    occurrenceId: OCCURRENCE_ID,
    name: "Pelada da Quarta",
    description: null,
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    minAge: null,
    maxAge: null,
    isFree: false,
    pricePerParticipant: 20,
    approvalMode: "Manual",
    additionalInstructions: null,
    startsAt: FUTURE_STARTS,
    endsAt: "2026-12-20T23:30:00+00:00",
    totalCapacity: 10,
    minimumPlayers: 5,
    availableSlots: 8,
    confirmedCount: 2,
    myReservationStatus: null,
    myReservationId: null,
    isOrganizer,
    myLastOutcome: null,
    address: null,
    organizerDisplayName: "Rafael M.",
    neighborhood: "Centro",
    city: "São Paulo",
    state: "SP",
    distanceKm: null,
    coverImageUrl: "/brand/match-cover-fallback.svg",
  };
}

const listBody = {
  items: [],
  page: 1,
  pageSize: 20,
  hasNextPage: false,
};

let detailsCalls = 0;
let listCalls = 0;

function stubFetch(isOrganizer: boolean) {
  detailsCalls = 0;
  listCalls = 0;
  vi.stubGlobal(
    "fetch",
    vi.fn((url: string) => {
      const path = String(url).split("?")[0];
      if (path === DETAILS_PATH) {
        detailsCalls += 1;
        return Promise.resolve(jsonResponse(detailsBody(isOrganizer)));
      }
      if (path === LIST_PATH) {
        listCalls += 1;
        return Promise.resolve(jsonResponse(listBody));
      }
      return Promise.reject(new Error(`fetch não mapeado: ${url}`));
    }),
  );
}

function setHash(hash: string) {
  window.history.replaceState(null, "", `/matches/${MATCH_ID}${hash}`);
}

let scrollSpy: ReturnType<typeof vi.fn>;

beforeEach(() => {
  scrollSpy = vi.fn();
  Element.prototype.scrollIntoView =
    scrollSpy as unknown as Element["scrollIntoView"];
});

afterEach(() => {
  setHash("");
  vi.unstubAllGlobals();
});

installDuplicateKeyGuard();

describe("#pedidos em match-details", () => {
  it("organizador com #pedidos: rola ao painel uma vez e foca o título dele", async () => {
    setHash("#pedidos");
    stubFetch(true);
    render(<MatchDetailsView matchId={MATCH_ID} />);

    const title = await screen.findByText("Pedidos e jogadores");
    await waitFor(() => expect(scrollSpy).toHaveBeenCalledTimes(1));
    expect(document.getElementById("pedidos")).toBeInTheDocument();
    expect(document.getElementById("pedidos")).toContainElement(title);
    expect(title).toHaveAttribute("tabindex", "-1");
    expect(document.activeElement).toBe(title);
  });

  it("não rola de novo quando o componente re-renderiza", async () => {
    setHash("#pedidos");
    stubFetch(true);
    const { rerender } = render(<MatchDetailsView matchId={MATCH_ID} />);

    await screen.findByText("Pedidos e jogadores");
    await waitFor(() => expect(scrollSpy).toHaveBeenCalledTimes(1));
    rerender(<MatchDetailsView matchId={MATCH_ID} />);
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(scrollSpy).toHaveBeenCalledTimes(1);
  });

  it("sem hash não rola nem foca o painel", async () => {
    setHash("");
    stubFetch(true);
    render(<MatchDetailsView matchId={MATCH_ID} />);

    await screen.findByText("Pedidos e jogadores");
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(scrollSpy).not.toHaveBeenCalled();
    expect(document.activeElement).not.toBe(
      screen.getByText("Pedidos e jogadores"),
    );
  });

  it("não organizador com #pedidos não rola nem exibe o painel", async () => {
    setHash("#pedidos");
    stubFetch(false);
    render(<MatchDetailsView matchId={MATCH_ID} />);

    await screen.findByTestId("match-details-name");
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(scrollSpy).not.toHaveBeenCalled();
    expect(screen.queryByTestId("match-details-organizer-panel")).toBeNull();
    expect(listCalls).toBe(0);
    expect(detailsCalls).toBeGreaterThan(0);
  });
});
