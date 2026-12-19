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
 * Tester, spec 0017 Fatia 2 (`.plans/0017-match-waitlist-plan.md`, A12 e
 * "Respostas do responsável"), nível de componente: tela de detalhes com a
 * lista de espera. Cobre: botão "Entrar na lista de espera" em partida lotada
 * (automática e manual), banner e saída com confirmação inline, erros do POST
 * de entrada e de saída, estados obsoletos (recarga), duplo clique, e os
 * avisos de data encerrada/cancelada.
 *
 * Fetch roteado por chave (método + caminho), com fila de respostas por chave
 * (a última se repete), como `match-details-reservation-review.test.tsx`.
 */

const USER_ID = "11111111-2222-3333-4444-555555555555";
const EMAIL = "maria@example.com";
const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCCURRENCE_ID = "aaaaaaaa-0000-0000-0000-000000000001";
const DETAILS_PATH = `/api/v1/matches/${MATCH_ID}`;
const OCC_PATH = `${DETAILS_PATH}/occurrences/${OCCURRENCE_ID}`;
const RESERVE_PATH = `${OCC_PATH}/reservations`;
const JOIN_PATH = `${RESERVE_PATH}/waitlist`;
const MY_RES = "eeee0005-0000-0000-0000-000000000005";
const PINNED_NOW = new Date("2026-12-07T15:00:00Z");
const FUTURE_STARTS = "2026-12-20T22:00:00+00:00";
const PAST_STARTS = "2026-12-06T22:00:00+00:00";
const LOGIN_RETURN_PAGE = `/matches/${MATCH_ID}`;

const replaceMock = vi.fn();
const pushMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: pushMock }),
  useSearchParams: () => new URLSearchParams(),
}));

type AuthValue =
  | {
      status: "authenticated";
      user: { id: string; email: string };
      logout: () => void;
    }
  | { status: "anonymous"; user: null; logout: () => void };

const logoutMock = vi.fn();

let currentAuth: AuthValue = {
  status: "authenticated",
  user: { id: USER_ID, email: EMAIL },
  logout: logoutMock,
};

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => currentAuth,
}));

function jsonResponse(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

/** Detalhes de partida automática lotada (padrão do teste), sem reserva. */
function detailsBody(overrides: Partial<Record<string, unknown>> = {}) {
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
    approvalMode: "Automatic",
    additionalInstructions: null,
    startsAt: FUTURE_STARTS,
    endsAt: "2026-12-20T23:30:00+00:00",
    totalCapacity: 10,
    minimumPlayers: 5,
    availableSlots: 0,
    confirmedCount: 10,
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
    ...overrides,
  };
}

// ---------------------------------------------------------------------------
// Roteamento do fetch por chave.
// ---------------------------------------------------------------------------

type Factory = () => Response | Promise<Response>;

const queues = new Map<string, Factory[]>();
const calls: string[] = [];
let fetchMock: ReturnType<typeof vi.fn>;

/** Define as respostas de uma chave (uma por chamada; a última se repete). */
function reply(key: string, ...factories: Factory[]) {
  queues.set(key, factories);
}

function keyOf(url: string, init?: RequestInit): string {
  const method = init?.method ?? "GET";
  const [path] = url.split("?");
  if (method === "GET" && path === DETAILS_PATH) {
    return "GET details";
  }
  if (method === "POST" && path === JOIN_PATH) {
    return "POST join";
  }
  if (method === "POST" && path === RESERVE_PATH) {
    return "POST reserve";
  }
  const leave = /\/reservations\/waitlist\/([^/]+)\/leave$/.exec(path);
  if (method === "POST" && leave) {
    return `POST leave:${leave[1]}`;
  }
  return `${method} ${path}`;
}

function keyCount(key: string): number {
  return calls.filter((call) => call === key).length;
}

function installRouter() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const key = keyOf(String(url), init);
    calls.push(key);
    const queue = queues.get(key);
    if (queue === undefined || queue.length === 0) {
      return Promise.reject(new Error(`fetch não mapeado: ${key}`));
    }
    const factory = queue.length > 1 ? queue.shift()! : queue[0];
    return Promise.resolve().then(factory);
  });
}

// Fábricas de resposta (cada uma cria um Response novo a cada chamada).
const details =
  (overrides: Partial<Record<string, unknown>> = {}): Factory =>
  () =>
    jsonResponse(detailsBody(overrides));

