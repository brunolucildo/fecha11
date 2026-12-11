import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { installDuplicateKeyGuard } from "./support/duplicate-key-guard";
import {
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { MatchDetailsView } from "@/app/matches/[id]/match-details-view";
import { clearSearchLocation } from "@/lib/search-location";

/**
 * Tester, Fatia 3 da spec 0013 (`.plans/0013-match-recurrence-creation-plan.md`,
 * A3 e A5): tela de detalhes por ocorrência. Seletor "Datas da partida" (só com
 * mais de uma data), links com `?occurrenceId=`, `aria-current`, rótulos
 * (N vagas / Time completo / Cancelada), e que toda carga (inicial, silenciosa
 * após reservar/cancelar) e todo redirect de login ou compartilhamento
 * preservam a ocorrência. Fetch roteado por URL completa (query incluída).
 */

const USER_ID = "11111111-2222-3333-4444-555555555555";
const EMAIL = "maria@example.com";
const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCC_1 = "aaaaaaaa-0000-0000-0000-000000000001";
const OCC_2 = "aaaaaaaa-0000-0000-0000-000000000002";
const OCC_3 = "aaaaaaaa-0000-0000-0000-000000000003";
const OCC_4 = "aaaaaaaa-0000-0000-0000-000000000004";
const DETAILS_PATH = `/api/v1/matches/${MATCH_ID}`;
const PINNED_NOW = new Date("2026-12-07T15:00:00Z");

const replaceMock = vi.fn();
const pushMock = vi.fn();
const shareMock = vi.fn();
const logoutMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: pushMock }),
  useSearchParams: () => new URLSearchParams(),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => currentAuth,
}));

vi.mock("@/lib/share", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@/lib/share")>()),
  shareMatch: (input: { name: string; url: string }) => shareMock(input),
}));

type AuthValue =
  | {
      status: "authenticated";
      user: { id: string; email: string };
      logout: () => void;
    }
  | { status: "anonymous"; user: null; logout: () => void };

let currentAuth: AuthValue;

const OCCURRENCES = [
  {
    occurrenceId: OCC_1,
    startsAt: "2026-12-20T22:00:00+00:00",
    status: "Active",
    availableSlots: 8,
  },
  {
    occurrenceId: OCC_2,
    startsAt: "2026-12-27T22:00:00+00:00",
    status: "Active",
    availableSlots: 5,
  },
  {
    occurrenceId: OCC_3,
    startsAt: "2027-01-03T22:00:00+00:00",
    status: "Active",
    availableSlots: 0,
  },
  {
    occurrenceId: OCC_4,
    startsAt: "2027-01-10T22:00:00+00:00",
    status: "Cancelled",
    availableSlots: 0,
  },
];

/** Estado de teste: partida com 4 datas, ou única; e qual data tem a minha reserva. */
let occurrenceList = OCCURRENCES;
let myReservationOn: string | null = null;

function detailsFor(requested: string | null) {
  const occurrenceId = requested ?? occurrenceList[0].occurrenceId;
  const option = occurrenceList.find((o) => o.occurrenceId === occurrenceId);
  const mine = myReservationOn === occurrenceId;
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
    startsAt: option?.startsAt ?? "2026-12-20T22:00:00+00:00",
    endsAt: "2026-12-20T23:30:00+00:00",
    totalCapacity: 10,
    minimumPlayers: 5,
    availableSlots: option?.availableSlots ?? 0,
    confirmedCount: 2,
    myReservationStatus: mine ? "Confirmed" : null,
    myReservationId: mine ? "res-mine" : null,
    isOrganizer: false,
    myLastOutcome: null,
    address: null,
    organizerDisplayName: "Rafael M.",
    neighborhood: "Centro",
    city: "São Paulo",
    state: "SP",
    distanceKm: null,
    coverImageUrl: "/brand/match-cover-fallback.svg",
    occurrenceCount: occurrenceList.length,
    occurrences: occurrenceList,
  };
}

