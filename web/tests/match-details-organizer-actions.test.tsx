import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { installDuplicateKeyGuard } from "./support/duplicate-key-guard";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MatchDetailsView } from "@/app/matches/[id]/match-details-view";
import { clearSearchLocation } from "@/lib/search-location";

/**
 * Tester, spec 0014 Fatia 3b (`.plans/0014-match-occurrence-independent-editing-plan.md`,
 * A10 e UI §7.4): tela de detalhes com a barra do organizador, faixa de data
 * cancelada, `isClosed` por ocorrência cancelada ("Data cancelada") e o
 * fluxo de cancelamento ponta a ponta na tela (recarga mantendo a data,
 * partida cancelada, 409 que recarrega). Fetch roteado por URL (com query).
 */

const USER_ID = "11111111-2222-3333-4444-555555555555";
const EMAIL = "maria@example.com";
const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCC_1 = "aaaaaaaa-0000-0000-0000-000000000001";
const OCC_2 = "aaaaaaaa-0000-0000-0000-000000000002";
const OCC_3 = "aaaaaaaa-0000-0000-0000-000000000003";
const DETAILS_PATH = `/api/v1/matches/${MATCH_ID}`;
const PINNED_NOW = new Date("2026-12-07T15:00:00Z");

const replaceMock = vi.fn();
const pushMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: pushMock }),
  useSearchParams: () => new URLSearchParams(),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => currentAuth,
}));

type AuthValue =
  | {
      status: "authenticated";
      user: { id: string; email: string };
      logout: () => void;
    }
  | { status: "anonymous"; user: null; logout: () => void };

let currentAuth: AuthValue;

/** Estado da partida no teste: datas, o que já foi cancelado e minha reserva. */
let dates: { id: string; startsAt: string; availableSlots: number }[] = [];
let cancelledIds = new Set<string>();
let isOrganizer = true;
let myReservationOn: string | null = null;
let matchGone = false;
/** Respostas do cancelamento (POST …/cancel e …/series/cancel). */
let cancelResponder: (url: URL) => Response = () =>
  jsonResponse(200, { matchStatus: "Active" });

function freshDates() {
  return [
    { id: OCC_1, startsAt: "2026-12-20T22:00:00+00:00", availableSlots: 8 },
    { id: OCC_2, startsAt: "2026-12-27T22:00:00+00:00", availableSlots: 5 },
    { id: OCC_3, startsAt: "2027-01-03T22:00:00+00:00", availableSlots: 6 },
  ];
}

function detailsFor(requested: string | null) {
  const occurrenceId = requested ?? dates[0].id;
  const option = dates.find((d) => d.id === occurrenceId) ?? dates[0];
  const mine = myReservationOn === occurrenceId;
  return {
    matchId: MATCH_ID,
    occurrenceId: option.id,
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
    startsAt: option.startsAt,
    endsAt: "2026-12-20T23:30:00+00:00",
    totalCapacity: 10,
    minimumPlayers: 5,
    availableSlots: cancelledIds.has(option.id) ? 0 : option.availableSlots,
    confirmedCount: 2,
    myReservationStatus: mine ? "Confirmed" : null,
    myReservationId: mine ? "res-mine" : null,
    isOrganizer,
    myLastOutcome: null,
    address: null,
    organizerDisplayName: "Rafael M.",
    neighborhood: "Centro",
    city: "São Paulo",
    state: "SP",
    distanceKm: null,
    coverImageUrl: "/brand/match-cover-fallback.svg",
    occurrenceCount: dates.length,
    occurrenceStatus: cancelledIds.has(option.id) ? "Cancelled" : "Active",
    occurrences: dates.map((d) => ({
      occurrenceId: d.id,
      startsAt: d.startsAt,
      status: cancelledIds.has(d.id) ? "Cancelled" : "Active",
      availableSlots: cancelledIds.has(d.id) ? 0 : d.availableSlots,
    })),
  };
}