const ok: Factory = () => new Response(null, { status: 200 });

const created =
  (body: unknown = { reservationId: MY_RES, status: "Waitlisted" }): Factory =>
  () =>
    jsonResponse(body, 201);

const fail =
  (code: string, status: number): Factory =>
  () =>
    jsonResponse(
      { type: `https://fecha11.app/errors/${code}`, title: code, status },
      status,
    );

const networkError: Factory = () => {
  throw new TypeError("network down");
};

/** Espera o POST ser chamado e segura a resposta até `release()`. */
function holdUntilReleased(): {
  factory: Factory;
  release: () => void;
} {
  let release: () => void = () => {};
  const gate = new Promise<void>((resolve) => {
    release = resolve;
  });
  return {
    factory: () =>
      gate.then(() =>
        jsonResponse({ reservationId: MY_RES, status: "Waitlisted" }, 201),
      ),
    release,
  };
}

async function renderView(occurrenceId: string | null = null) {
  render(<MatchDetailsView matchId={MATCH_ID} occurrenceId={occurrenceId} />);
  await screen.findByTestId("match-details-name");
}

function feedbackArea() {
  return screen.getByTestId("match-details-reserve-feedback");
}

function joinButton() {
  return screen.getByTestId("match-details-join-waitlist");
}

installDuplicateKeyGuard();

beforeEach(() => {
  replaceMock.mockReset();
  pushMock.mockReset();
  logoutMock.mockReset();
  currentAuth = {
    status: "authenticated",
    user: { id: USER_ID, email: EMAIL },
    logout: logoutMock,
  };
  clearSearchLocation();
  queues.clear();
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

// ---------------------------------------------------------------------------
// Estados de partida lotada (sem reserva)
// ---------------------------------------------------------------------------

describe("lista de espera: botões em partida lotada", () => {
  it('lotada automática: "Time completo" desabilitado e "Entrar na lista de espera" habilitado', async () => {
    reply("GET details", details({ approvalMode: "Automatic" }));

    await renderView();

    const reserve = screen.getByTestId("match-details-reserve");
    expect(reserve).toHaveTextContent("Time completo");
    expect(reserve).toBeDisabled();
    expect(joinButton()).toHaveTextContent("Entrar na lista de espera");
    expect(joinButton()).toBeEnabled();
  });

  it('lotada manual: mostra só a lista de espera (sem "Quero jogar" nem "Time completo")', async () => {
    reply("GET details", details({ approvalMode: "Manual" }));

    await renderView();

    expect(screen.queryByTestId("match-details-reserve")).toBeNull();
    expect(screen.queryByText("Quero jogar")).toBeNull();
    expect(screen.queryByText("Time completo")).toBeNull();
    expect(joinButton()).toBeEnabled();
  });

  it("com vaga livre não mostra a lista de espera", async () => {
    reply("GET details", details({ availableSlots: 4, confirmedCount: 6 }));

    await renderView();

    expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
      "Quero jogar",
    );
    expect(screen.queryByTestId("match-details-join-waitlist")).toBeNull();
  });

  it("partida encerrada não oferece a lista de espera", async () => {
    reply("GET details", details({ startsAt: PAST_STARTS }));

    await renderView();

    expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
      "Partida encerrada",
    );
    expect(screen.queryByTestId("match-details-join-waitlist")).toBeNull();
  });

  it("data cancelada não oferece a lista de espera", async () => {
    reply("GET details", details({ occurrenceStatus: "Cancelled" }));

    await renderView();

    expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
      "Data cancelada",
    );
    expect(screen.queryByTestId("match-details-join-waitlist")).toBeNull();
  });
});

// ---------------------------------------------------------------------------
// Entrar na lista de espera (POST …/reservations/waitlist)
// ---------------------------------------------------------------------------

