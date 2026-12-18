import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { MatchDetailsView } from "@/app/matches/[id]/match-details-view";
import { clearSearchLocation } from "@/lib/search-location";
import { routeApiFetch } from "./support/notification-bell";

/**
 * Tester, Fatia 7 (R9, R18): detalhe da partida com o link curto. Com
 * `shareCode`, o ícone de compartilhar abre o painel; só o organizador vê
 * "Gerar novo link". Sem `shareCode` (resposta antiga), mantém o
 * compartilhamento anterior pelo link do detalhe. Escondido em data cancelada.
 */

const USER_ID = "11111111-2222-3333-4444-555555555555";
const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCC_1 = "aaaaaaaa-0000-0000-0000-000000000001";
const OCC_2 = "aaaaaaaa-0000-0000-0000-000000000002";
const DETAILS_PATH = `/api/v1/matches/${MATCH_ID}`;
const ORIGIN = window.location.origin;

const replaceMock = vi.fn();
const pushMock = vi.fn();
const apiFetchMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: pushMock }),
  useSearchParams: () => new URLSearchParams(),
}));

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => routeApiFetch(apiFetchMock, args),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => ({
    status: "authenticated",
    user: { id: USER_ID, email: "maria@example.com" },
    logout: vi.fn(),
  }),
}));

let isOrganizer = true;
let withShareCode = true;
let cancelledOcc1 = false;

function detailsBody(requested: string | null) {
  const occurrenceId = requested ?? OCC_1;
  const cancelled = occurrenceId === OCC_1 && cancelledOcc1;
  return {
    matchId: MATCH_ID,
    occurrenceId,
    name: "Pelada da Quarta",
    description: null,
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    minAge: null,
    maxAge: null,
    isFree: false,
    pricePerParticipant: 20,
    approvalMode: "Automatic",
    additionalInstructions: null,
    startsAt: "2026-12-20T22:00:00+00:00",
    endsAt: "2026-12-20T23:30:00+00:00",
    totalCapacity: 10,
    minimumPlayers: 5,
    availableSlots: 6,
    confirmedCount: 4,
    myReservationStatus: null,
    myReservationId: null,
    isOrganizer,
    myLastOutcome: null,
    address: null,
    organizerDisplayName: "Rafael M.",
    neighborhood: "Pinheiros",
    city: "São Paulo",
    state: "SP",
    distanceKm: null,
    coverImageUrl: "/brand/match-cover-fallback.svg",
    occurrenceCount: 2,
    occurrenceStatus: cancelled ? "Cancelled" : "Active",
    shareCode: withShareCode ? "abcdefgh" : undefined,
    occurrences: [
      {
        occurrenceId: OCC_1,
        startsAt: "2026-12-20T22:00:00+00:00",
        status: cancelledOcc1 ? "Cancelled" : "Active",
        availableSlots: 6,
      },
      {
        occurrenceId: OCC_2,
        startsAt: "2026-12-27T22:00:00+00:00",
        status: "Active",
        availableSlots: 5,
      },
    ],
  };
}

function jsonResponse(status: number, body: unknown) {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function installRouter() {
  apiFetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const target = new URL(String(url), "http://localhost");
    if (method === "GET" && target.pathname === DETAILS_PATH) {
      return Promise.resolve(
        jsonResponse(200, detailsBody(target.searchParams.get("occurrenceId"))),
      );
    }
    if (method === "GET" && target.pathname.endsWith("/reservations")) {
      return Promise.resolve(
        jsonResponse(200, { items: [], page: 1, hasNextPage: false }),
      );
    }
    return Promise.reject(new Error(`fetch não mapeado: ${method} ${url}`));
  });
}

async function renderView() {
  render(<MatchDetailsView matchId={MATCH_ID} />);
  await screen.findByTestId("match-details-name");
}

beforeEach(() => {
  replaceMock.mockReset();
  pushMock.mockReset();
  apiFetchMock.mockReset();
  isOrganizer = true;
  withShareCode = true;
  cancelledOcc1 = false;
  clearSearchLocation();
  installRouter();
});

afterEach(() => {
  vi.unstubAllGlobals();
  clearSearchLocation();
});

describe("detalhe da partida com link curto (spec 0038, R9, R18)", () => {
  it("com shareCode, o ícone de compartilhar abre o painel com o link curto", async () => {
    await renderView();
    expect(screen.queryByTestId("share-panel")).toBeNull();

    fireEvent.click(screen.getByTestId("match-details-share"));

    await screen.findByTestId("share-panel");
    expect(screen.getByTestId("share-panel-url")).toHaveValue(
      `${ORIGIN}/p/abcdefgh?occurrenceId=${OCC_1}`,
    );
  });

  it("organizador vê 'Gerar novo link' no painel", async () => {
    await renderView();
    fireEvent.click(screen.getByTestId("match-details-share"));

    const panel = await screen.findByTestId("share-panel");
    expect(
      within(panel).getByTestId("share-panel-regenerate"),
    ).toBeInTheDocument();
  });

  it("participante não vê 'Gerar novo link' no painel", async () => {
    isOrganizer = false;
    await renderView();
    fireEvent.click(screen.getByTestId("match-details-share"));

    const panel = await screen.findByTestId("share-panel");
    expect(within(panel).queryByTestId("share-panel-regenerate")).toBeNull();
    expect(screen.getByTestId("share-panel-url")).toHaveValue(
      `${ORIGIN}/p/abcdefgh?occurrenceId=${OCC_1}`,
    );
  });

  it("sem shareCode, mantém o compartilhamento antigo pelo link do detalhe", async () => {
    withShareCode = false;
    const writeText = vi.fn().mockResolvedValue(undefined);
    vi.stubGlobal("navigator", {
      ...navigator,
      clipboard: { writeText },
      share: undefined,
    });
    await renderView();

    fireEvent.click(screen.getByTestId("match-details-share"));

    await waitFor(() =>
      expect(
        screen.getByTestId("match-details-share-feedback"),
      ).toHaveTextContent("Link copiado"),
    );
    expect(screen.queryByTestId("share-panel")).toBeNull();
    const copied = String(writeText.mock.calls[0]?.[0]);
    expect(copied).toContain(`/matches/${MATCH_ID}`);
    expect(copied).not.toContain("/p/");
  });

  it("data cancelada esconde o ícone de compartilhar", async () => {
    cancelledOcc1 = true;
    await renderView();
    expect(screen.queryByTestId("match-details-share")).toBeNull();
  });
});