function jsonResponse(status: number, body: unknown) {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

const calls: { method: string; url: string }[] = [];
let fetchMock: ReturnType<typeof vi.fn>;

function installRouter() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const target = new URL(String(url), "http://localhost");
    calls.push({ method, url: String(url) });

    if (method === "GET" && target.pathname === DETAILS_PATH) {
      if (matchGone) {
        return Promise.resolve(jsonResponse(410, undefined));
      }
      return Promise.resolve(
        jsonResponse(200, detailsFor(target.searchParams.get("occurrenceId"))),
      );
    }
    if (method === "GET" && target.pathname.endsWith("/reservations")) {
      return Promise.resolve(
        jsonResponse(200, { items: [], page: 1, hasNextPage: false }),
      );
    }
    if (method === "POST" && target.pathname.endsWith("/series/cancel")) {
      return Promise.resolve().then(() => cancelResponder(target));
    }
    if (
      method === "POST" &&
      /\/occurrences\/[^/]+\/cancel$/.test(target.pathname)
    ) {
      return Promise.resolve().then(() => cancelResponder(target));
    }
    return Promise.reject(new Error(`fetch não mapeado: ${method} ${url}`));
  });
}

function detailsCalls() {
  return calls.filter(
    (call) => call.method === "GET" && call.url.startsWith(DETAILS_PATH),
  );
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
  currentAuth = {
    status: "authenticated",
    user: { id: USER_ID, email: EMAIL },
    logout: vi.fn(),
  };
  dates = freshDates();
  cancelledIds = new Set();
  isOrganizer = true;
  myReservationOn = null;
  matchGone = false;
  cancelResponder = () => jsonResponse(200, { matchStatus: "Active" });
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

describe("barra do organizador na tela de detalhes", () => {
  it("participante comum não vê a barra de ações do organizador", async () => {
    isOrganizer = false;
    await renderView(OCC_2);

    expect(screen.queryByTestId("organizer-actions")).toBeNull();
    expect(screen.queryByTestId("organizer-edit-link")).toBeNull();
    expect(screen.queryByTestId("organizer-cancel-button")).toBeNull();
  });

  it("organizador vê 'Editar' apontando para a data atual e 'Cancelar'", async () => {
    await renderView(OCC_2);

    expect(screen.getByTestId("organizer-actions")).toBeInTheDocument();
    expect(screen.getByTestId("organizer-edit-link")).toHaveAttribute(
      "href",
      `/matches/${MATCH_ID}/editar?occurrenceId=${OCC_2}`,
    );
    expect(screen.getByTestId("organizer-cancel-button")).toBeInTheDocument();
  });

  it("partida de uma data só: barra com 'Cancelar partida' sem escolha de abrangência", async () => {
    dates = [dates[0]];
    await renderView();

    fireEvent.click(screen.getByTestId("organizer-cancel-button"));

    expect(screen.queryByTestId("organizer-cancel-scope-series")).toBeNull();
    expect(screen.getByTestId("organizer-cancel-confirm")).toHaveTextContent(
      "Cancelar partida",
    );
  });

  it("data cancelada esconde 'Editar' e 'Cancelar' e mostra a faixa", async () => {
    cancelledIds.add(OCC_2);
    await renderView(OCC_2);

    expect(screen.queryByTestId("organizer-actions")).toBeNull();
    expect(screen.queryByTestId("organizer-edit-link")).toBeNull();
    expect(screen.queryByTestId("organizer-cancel-button")).toBeNull();

    const notice = screen.getByTestId("match-details-occurrence-cancelled");
    expect(notice).toHaveTextContent("Esta data foi cancelada.");
    expect(notice).toHaveTextContent(
      "As outras datas da partida seguem de pé.",
    );
  });

  it("faixa de data cancelada em partida de uma data não cita outras datas", async () => {
    dates = [dates[0]];
    cancelledIds.add(OCC_1);
    await renderView();

    const notice = screen.getByTestId("match-details-occurrence-cancelled");
    expect(notice).toHaveTextContent("Esta data foi cancelada.");
    expect(notice).not.toHaveTextContent("outras datas");
  });
});

describe("data cancelada conta como encerrada para participantes (A10)", () => {
  it("botão de reservar mostra 'Data cancelada' e fica desabilitado", async () => {
    isOrganizer = false;
    cancelledIds.add(OCC_2);
    await renderView(OCC_2);

    const reserve = screen.getByTestId("match-details-reserve");
    expect(reserve).toHaveTextContent("Data cancelada");
    expect(reserve).toBeDisabled();
    expect(screen.queryByText("Quero jogar")).toBeNull();
  });

  it("minha vaga em data cancelada não tem 'cancelar minha vaga'", async () => {
    isOrganizer = false;
    cancelledIds.add(OCC_2);
    myReservationOn = OCC_2;
    await renderView(OCC_2);

    expect(screen.queryByTestId("match-details-cancel-reservation")).toBeNull();
    // A10 (plano 0014): data cancelada tem prioridade sobre "Vaga confirmada"
    // no rótulo do botão; o banner de reserva continua mostrando a vaga.
    expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
      "Data cancelada",
    );
    expect(screen.getByTestId("match-details-reserve")).toBeDisabled();
    expect(
      screen.getByTestId("match-details-confirmed-banner"),
    ).toBeInTheDocument();
  });

  it("organizador em data cancelada com vaga própria: 'Data cancelada' desabilitado e banner de vaga continua", async () => {
    isOrganizer = true;
    cancelledIds.add(OCC_2);
    myReservationOn = OCC_2;
    await renderView(OCC_2);

    const reserve = screen.getByTestId("match-details-reserve");
    expect(reserve).toHaveTextContent("Data cancelada");
    expect(reserve).toBeDisabled();
    expect(reserve).not.toHaveTextContent("Vaga confirmada");
    expect(
      screen.getByTestId("match-details-confirmed-banner"),
    ).toBeInTheDocument();
    expect(
      screen.getByTestId("match-details-occurrence-cancelled"),
    ).toBeInTheDocument();
  });

  it("data futura ativa continua reservável (controle)", async () => {
    isOrganizer = false;
    await renderView(OCC_3);

    expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
      "Quero jogar",
    );
    expect(screen.getByTestId("match-details-reserve")).toBeEnabled();
    expect(
      screen.queryByTestId("match-details-occurrence-cancelled"),
    ).toBeNull();
  });

  it("painel do organizador recebe a data cancelada como encerrada (sem ações)", async () => {
    cancelledIds.add(OCC_2);
    await renderView(OCC_2);

    expect(
      screen.getByTestId("match-details-organizer-panel"),
    ).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Aprovar pedido/ })).toBeNull();
  });
});