function jsonResponse(status: number, body: unknown) {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

/** Todas as URLs chamadas, na ordem (inclui query). */
const calls: { method: string; url: string }[] = [];
let fetchMock: ReturnType<typeof vi.fn>;

/** Próxima resposta do POST de reserva (padrão: 201 Confirmed). */
let reserveResponse: () => Response = () =>
  jsonResponse(201, { status: "Confirmed" });

function installRouter() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const target = new URL(String(url), "http://localhost");
    calls.push({ method, url: String(url) });

    // apiFetch tenta renovar a sessão em 401; a renovação também falha.
    if (target.pathname === "/api/v1/auth/refresh") {
      return Promise.resolve(jsonResponse(401, undefined));
    }
    if (method === "GET" && target.pathname === DETAILS_PATH) {
      return Promise.resolve(
        jsonResponse(200, detailsFor(target.searchParams.get("occurrenceId"))),
      );
    }
    if (
      method === "POST" &&
      target.pathname === `${DETAILS_PATH}/occurrences/${OCC_1}/reservations`
    ) {
      return Promise.resolve().then(reserveResponse);
    }
    if (
      method === "POST" &&
      /\/occurrences\/[^/]+\/reservations\/[^/]+\/cancel$/.test(target.pathname)
    ) {
      return Promise.resolve(new Response(null, { status: 200 }));
    }
    if (
      method === "POST" &&
      /\/occurrences\/[^/]+\/reservations$/.test(target.pathname)
    ) {
      return Promise.resolve().then(reserveResponse);
    }
    return Promise.reject(new Error(`fetch não mapeado: ${method} ${url}`));
  });
}

function detailsCalls() {
  return calls.filter(
    (call) => call.method === "GET" && call.url.startsWith(DETAILS_PATH),
  );
}

function occurrenceOf(url: string): string | null {
  return new URL(url, "http://localhost").searchParams.get("occurrenceId");
}

async function renderView(occurrenceId?: string) {
  render(
    <MatchDetailsView
      matchId={MATCH_ID}
      {...(occurrenceId !== undefined && { occurrenceId })}
    />,
  );
  await screen.findByTestId("match-details-name");
}

beforeEach(() => {
  replaceMock.mockReset();
  pushMock.mockReset();
  shareMock.mockReset();
  logoutMock.mockReset();
  currentAuth = {
    status: "authenticated",
    user: { id: USER_ID, email: EMAIL },
    logout: logoutMock,
  };
  occurrenceList = OCCURRENCES;
  myReservationOn = null;
  reserveResponse = () => jsonResponse(201, { status: "Confirmed" });
  clearSearchLocation();
  calls.length = 0;
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(PINNED_NOW);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
  installRouter();
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
  clearSearchLocation();
});

installDuplicateKeyGuard();

describe("seletor 'Datas da partida' (spec 0013, Fatia 3)", () => {
  it("partida com uma única data não mostra o seletor", async () => {
    occurrenceList = [OCCURRENCES[0]];
    await renderView();

    expect(
      screen.queryByTestId("match-occurrence-picker"),
    ).not.toBeInTheDocument();
  });

  it("partida com várias datas lista todas, com link para ?occurrenceId= de cada uma", async () => {
    await renderView(OCC_1);

    expect(screen.getByTestId("match-occurrence-picker")).toBeInTheDocument();
    for (const occurrence of OCCURRENCES) {
      expect(
        screen.getByTestId(`match-occurrence-link-${occurrence.occurrenceId}`),
      ).toHaveAttribute(
        "href",
        `/matches/${MATCH_ID}?occurrenceId=${occurrence.occurrenceId}`,
      );
    }
  });

  it("marca a data atual com aria-current='date' e só ela", async () => {
    await renderView(OCC_2);

    expect(
      screen.getByTestId(`match-occurrence-link-${OCC_2}`),
    ).toHaveAttribute("aria-current", "date");
    expect(
      screen.getByTestId(`match-occurrence-link-${OCC_1}`),
    ).not.toHaveAttribute("aria-current");
    expect(
      screen.getByTestId(`match-occurrence-link-${OCC_3}`),
    ).not.toHaveAttribute("aria-current");
  });

  it("título do seletor é 'Datas da partida'", async () => {
    await renderView(OCC_1);

    expect(
      within(screen.getByTestId("match-occurrence-picker")).getByText(
        "Datas da partida",
      ),
    ).toBeInTheDocument();
  });

  it("singular: '1 vaga' (sem 's') e plural: 'N vagas'", async () => {
    occurrenceList = [OCCURRENCES[0], { ...OCCURRENCES[1], availableSlots: 1 }];
    await renderView(OCC_2);

    const singular = screen.getByTestId(`match-occurrence-link-${OCC_2}`);
    expect(singular.textContent).toMatch(/1 vaga$/);
    const plural = screen.getByTestId(`match-occurrence-link-${OCC_1}`);
    expect(plural.textContent).toMatch(/8 vagas$/);
  });

  it("rótulos: 'N vagas', 'Time completo' e 'Cancelada'", async () => {
    await renderView(OCC_1);

    expect(
      screen.getByTestId(`match-occurrence-link-${OCC_1}`),
    ).toHaveTextContent("8 vagas");
    expect(
      screen.getByTestId(`match-occurrence-link-${OCC_2}`),
    ).toHaveTextContent("5 vagas");
    expect(
      screen.getByTestId(`match-occurrence-link-${OCC_3}`),
    ).toHaveTextContent("Time completo");
    expect(
      screen.getByTestId(`match-occurrence-link-${OCC_4}`),
    ).toHaveTextContent("Cancelada");
  });
});