describe("entrar na lista de espera", () => {
  it("201: chama o POST, recarrega e mostra o banner da fila", async () => {
    reply(
      "GET details",
      details(),
      details({ myReservationStatus: "Waitlisted", myReservationId: MY_RES }),
    );
    reply("POST join", created());

    await renderView();
    fireEvent.click(joinButton());

    expect(
      await screen.findByTestId("match-details-waitlist-banner"),
    ).toHaveTextContent("Você está na lista de espera");
    expect(keyCount("POST join")).toBe(1);
    await waitFor(() => expect(keyCount("GET details")).toBe(2));
    expect(screen.queryByTestId("match-details-join-waitlist")).toBeNull();
    expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
      "Na lista de espera",
    );
    expect(screen.getByTestId("match-details-reserve")).toBeDisabled();
  });

  it("duplo clique gera um único POST", async () => {
    const hold = holdUntilReleased();
    reply(
      "GET details",
      details(),
      details({ myReservationStatus: "Waitlisted", myReservationId: MY_RES }),
    );
    reply("POST join", hold.factory);

    await renderView();
    const button = joinButton();
    fireEvent.click(button);
    fireEvent.click(button);

    await waitFor(() => expect(keyCount("POST join")).toBe(1));
    expect(screen.getByText("Entrando…")).toBeInTheDocument();
    hold.release();
    await waitFor(() => expect(keyCount("POST join")).toBe(1));
    await waitFor(() => expect(keyCount("GET details")).toBe(2));
  });

  it("already-waitlisted: só recarrega e mostra o banner, sem mensagem de erro", async () => {
    reply(
      "GET details",
      details(),
      details({ myReservationStatus: "Waitlisted", myReservationId: MY_RES }),
    );
    reply("POST join", fail("already-waitlisted", 409));

    await renderView();
    fireEvent.click(joinButton());

    expect(
      await screen.findByTestId("match-details-waitlist-banner"),
    ).toBeInTheDocument();
    expect(keyCount("GET details")).toBe(2);
    expect(feedbackArea()).toBeEmptyDOMElement();
  });

  it("already-reserved: só recarrega (retry idempotente), sem erro", async () => {
    reply(
      "GET details",
      details(),
      details({ myReservationStatus: "Confirmed", myReservationId: MY_RES }),
    );
    reply("POST join", fail("already-reserved", 409));

    await renderView();
    fireEvent.click(joinButton());

    expect(
      await screen.findByTestId("match-details-confirmed-banner"),
    ).toBeInTheDocument();
    expect(feedbackArea()).toBeEmptyDOMElement();
  });

  it("seats-available: mostra 'Abriu vaga!', recarrega e volta a oferecer 'Quero jogar'", async () => {
    reply(
      "GET details",
      details(),
      details({ availableSlots: 2, confirmedCount: 8 }),
    );
    reply("POST join", fail("seats-available", 409));

    await renderView();
    fireEvent.click(joinButton());

    expect(
      await within(feedbackArea()).findByText(
        "Abriu vaga! Peça a sua agora, sem precisar de fila.",
      ),
    ).toBeInTheDocument();
    await waitFor(() => expect(keyCount("GET details")).toBe(2));
    await waitFor(() =>
      expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
        "Quero jogar",
      ),
    );
    expect(screen.getByTestId("match-details-reserve")).toBeEnabled();
    expect(screen.queryByTestId("match-details-join-waitlist")).toBeNull();
  });

  it("occurrence-closed: mostra o aviso e recarrega", async () => {
    reply("GET details", details(), details({ occurrenceStatus: "Cancelled" }));
    reply("POST join", fail("occurrence-closed", 409));

    await renderView();
    fireEvent.click(joinButton());

    expect(
      await within(feedbackArea()).findByText(
        "Essa partida já foi encerrada ou cancelada.",
      ),
    ).toBeInTheDocument();
    await waitFor(() => expect(keyCount("GET details")).toBe(2));
    expect(
      await screen.findByTestId("match-details-reserve"),
    ).toHaveTextContent("Data cancelada");
  });

  it("422 birth-date-required: mostra o aviso com link 'Completar perfil' (/perfil/dados)", async () => {
    reply("GET details", details({ minAge: 18, maxAge: 45 }));
    reply("POST join", fail("birth-date-required", 422));

    await renderView();
    fireEvent.click(joinButton());

    const feedback = await within(feedbackArea()).findByText(
      "Essa partida tem faixa de idade. Informe sua data de nascimento no perfil para entrar na lista de espera.",
    );
    expect(feedback).toBeInTheDocument();
    expect(
      screen.getByTestId("match-details-reserve-feedback-link"),
    ).toHaveAttribute("href", "/perfil/dados");
    expect(
      screen.getByTestId("match-details-reserve-feedback-link"),
    ).toHaveTextContent("Completar perfil");
    expect(keyCount("GET details")).toBe(1);
  });

  it("422 age-not-allowed: informa a faixa de idade da partida", async () => {
    reply("GET details", details({ minAge: 18, maxAge: 45 }));
    reply("POST join", fail("age-not-allowed", 422));

    await renderView();
    fireEvent.click(joinButton());

    expect(
      await within(feedbackArea()).findByText(
        "Essa partida é para jogadores de 18–45 anos. Você está fora da faixa.",
      ),
    ).toBeInTheDocument();
    expect(
      screen.queryByTestId("match-details-reserve-feedback-link"),
    ).toBeNull();
    // Erro de elegibilidade não recarrega a tela nem tira o botão.
    expect(joinButton()).toBeEnabled();
  });

  it("401: manda para o login com retorno à partida e à data (occurrenceId)", async () => {
    reply("GET details", details());
    reply("POST join", fail("unauthorized", 401));

    await renderView(OCCURRENCE_ID);
    fireEvent.click(joinButton());

    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(
        `/login?redirect=${encodeURIComponent(`${LOGIN_RETURN_PAGE}?occurrenceId=${OCCURRENCE_ID}`)}`,
      ),
    );
  });

  it("403: pede a confirmação de e-mail com link", async () => {
    reply("GET details", details());
    reply("POST join", fail("email-not-verified", 403));

    await renderView();
    fireEvent.click(joinButton());

    expect(
      await within(feedbackArea()).findByText(
        "Confirme seu e-mail para entrar na lista de espera.",
      ),
    ).toBeInTheDocument();
    expect(
      screen.getByTestId("match-details-reserve-feedback-link"),
    ).toHaveAttribute("href", "/verifique-seu-email");
  });

  it("erro genérico (500): mensagem genérica e botão continua disponível", async () => {
    reply("GET details", details());
    reply("POST join", fail("internal-error", 500));

    await renderView();
    fireEvent.click(joinButton());

    expect(
      await within(feedbackArea()).findByText(
        "Não deu pra entrar na lista de espera agora. Tente de novo.",
      ),
    ).toBeInTheDocument();
    expect(joinButton()).toBeEnabled();
  });

  it("falha de rede: mensagem genérica", async () => {
    reply("GET details", details());
    reply("POST join", networkError);

    await renderView();
    fireEvent.click(joinButton());

    expect(
      await within(feedbackArea()).findByText(
        "Não deu pra entrar na lista de espera agora. Tente de novo.",
      ),
    ).toBeInTheDocument();
  });

  it("solicitação com 'occurrence-full' (a vaga acabou na corrida) recarrega e mantém o botão da espera", async () => {
    // Detalhes mostram 1 vaga (botão "Quero jogar" habilitado); o POST de
    // reserva encontra a partida lotada e a tela passa a oferecer a espera.
    reply(
      "GET details",
      details({
        approvalMode: "Automatic",
        availableSlots: 1,
        confirmedCount: 9,
      }),
      details({
        approvalMode: "Automatic",
        availableSlots: 0,
        confirmedCount: 10,
      }),
    );
    reply("POST reserve", fail("occurrence-full", 409));

    await renderView();
    fireEvent.click(screen.getByTestId("match-details-reserve"));

    expect(
      await within(feedbackArea()).findByText(
        "Time completo. A última vaga acabou de ser fechada.",
      ),
    ).toBeInTheDocument();
    await waitFor(() =>
      expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
        "Time completo",
      ),
    );
    expect(joinButton()).toBeEnabled();
    expect(keyCount("POST reserve")).toBe(1);
  });

  it("solicitação com 'already-waitlisted' (já está na fila) só recarrega e mostra o banner", async () => {
    reply(
      "GET details",
      details({ availableSlots: 1, confirmedCount: 9 }),
      details({ myReservationStatus: "Waitlisted", myReservationId: MY_RES }),
    );
    reply("POST reserve", fail("already-waitlisted", 409));

    await renderView();
    fireEvent.click(screen.getByTestId("match-details-reserve"));

    expect(
      await screen.findByTestId("match-details-waitlist-banner"),
    ).toBeInTheDocument();
    expect(keyCount("GET details")).toBe(2);
    expect(feedbackArea()).toBeEmptyDOMElement();
  });
});

