import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, render, screen, waitFor, within } from "@testing-library/react";
import { MatchDetailsView } from "@/app/matches/[id]/match-details-view";
import { ConversationsView } from "@/app/mensagens/conversations-view";
import { ConversationView } from "@/app/mensagens/[id]/conversation-view";
import { clearSearchLocation } from "@/lib/search-location";

/**
 * Spec 0034, R10: o rosto aparece nos pedidos do organizador, nas conversas e
 * na escalação do detalhe; sem foto, iniciais/ícone genéricos.
 */

const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCC_ID = "aaaaaaaa-0000-0000-0000-000000000001";
const CONV_ID = "bbbbbbbb-0000-0000-0000-000000000001";
const PHOTO_1 = "https://cdn.example.com/avatars/aaa111.jpg";
const PHOTO_2 = "https://cdn.example.com/avatars/bbb222.jpg";

const { apiFetch, router } = vi.hoisted(() => ({
  apiFetch: vi.fn(),
  router: { push: vi.fn(), replace: vi.fn() },
}));
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetch(...args),
}));
vi.mock("next/navigation", () => ({
  useRouter: () => router,
  useParams: () => ({ id: CONV_ID }),
  useSearchParams: () => new URLSearchParams(),
}));
vi.mock("@/lib/auth-context", () => ({
  useAuth: () => ({
    status: "authenticated",
    user: { id: "u1", email: "a@example.com" },
    logout: vi.fn(),
  }),
}));

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

function details(overrides: Record<string, unknown> = {}) {
  return {
    matchId: MATCH_ID,
    occurrenceId: OCC_ID,
    name: "Pelada da Quarta",
    description: null,
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    minAge: null,
    maxAge: null,
    isFree: true,
    pricePerParticipant: null,
    approvalMode: "Automatic",
    additionalInstructions: null,
    startsAt: "2099-12-20T22:00:00+00:00",
    endsAt: "2099-12-20T23:30:00+00:00",
    totalCapacity: 10,
    minimumPlayers: 5,
    availableSlots: 6,
    confirmedCount: 4,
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
    occurrenceStatus: "Active",
    occurrenceCount: 1,
    occurrences: [],
    confirmedParticipants: [],
    ...overrides,
  };
}

function routeDetails(body: Record<string, unknown>, list?: unknown[]) {
  apiFetch.mockReset();
  apiFetch.mockImplementation((url: string) => {
    const [path] = String(url).split("?");
    if (path === `/api/v1/matches/${MATCH_ID}`) {
      return Promise.resolve(json(200, body));
    }
    if (list && path.endsWith("/reservations")) {
      return Promise.resolve(
        json(200, { items: list, page: 1, pageSize: 20, hasNextPage: false }),
      );
    }
    return Promise.resolve(json(404, {}));
  });
}

/** `<img alt="">` é decorativa (role presentation): busca direta pela tag. */
function imgsIn(el: HTMLElement) {
  return Array.from(el.querySelectorAll("img"));
}

beforeEach(() => {
  clearSearchLocation();
});
afterEach(() => {
  vi.restoreAllMocks();
});

describe("escalação do detalhe com fotos", () => {
  it("confirmados com foto mostram <img> sem nome; demais ocupadas ficam genéricas", async () => {
    routeDetails(
      details({
        confirmedParticipants: [
          { photoUrl: PHOTO_1, isMe: false },
          { photoUrl: PHOTO_2, isMe: false },
        ],
      }),
    );
    render(<MatchDetailsView matchId={MATCH_ID} />);
    await screen.findByTestId("match-details-name");

    const slots = screen.getAllByTestId("match-details-filled-slot");
    expect(slots).toHaveLength(4);
    const photos = screen.getAllByTestId("match-details-slot-photo");
    expect(photos.map((p) => p.getAttribute("src"))).toEqual([
      PHOTO_1,
      PHOTO_2,
    ]);
    photos.forEach((p) => {
      expect(p).toHaveAttribute("alt", "");
      expect(p).toHaveAttribute("referrerpolicy", "no-referrer");
    });
    expect(screen.getAllByTestId("match-details-empty-slot")).toHaveLength(6);
    expect(
      screen.getByTestId("match-details-confirmed-count"),
    ).toHaveTextContent("4 de 10 confirmados");
  });

  it("isMe sem foto usa o ícone de destaque; sem isMe nenhuma vaga é destacada", async () => {
    routeDetails(
      details({
        myReservationStatus: "Confirmed",
        myReservationId: "r1",
        confirmedParticipants: [{ photoUrl: null, isMe: true }],
      }),
    );
    render(<MatchDetailsView matchId={MATCH_ID} />);
    await screen.findByTestId("match-details-name");

    const slots = screen.getAllByTestId("match-details-filled-slot");
    expect(slots[0].className).toContain("bg-primary");
    expect(slots.slice(1).some((s) => s.className.includes("bg-primary"))).toBe(
      false,
    );
    expect(
      screen.queryByTestId("match-details-slot-photo"),
    ).not.toBeInTheDocument();
  });

  it("sem confirmedParticipants (ausente) continua com vagas genéricas pela contagem", async () => {
    const body: Record<string, unknown> = details();
    delete body.confirmedParticipants;
    routeDetails(body);
    render(<MatchDetailsView matchId={MATCH_ID} />);
    await screen.findByTestId("match-details-name");
    expect(screen.getAllByTestId("match-details-filled-slot")).toHaveLength(4);
    expect(
      screen.queryByTestId("match-details-slot-photo"),
    ).not.toBeInTheDocument();
  });
});

