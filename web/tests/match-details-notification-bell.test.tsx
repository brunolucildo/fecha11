import { afterEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import { MatchDetailsView } from "@/app/matches/[id]/match-details-view";

/**
 * Spec 0018 (Fatia 4): na capa de `/matches/[id]`, o sino fica agrupado com o
 * botão "Compartilhar" (mesmo grupo `absolute right-4 top-4`), e só aparece
 * para usuário autenticado. Os testids existentes são preservados.
 */

const USER_ID = "11111111-2222-3333-4444-555555555555";
const EMAIL = "maria@example.com";
const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCCURRENCE_ID = "aaaaaaaa-0000-0000-0000-000000000001";
const DETAILS_PATH = `/api/v1/matches/${MATCH_ID}`;
const UNREAD_PATH = "/api/v1/me/notifications/unread-count";

type AuthValue =
  | { status: "anonymous"; user: null; logout: () => void }
  | {
      status: "authenticated";
      user: { id: string; email: string };
      logout: () => void;
    };

let currentAuth: AuthValue;

const replaceMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: vi.fn() }),
  useSearchParams: () => new URLSearchParams(),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => currentAuth,
}));

function jsonResponse(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function detailsBody() {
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
    startsAt: "2026-12-20T22:00:00+00:00",
    endsAt: "2026-12-20T23:30:00+00:00",
    totalCapacity: 10,
    minimumPlayers: 5,
    availableSlots: 8,
    confirmedCount: 2,
    myReservationStatus: null,
    myReservationId: null,
    isOrganizer: false,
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

function stubFetch() {
  vi.stubGlobal(
    "fetch",
    vi.fn((url: string) => {
      const path = String(url).split("?")[0];
      if (path === DETAILS_PATH) {
        return Promise.resolve(jsonResponse(detailsBody()));
      }
      if (path === UNREAD_PATH) {
        return Promise.resolve(jsonResponse({ unreadCount: 2 }));
      }
      return Promise.reject(new Error(`fetch não mapeado: ${url}`));
    }),
  );
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("/matches/[id]: sino de notificações na capa", () => {
  it("autenticado: sino e 'Compartilhar' ficam no mesmo grupo, com testids preservados", async () => {
    currentAuth = {
      status: "authenticated",
      user: { id: USER_ID, email: EMAIL },
      logout: vi.fn(),
    };
    stubFetch();

    render(<MatchDetailsView matchId={MATCH_ID} />);

    const bell = await screen.findByTestId("notification-bell");
    const share = await screen.findByTestId("match-details-share");

    expect(share).toHaveAttribute("aria-label", "Compartilhar partida");
    expect(bell.parentElement).toBe(share.parentElement);
    expect(bell.parentElement).toHaveClass("absolute", "right-4", "top-4");
    expect(
      await screen.findByTestId("notification-bell-count"),
    ).toHaveTextContent("2");
    expect(
      screen.getByRole("button", { name: "Notificações, 2 não lidas" }),
    ).toBeInTheDocument();
  });

  it("anônimo: sem sino e sem consulta ao unread-count (a tela vai ao login)", async () => {
    currentAuth = { status: "anonymous", user: null, logout: vi.fn() };
    stubFetch();

    render(<MatchDetailsView matchId={MATCH_ID} />);

    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(
        `/login?redirect=${encodeURIComponent(`/matches/${MATCH_ID}`)}`,
      ),
    );
    expect(screen.queryByTestId("notification-bell")).not.toBeInTheDocument();
    expect(
      (globalThis.fetch as unknown as ReturnType<typeof vi.fn>).mock.calls.some(
        ([url]) => String(url) === UNREAD_PATH,
      ),
    ).toBe(false);
  });
});