// ---------------------------------------------------------------------------
// Já está na fila (myReservationStatus = Waitlisted)
// ---------------------------------------------------------------------------

describe("na lista de espera (myReservationStatus = Waitlisted)", () => {
  const waitlisted = {
    myReservationStatus: "Waitlisted",
    myReservationId: MY_RES,
  };

  it("mostra o banner, o botão 'Na lista de espera' desabilitado e não mostra 'Cancelar vaga'", async () => {
    reply("GET details", details(waitlisted));

    await renderView();

    expect(
      screen.getByTestId("match-details-waitlist-banner"),
    ).toHaveTextContent("Você está na lista de espera");
    expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
      "Na lista de espera",
    );
    expect(screen.getByTestId("match-details-reserve")).toBeDisabled();
    expect(screen.queryByTestId("match-details-cancel-reservation")).toBeNull();
    expect(screen.queryByText("Cancelar vaga")).toBeNull();
    expect(screen.queryByTestId("match-details-join-waitlist")).toBeNull();
    expect(screen.queryByTestId("match-details-confirmed-banner")).toBeNull();
    expect(screen.queryByTestId("match-details-pending-banner")).toBeNull();
    expect(
      screen.getByTestId("match-details-leave-waitlist"),
    ).toHaveTextContent("Sair da lista de espera");
  });

  it("sem vaga livre não mostra o aviso de 'Abriu vaga'", async () => {
    reply("GET details", details(waitlisted));

    await renderView();

    expect(
      screen.queryByTestId("match-details-waitlist-open-notice"),
    ).toBeNull();
  });

  it("com vaga livre mostra 'Abriu vaga: saia da lista e peça, ou aguarde o convite.'", async () => {
    reply(
      "GET details",
      details({ ...waitlisted, availableSlots: 2, confirmedCount: 8 }),
    );

    await renderView();

    expect(
      screen.getByTestId("match-details-waitlist-open-notice"),
    ).toHaveTextContent(
      "Abriu vaga: saia da lista e peça, ou aguarde o convite.",
    );
  });

  it("não exibe o endereço completo (só local aproximado), mesmo na fila", async () => {
    reply("GET details", details({ ...waitlisted, address: null }));

    await renderView();

    expect(screen.getByTestId("match-details-location")).toHaveTextContent(
      "Local aproximado",
    );
  });

  it("some com o banner quando a partida já começou ('Partida encerrada')", async () => {
    reply("GET details", details({ ...waitlisted, startsAt: PAST_STARTS }));

    await renderView();

    expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
      "Partida encerrada",
    );
    expect(screen.queryByTestId("match-details-waitlist-banner")).toBeNull();
    expect(screen.queryByTestId("match-details-leave-waitlist")).toBeNull();
  });

  it("data cancelada: some com o banner e mantém 'Data cancelada'", async () => {
    reply(
      "GET details",
      details({ ...waitlisted, occurrenceStatus: "Cancelled" }),
    );

    await renderView();

    expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
      "Data cancelada",
    );
    expect(screen.queryByTestId("match-details-waitlist-banner")).toBeNull();
    expect(screen.queryByTestId("match-details-leave-waitlist")).toBeNull();
    expect(
      screen.getByTestId("match-details-occurrence-cancelled"),
    ).toHaveTextContent("Esta data foi cancelada.");
  });
});