describe("painel de pedidos do organizador com fotos", () => {
  it("mostra a foto do solicitante e iniciais para quem não tem foto", async () => {
    routeDetails(details({ isOrganizer: true }), [
      {
        reservationId: "r1",
        displayName: "Ana Lima",
        status: "Pending",
        createdAt: "2026-12-06T10:00:00+00:00",
        isOrganizer: false,
        photoUrl: PHOTO_1,
      },
      {
        reservationId: "r2",
        displayName: "Bruno Dias",
        status: "Pending",
        createdAt: "2026-12-06T11:00:00+00:00",
        isOrganizer: false,
        photoUrl: null,
      },
    ]);
    render(<MatchDetailsView matchId={MATCH_ID} />);
    const first = await screen.findByTestId("reservation-item-r1");
    const second = await screen.findByTestId("reservation-item-r2");
    await waitFor(() =>
      expect(imgsIn(first)[0]).toHaveAttribute("src", PHOTO_1),
    );
    expect(imgsIn(second)).toHaveLength(0);
    expect(within(second).getByText("BD")).toBeInTheDocument();
  });
});

describe("mensagens com fotos", () => {
  it("lista de conversas: foto do outro lado ou iniciais", async () => {
    apiFetch.mockImplementation(() =>
      Promise.resolve(
        json(200, {
          items: [
            {
              id: CONV_ID,
              counterpartName: "Rafa Melo",
              counterpartPhotoUrl: PHOTO_1,
              lastMessageAt: "2026-12-12T20:00:00+00:00",
              preview: "Bora?",
              unread: false,
              blockedByMe: false,
            },
            {
              id: "c2",
              counterpartName: "Caio Neves",
              counterpartPhotoUrl: null,
              lastMessageAt: "2026-12-12T19:00:00+00:00",
              preview: "Oi",
              unread: false,
              blockedByMe: false,
            },
          ],
        }),
      ),
    );
    render(<ConversationsView />);
    const first = await screen.findByTestId(`conversation-${CONV_ID}`);
    expect(imgsIn(first)[0]).toHaveAttribute("src", PHOTO_1);
    const second = screen.getByTestId("conversation-c2");
    expect(imgsIn(second)).toHaveLength(0);
    expect(within(second).getByText("CN")).toBeInTheDocument();
  });

  it("tela da conversa: foto no cabeçalho; null cai nas iniciais", async () => {
    vi.useFakeTimers();
    const page = (photo: string | null) => ({
      counterpartName: "Rafa Melo",
      counterpartPhotoUrl: photo,
      blockedByMe: false,
      canWrite: true,
      hasMore: false,
      items: [],
    });
    apiFetch.mockImplementation(() =>
      Promise.resolve(json(200, page(PHOTO_2))),
    );
    const { unmount } = render(<ConversationView />);
    await act(async () => {
      await vi.advanceTimersByTimeAsync(0);
    });
    expect(document.querySelector("img")).toHaveAttribute("src", PHOTO_2);
    unmount();

    apiFetch.mockImplementation(() => Promise.resolve(json(200, page(null))));
    render(<ConversationView />);
    await act(async () => {
      await vi.advanceTimersByTimeAsync(0);
    });
    expect(document.querySelector("img")).toBeNull();
    expect(screen.getByText("RM")).toBeInTheDocument();
    vi.useRealTimers();
  });
});