describe("ocorrência da URL em toda carga e ação (A3)", () => {
  it("carga inicial pede os detalhes com ?occurrenceId= da data escolhida", async () => {
    await renderView(OCC_2);

    expect(detailsCalls()).toHaveLength(1);
    expect(occurrenceOf(detailsCalls()[0].url)).toBe(OCC_2);
    expect(screen.getByTestId("match-details-slots")).toHaveTextContent(
      "5 vagas",
    );
  });

  it("sem occurrenceId na URL, a carga não envia o parâmetro (partida única inalterada)", async () => {
    occurrenceList = [OCCURRENCES[0]];
    await renderView();

    expect(detailsCalls()[0].url).toBe(DETAILS_PATH);
    expect(
      screen.queryByTestId("match-occurrence-picker"),
    ).not.toBeInTheDocument();
  });

  it("reservar: a recarga silenciosa mantém ?occurrenceId= da data reservada", async () => {
    await renderView(OCC_1);
    fireEvent.click(screen.getByTestId("match-details-reserve"));

    await waitFor(() =>
      expect(
        calls.some(
          (call) =>
            call.method === "POST" &&
            call.url === `${DETAILS_PATH}/occurrences/${OCC_1}/reservations`,
        ),
      ).toBe(true),
    );
    await waitFor(() =>
      expect(detailsCalls().length).toBeGreaterThanOrEqual(2),
    );
    const last = detailsCalls().at(-1)!;
    expect(occurrenceOf(last.url)).toBe(OCC_1);
  });

  it("cancelar a própria vaga: POST na ocorrência e recarga com ?occurrenceId=", async () => {
    myReservationOn = OCC_2;
    await renderView(OCC_2);

    fireEvent.click(screen.getByTestId("match-details-cancel-reservation"));
    fireEvent.click(
      await screen.findByTestId("match-details-cancel-reservation-confirm"),
    );

    await waitFor(() =>
      expect(
        calls.some(
          (call) =>
            call.method === "POST" &&
            call.url ===
              `${DETAILS_PATH}/occurrences/${OCC_2}/reservations/res-mine/cancel`,
        ),
      ).toBe(true),
    );
    await waitFor(() =>
      expect(detailsCalls().length).toBeGreaterThanOrEqual(2),
    );
    expect(occurrenceOf(detailsCalls().at(-1)!.url)).toBe(OCC_2);
  });

  it("compartilhar leva a URL com ?occurrenceId= da data exibida", async () => {
    shareMock.mockResolvedValue("shared");
    await renderView(OCC_2);

    fireEvent.click(screen.getByTestId("match-details-share"));

    await waitFor(() => expect(shareMock).toHaveBeenCalledTimes(1));
    expect(shareMock.mock.calls[0][0].url).toBe(
      `${window.location.origin}/matches/${MATCH_ID}?occurrenceId=${OCC_2}`,
    );
  });
});