// ---------------------------------------------------------------------------
// Sair da lista de espera (POST …/reservations/waitlist/{id}/leave)
// ---------------------------------------------------------------------------

describe("sair da lista de espera", () => {
  const waitlisted = {
    myReservationStatus: "Waitlisted",
    myReservationId: MY_RES,
  };
  const LEAVE_KEY = `POST leave:${MY_RES}`;

  it("pede confirmação inline; 'Voltar' fecha sem chamar a API", async () => {
    reply("GET details", details(waitlisted));

    await renderView();
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist"));

    expect(
      screen.getByText("Tem certeza? Você perde seu lugar na fila."),
    ).toBeInTheDocument();
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist-dismiss"));

    expect(
      screen.queryByTestId("match-details-leave-waitlist-confirm"),
    ).toBeNull();
    expect(screen.getByTestId("match-details-leave-waitlist")).toBeVisible();
    expect(calls.some((call) => call.startsWith("POST leave"))).toBe(false);
  });

  it("confirmar: chama o leave da reserva, mostra 'Você saiu da lista de espera.' e recarrega", async () => {
    // Depois de sair, há vaga livre: a tela volta a oferecer "Quero jogar".
    reply(
      "GET details",
      details(waitlisted),
      details({
        myReservationStatus: null,
        myReservationId: null,
        availableSlots: 2,
        confirmedCount: 8,
      }),
    );
    reply(LEAVE_KEY, ok);

    await renderView();
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist"));
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist-confirm"));

    expect(
      await within(feedbackArea()).findByText("Você saiu da lista de espera."),
    ).toBeInTheDocument();
    expect(keyCount(LEAVE_KEY)).toBe(1);
    await waitFor(() => expect(keyCount("GET details")).toBe(2));
    await waitFor(() =>
      expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
        "Quero jogar",
      ),
    );
    expect(screen.queryByTestId("match-details-waitlist-banner")).toBeNull();
    expect(screen.queryByTestId("match-details-join-waitlist")).toBeNull();
  });

  it("reservation-not-waitlisted (convite ganhou a corrida): recarrega e mostra 'Vaga confirmada'", async () => {
    reply(
      "GET details",
      details(waitlisted),
      details({ myReservationStatus: "Confirmed", myReservationId: MY_RES }),
    );
    reply(LEAVE_KEY, fail("reservation-not-waitlisted", 409));

    await renderView();
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist"));
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist-confirm"));

    expect(
      await screen.findByTestId("match-details-confirmed-banner"),
    ).toBeInTheDocument();
    expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
      "Vaga confirmada",
    );
    expect(screen.queryByTestId("match-details-waitlist-banner")).toBeNull();
    expect(feedbackArea()).toBeEmptyDOMElement();
    expect(keyCount("GET details")).toBe(2);
  });

  it("reservation-not-found: mostra 'Reserva não encontrada' e recarrega", async () => {
    reply("GET details", details(waitlisted));
    reply(LEAVE_KEY, fail("reservation-not-found", 404));

    await renderView();
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist"));
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist-confirm"));

    expect(
      await within(feedbackArea()).findByText(
        "Reserva não encontrada. Atualizamos a tela.",
      ),
    ).toBeInTheDocument();
    await waitFor(() => expect(keyCount("GET details")).toBe(2));
  });

  it("not-reservation-owner (403): 'Essa reserva não é sua.' sem recarregar", async () => {
    reply("GET details", details(waitlisted));
    reply(LEAVE_KEY, fail("not-reservation-owner", 403));

    await renderView();
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist"));
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist-confirm"));

    expect(
      await within(feedbackArea()).findByText("Essa reserva não é sua."),
    ).toBeInTheDocument();
    expect(keyCount("GET details")).toBe(1);
  });

  it("403 de e-mail não verificado: pede a confirmação de e-mail com link", async () => {
    reply("GET details", details(waitlisted));
    reply(LEAVE_KEY, fail("email-not-verified", 403));

    await renderView();
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist"));
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist-confirm"));

    expect(
      await within(feedbackArea()).findByText(
        "Confirme seu e-mail para gerenciar sua vaga.",
      ),
    ).toBeInTheDocument();
    expect(
      screen.getByTestId("match-details-reserve-feedback-link"),
    ).toHaveAttribute("href", "/verifique-seu-email");
  });

  it("401: manda para o login", async () => {
    reply("GET details", details(waitlisted));
    reply(LEAVE_KEY, fail("unauthorized", 401));

    await renderView();
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist"));
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist-confirm"));

    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(
        `/login?redirect=${encodeURIComponent(LOGIN_RETURN_PAGE)}`,
      ),
    );
  });

  it("erro genérico (500): mostra a mensagem genérica de saída", async () => {
    reply("GET details", details(waitlisted));
    reply(LEAVE_KEY, fail("internal-error", 500));

    await renderView();
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist"));
    fireEvent.click(screen.getByTestId("match-details-leave-waitlist-confirm"));

    expect(
      await within(feedbackArea()).findByText(
        "Não deu pra sair da lista de espera agora. Tente de novo.",
      ),
    ).toBeInTheDocument();
    expect(keyCount("GET details")).toBe(1);
  });
});