describe("fluxo de cancelamento na tela", () => {
  it("'Só esta data': cancela a data, recarrega mantendo a data e mostra a faixa", async () => {
    cancelResponder = (url) => {
      cancelledIds.add(OCC_2);
      expect(url.pathname).toBe(`${DETAILS_PATH}/occurrences/${OCC_2}/cancel`);
      return jsonResponse(200, { matchStatus: "Active" });
    };
    await renderView(OCC_2);

    fireEvent.click(screen.getByTestId("organizer-cancel-button"));
    fireEvent.click(screen.getByTestId("organizer-cancel-confirm"));

    expect(
      await screen.findByTestId("match-details-occurrence-cancelled"),
    ).toBeInTheDocument();
    expect(screen.queryByTestId("organizer-actions")).toBeNull();

    const last = detailsCalls().at(-1);
    expect(last?.url).toContain(`occurrenceId=${OCC_2}`);
    // As outras datas seguem ativas e reserváveis.
    expect(screen.queryByTestId("match-details-cancelled")).toBeNull();
  });

  it("'Toda a série' com série ainda ativa: recarrega mantendo a data atual", async () => {
    cancelResponder = (url) => {
      if (url.searchParams.get("dryRun") === "true") {
        return jsonResponse(200, { cancelled: [{}] });
      }
      // Só a data atual (que já começou) fica de fora: a série segue ativa.
      cancelledIds.add(OCC_3);
      return jsonResponse(200, { matchStatus: "Active" });
    };
    await renderView(OCC_3);

    fireEvent.click(screen.getByTestId("organizer-cancel-button"));
    fireEvent.click(screen.getByTestId("organizer-cancel-scope-series"));
    await screen.findByTestId("organizer-cancel-summary");
    fireEvent.click(screen.getByTestId("organizer-cancel-confirm"));

    await waitFor(() =>
      expect(
        screen.getByTestId("match-details-occurrence-cancelled"),
      ).toBeInTheDocument(),
    );
    const last = detailsCalls().at(-1);
    expect(last?.url).toContain(`occurrenceId=${OCC_3}`);
    expect(screen.queryByTestId("match-details-cancelled")).toBeNull();
  });

  it("'Toda a série' que cancela tudo mostra 'Esta partida foi cancelada'", async () => {
    cancelResponder = (url) => {
      if (url.searchParams.get("dryRun") === "true") {
        return jsonResponse(200, { cancelled: [{}, {}, {}] });
      }
      cancelledIds = new Set(dates.map((d) => d.id));
      return jsonResponse(200, { matchStatus: "Cancelled" });
    };
    await renderView(OCC_1);

    fireEvent.click(screen.getByTestId("organizer-cancel-button"));
    fireEvent.click(screen.getByTestId("organizer-cancel-scope-series"));
    await screen.findByTestId("organizer-cancel-summary");
    fireEvent.click(screen.getByTestId("organizer-cancel-confirm"));

    const cancelled = await screen.findByTestId("match-details-cancelled");
    expect(cancelled).toHaveTextContent("Esta partida foi cancelada");
    expect(screen.queryByTestId("organizer-actions")).toBeNull();
  });

  it("partida de uma data cancelada (matchStatus Cancelled) mostra a tela de partida cancelada", async () => {
    dates = [dates[0]];
    cancelResponder = () => {
      matchGone = true;
      return jsonResponse(200, { matchStatus: "Cancelled" });
    };
    await renderView();

    fireEvent.click(screen.getByTestId("organizer-cancel-button"));
    fireEvent.click(screen.getByTestId("organizer-cancel-confirm"));

    expect(
      await screen.findByTestId("match-details-cancelled"),
    ).toBeInTheDocument();
  });

  it("409 no cancelamento recarrega a tela (onStale) e mostra o erro", async () => {
    cancelResponder = () =>
      jsonResponse(409, {
        type: "https://fecha11.app/errors/occurrence-cancelled",
        title: "occurrence-cancelled",
        status: 409,
      });
    await renderView(OCC_2);
    const before = detailsCalls().length;

    fireEvent.click(screen.getByTestId("organizer-cancel-button"));
    fireEvent.click(screen.getByTestId("organizer-cancel-confirm"));

    expect(
      await screen.findByTestId("organizer-cancel-error"),
    ).toHaveTextContent("Essa partida mudou enquanto você decidia");
    await waitFor(() => expect(detailsCalls().length).toBeGreaterThan(before));
    expect(detailsCalls().at(-1)?.url).toContain(`occurrenceId=${OCC_2}`);
  });

  it("'Editar' da barra leva à tela de edição preservando a data", async () => {
    await renderView(OCC_2);
    expect(screen.getByTestId("organizer-edit-link")).toHaveAttribute(
      "href",
      `/matches/${MATCH_ID}/editar?occurrenceId=${OCC_2}`,
    );
  });
});