describe("série aberta SEM ?occurrenceId: usa a data carregada depois da carga (A3)", () => {
  it("a carga inicial não envia o parâmetro, mas a recarga após reservar usa a data carregada", async () => {
    await renderView();

    expect(detailsCalls()[0].url).toBe(DETAILS_PATH);
    fireEvent.click(screen.getByTestId("match-details-reserve"));

    await waitFor(() =>
      expect(detailsCalls().length).toBeGreaterThanOrEqual(2),
    );
    expect(occurrenceOf(detailsCalls().at(-1)!.url)).toBe(OCC_1);
    expect(
      calls.some(
        (call) =>
          call.method === "POST" &&
          call.url === `${DETAILS_PATH}/occurrences/${OCC_1}/reservations`,
      ),
    ).toBe(true);
  });

  it("cancelar a própria vaga na data carregada: POST e recarga com ?occurrenceId= dela", async () => {
    myReservationOn = OCC_1;
    await renderView();

    fireEvent.click(screen.getByTestId("match-details-cancel-reservation"));
    fireEvent.click(
      await screen.findByTestId("match-details-cancel-reservation-confirm"),
    );

    await waitFor(() =>
      expect(
        calls.some(
          (call) =>
            call.method === "POST" &&
            call.url ===
              `${DETAILS_PATH}/occurrences/${OCC_1}/reservations/res-mine/cancel`,
        ),
      ).toBe(true),
    );
    await waitFor(() =>
      expect(detailsCalls().length).toBeGreaterThanOrEqual(2),
    );
    expect(occurrenceOf(detailsCalls().at(-1)!.url)).toBe(OCC_1);
  });

  it("compartilhar leva ?occurrenceId= da data carregada", async () => {
    shareMock.mockResolvedValue("shared");
    await renderView();

    fireEvent.click(screen.getByTestId("match-details-share"));

    await waitFor(() => expect(shareMock).toHaveBeenCalledTimes(1));
    expect(shareMock.mock.calls[0][0].url).toBe(
      `${window.location.origin}/matches/${MATCH_ID}?occurrenceId=${OCC_1}`,
    );
  });

  it("401 ao reservar: o redirect para /login leva ?occurrenceId= da data carregada", async () => {
    reserveResponse = () => jsonResponse(401, undefined);
    await renderView();

    fireEvent.click(screen.getByTestId("match-details-reserve"));

    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(
        `/login?redirect=${encodeURIComponent(`/matches/${MATCH_ID}?occurrenceId=${OCC_1}`)}`,
      ),
    );
  });
});

describe("partida de uma data só: nada de ?occurrenceId= nas recargas, compartilhar e redirects", () => {
  it("reservar, recarregar e compartilhar não acrescentam o parâmetro", async () => {
    shareMock.mockResolvedValue("shared");
    occurrenceList = [OCCURRENCES[0]];
    await renderView();

    fireEvent.click(screen.getByTestId("match-details-reserve"));
    await waitFor(() =>
      expect(detailsCalls().length).toBeGreaterThanOrEqual(2),
    );
    expect(detailsCalls().at(-1)!.url).toBe(DETAILS_PATH);

    fireEvent.click(screen.getByTestId("match-details-share"));
    await waitFor(() => expect(shareMock).toHaveBeenCalledTimes(1));
    expect(shareMock.mock.calls[0][0].url).toBe(
      `${window.location.origin}/matches/${MATCH_ID}`,
    );
  });

  it("401 ao reservar: o redirect não leva parâmetro", async () => {
    reserveResponse = () => jsonResponse(401, undefined);
    occurrenceList = [OCCURRENCES[0]];
    await renderView();

    fireEvent.click(screen.getByTestId("match-details-reserve"));

    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(
        `/login?redirect=${encodeURIComponent(`/matches/${MATCH_ID}`)}`,
      ),
    );
  });
});

describe("redirects de login preservam ?occurrenceId= (A3)", () => {
  it("visitante anônimo: redirect para /login com a ocorrência e sem chamar a API", async () => {
    currentAuth = { status: "anonymous", user: null, logout: logoutMock };
    render(<MatchDetailsView matchId={MATCH_ID} occurrenceId={OCC_2} />);

    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(
        `/login?redirect=${encodeURIComponent(`/matches/${MATCH_ID}?occurrenceId=${OCC_2}`)}`,
      ),
    );
    expect(detailsCalls()).toHaveLength(0);
  });

  it("401 ao reservar: volta ao login com a ocorrência da tela", async () => {
    reserveResponse = () => jsonResponse(401, undefined);
    await renderView(OCC_1);

    fireEvent.click(screen.getByTestId("match-details-reserve"));

    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(
        `/login?redirect=${encodeURIComponent(`/matches/${MATCH_ID}?occurrenceId=${OCC_1}`)}`,
      ),
    );
  });
});
