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
 * Tester, spec 0017 Fatia 2 (`.plans/0017-match-waitlist-plan.md`, A13 e
 * "Respostas do responsável"), nível de componente: painel do organizador na
 * tela de detalhes, terceira aba "Lista de espera" (fila FIFO sem número de posição,
 * convite, erros e estados obsoletos) e regressão das abas Pendentes/Confirmados.
 *
 * Contrato do convite (`backend ReservationsController`, spec 0017 §7.4):
 * `POST …/occurrences/{occ}/reservations/waitlist/{reservationId}/invite`.
 * O teste usa essa rota. Ver a nota em "convidar" sobre a rota que a tela usa.
 */

const USER_ID = "11111111-2222-3333-4444-555555555555";
const EMAIL = "rafael@example.com";
const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCCURRENCE_ID = "aaaaaaaa-0000-0000-0000-000000000001";
const DETAILS_PATH = `/api/v1/matches/${MATCH_ID}`;
const LIST_PATH = `${DETAILS_PATH}/occurrences/${OCCURRENCE_ID}/reservations`;
const PINNED_NOW = new Date("2026-12-07T15:00:00Z");
const FUTURE_STARTS = "2026-12-20T22:00:00+00:00";
const PAST_STARTS = "2026-12-06T22:00:00+00:00";

const RES_B = "bbbb0002-0000-0000-0000-000000000002";
const RES_C = "cccc0003-0000-0000-0000-000000000003";
const RES_D = "dddd0004-0000-0000-0000-000000000004";
const RES_CONFIRMED = "eeee0005-0000-0000-0000-000000000005";
const RES_PENDING = "ffff0006-0000-0000-0000-000000000006";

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

/** Detalhes como organizador (o painel só aparece com `isOrganizer` true). */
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
    isOrganizer: true,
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

function reply(key: string, ...factories: Factory[]) {
  queues.set(key, factories);
}

function keyOf(url: string, init?: RequestInit): string {
  const method = init?.method ?? "GET";
  const [path, query = ""] = url.split("?");
  if (method === "GET" && path === DETAILS_PATH) {
    return "GET details";
  }
  if (method === "GET" && path === LIST_PATH) {
    const params = new URLSearchParams(query);
    return `GET list:${params.get("status")}:${params.get("page")}`;
  }
  // Rota do contrato: `…/reservations/waitlist/{id}/invite`.
  const invite = /\/reservations\/waitlist\/([^/]+)\/invite$/.exec(path);
  if (method === "POST" && invite) {
    return `POST invite:${invite[1]}`;
  }
  const action =
    /\/reservations\/([^/]+)\/(approve|reject|remove|cancel)$/.exec(path);
  if (method === "POST" && action) {
    return `POST ${action[2]}:${action[1]}`;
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

const details =
  (overrides: Partial<Record<string, unknown>> = {}): Factory =>
  () =>
    jsonResponse(detailsBody(overrides));

const listPage =
  (items: unknown[], hasNextPage = false, page = 1): Factory =>
  () =>
    jsonResponse({ items, page, pageSize: 20, hasNextPage });

const ok: Factory = () => new Response(null, { status: 200 });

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

function holdUntilReleased(): { factory: Factory; release: () => void } {
  let release: () => void = () => {};
  const gate = new Promise<void>((resolve) => {
    release = resolve;
  });
  return {
    factory: () => gate.then(() => new Response(null, { status: 200 })),
    release,
  };
}

function waitlistItem(reservationId: string, displayName: string) {
  return {
    reservationId,
    displayName,
    status: "Waitlisted",
    createdAt: "2026-12-06T12:00:00+00:00",
    isOrganizer: false,
  };
}

function item(
  reservationId: string,
  displayName: string,
  status: "Pending" | "Confirmed",
) {
  return {
    reservationId,
    displayName,
    status,
    createdAt: "2026-12-06T10:00:00+00:00",
    isOrganizer: false,
  };
}

async function renderView() {
  render(<MatchDetailsView matchId={MATCH_ID} />);
  await screen.findByTestId("match-details-name");
}

/** Abre a aba "Lista de espera" e espera a lista (ou o estado vazio) chegar. */
async function openWaitlistTab() {
  fireEvent.click(screen.getByTestId("organizer-tab-waitlisted"));
  await waitFor(() =>
    expect(screen.getByTestId("organizer-tab-waitlisted")).toHaveAttribute(
      "aria-pressed",
      "true",
    ),
  );
}

function panelFeedback() {
  return screen.getByTestId("organizer-panel-feedback");
}

function listedIds(): string[] {
  return screen
    .queryAllByTestId(/^reservation-item-/)
    .map((el) =>
      el.getAttribute("data-testid")!.replace("reservation-item-", ""),
    );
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
// Aba "Lista de espera"
// ---------------------------------------------------------------------------

describe("painel do organizador: aba Lista de espera", () => {
  it("terceira aba aparece com o rótulo 'Lista de espera'", async () => {
    reply("GET details", details());
    reply("GET list:Pending:1", listPage([]));

    await renderView();

    expect(screen.getByTestId("organizer-tab-waitlisted")).toHaveTextContent(
      "Lista de espera",
    );
  });

  it("ao abrir a aba, pede GET ?status=Waitlisted&page=1&pageSize=20", async () => {
    reply("GET details", details());
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", listPage([waitlistItem(RES_B, "Bruno")]));

    await renderView();
    await openWaitlistTab();

    expect(
      await screen.findByTestId(`reservation-item-${RES_B}`),
    ).toBeVisible();
    expect(keyCount("GET list:Waitlisted:1")).toBe(1);
    expect(
      fetchMock.mock.calls.some(([url]) =>
        String(url).includes("status=Waitlisted&page=1&pageSize=20"),
      ),
    ).toBe(true);
  });

  it('fila vazia mostra "Ninguém na espera ainda."', async () => {
    reply("GET details", details());
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", listPage([]));

    await renderView();
    await openWaitlistTab();

    expect(await screen.findByTestId("organizer-list-empty")).toHaveTextContent(
      "Ninguém na espera ainda.",
    );
  });

  it("linhas em ordem FIFO (a ordem da API é preservada) e sem ações de pedido/remoção", async () => {
    // Decisão do Advisor (0017, A1): a aba não mostra número de posição; a
    // ordem da fila é a própria ordem de chegada devolvida pela API.
    reply("GET details", details());
    reply("GET list:Pending:1", listPage([]));
    reply(
      "GET list:Waitlisted:1",
      listPage([waitlistItem(RES_B, "Bruno"), waitlistItem(RES_C, "Carla")]),
    );

    await renderView();
    await openWaitlistTab();

    await screen.findByTestId(`reservation-item-${RES_B}`);
    expect(listedIds()).toEqual([RES_B, RES_C]);
    expect(screen.queryByTestId(`reservation-position-${RES_B}`)).toBeNull();
    expect(screen.queryByTestId(`reservation-position-${RES_C}`)).toBeNull();
    expect(screen.queryByTestId(`reservation-approve-${RES_B}`)).toBeNull();
    expect(screen.queryByTestId(`reservation-reject-${RES_B}`)).toBeNull();
    expect(screen.queryByTestId(`reservation-remove-${RES_B}`)).toBeNull();
  });

  it("'Carregar mais' busca a página 2 e anexa ao fim da fila, sem reordenar (FIFO)", async () => {
    // A posição numérica foi removida (A1); o que se garante aqui é que a
    // página 2 entra depois da página 1 e a ordem das linhas é preservada.
    reply("GET details", details());
    reply("GET list:Pending:1", listPage([]));
    reply(
      "GET list:Waitlisted:1",
      listPage(
        [waitlistItem(RES_B, "Bruno"), waitlistItem(RES_C, "Carla")],
        true,
        1,
      ),
    );
    reply(
      "GET list:Waitlisted:2",
      listPage([waitlistItem(RES_D, "Diego")], false, 2),
    );

    await renderView();
    await openWaitlistTab();
    fireEvent.click(await screen.findByTestId("organizer-list-load-more"));

    expect(
      await screen.findByTestId(`reservation-item-${RES_D}`),
    ).toBeVisible();
    expect(listedIds()).toEqual([RES_B, RES_C, RES_D]);
    expect(screen.queryByTestId(`reservation-position-${RES_D}`)).toBeNull();
    expect(screen.queryByTestId("organizer-list-load-more")).toBeNull();
  });

  it("carregando: mostra 'Carregando…' enquanto a fila não chega", async () => {
    reply("GET details", details());
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", () => new Promise<Response>(() => {}));

    await renderView();
    await openWaitlistTab();

    expect(
      await screen.findByTestId("organizer-list-loading"),
    ).toHaveTextContent("Carregando…");
  });

  it('erro da fila mostra "Tentar novamente", que refaz a chamada', async () => {
    reply("GET details", details());
    reply("GET list:Pending:1", listPage([]));
    reply(
      "GET list:Waitlisted:1",
      fail("internal-error", 500),
      listPage([waitlistItem(RES_B, "Bruno")]),
    );

    await renderView();
    await openWaitlistTab();
    fireEvent.click(await screen.findByTestId("organizer-list-retry"));

    expect(
      await screen.findByTestId(`reservation-item-${RES_B}`),
    ).toBeVisible();
    expect(keyCount("GET list:Waitlisted:1")).toBe(2);
    expect(screen.queryByTestId("organizer-list-error")).toBeNull();
  });

  it("erro de rede na fila mostra o alerta com 'Tentar novamente'", async () => {
    reply("GET details", details());
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", networkError);

    await renderView();
    await openWaitlistTab();

    expect(await screen.findByTestId("organizer-list-error")).toHaveTextContent(
      "Não foi possível carregar a lista agora. Tente novamente.",
    );
  });
});

// ---------------------------------------------------------------------------
// Convidar
// ---------------------------------------------------------------------------

describe("painel do organizador: convidar da fila", () => {
  it("sem vaga livre: 'Convidar' desabilitado e a dica explica por quê", async () => {
    reply("GET details", details({ availableSlots: 0 }));
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", listPage([waitlistItem(RES_B, "Bruno")]));

    await renderView();
    await openWaitlistTab();

    expect(
      await screen.findByTestId(`reservation-invite-${RES_B}`),
    ).toBeDisabled();
    expect(screen.getByTestId("organizer-invite-hint")).toHaveTextContent(
      "Sem vaga livre agora. Libere uma vaga para convidar alguém da fila.",
    );
  });

  it("partida encerrada: 'Convidar' desabilitado e a dica diz que não dá mais pra convidar", async () => {
    reply("GET details", details({ startsAt: PAST_STARTS, availableSlots: 3 }));
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", listPage([waitlistItem(RES_B, "Bruno")]));

    await renderView();
    await openWaitlistTab();

    expect(
      await screen.findByTestId(`reservation-invite-${RES_B}`),
    ).toBeDisabled();
    expect(screen.getByTestId("organizer-invite-hint")).toHaveTextContent(
      "Partida encerrada: não dá mais pra convidar.",
    );
  });

  it("com vaga livre e partida aberta: 'Convidar' habilitado e sem dica", async () => {
    reply("GET details", details({ availableSlots: 2, confirmedCount: 8 }));
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", listPage([waitlistItem(RES_B, "Bruno")]));

    await renderView();
    await openWaitlistTab();

    expect(
      await screen.findByTestId(`reservation-invite-${RES_B}`),
    ).toBeEnabled();
    expect(screen.queryByTestId("organizer-invite-hint")).toBeNull();
  });

  it("convidar o segundo da fila: POST no convite dele, mostra sucesso, recarrega a fila e os detalhes", async () => {
    // Uma vaga livre: o convite fica habilitado. Depois do convite a partida lota.
    reply(
      "GET details",
      details({ availableSlots: 1, confirmedCount: 9 }),
      details({ availableSlots: 0, confirmedCount: 10 }),
    );
    reply("GET list:Pending:1", listPage([]));
    reply(
      "GET list:Waitlisted:1",
      listPage([waitlistItem(RES_B, "Bruno"), waitlistItem(RES_C, "Carla")]),
      listPage([waitlistItem(RES_B, "Bruno")]),
    );
    reply(`POST invite:${RES_C}`, ok);

    await renderView();
    await openWaitlistTab();
    fireEvent.click(await screen.findByTestId(`reservation-invite-${RES_C}`));

    expect(
      await within(panelFeedback()).findByText(
        "Convite feito. A vaga foi confirmada.",
      ),
    ).toBeInTheDocument();
    expect(keyCount(`POST invite:${RES_C}`)).toBe(1);
    expect(keyCount(`POST invite:${RES_B}`)).toBe(0);
    await waitFor(() => expect(keyCount("GET list:Waitlisted:1")).toBe(2));
    await waitFor(() => expect(keyCount("GET details")).toBe(2));
  });

  it("duplo clique gera um único POST de convite", async () => {
    const hold = holdUntilReleased();
    reply("GET details", details({ availableSlots: 2, confirmedCount: 8 }));
    reply("GET list:Pending:1", listPage([]));
    reply(
      "GET list:Waitlisted:1",
      listPage([waitlistItem(RES_B, "Bruno")]),
      listPage([]),
    );
    reply(`POST invite:${RES_B}`, hold.factory);

    await renderView();
    await openWaitlistTab();
    const button = await screen.findByTestId(`reservation-invite-${RES_B}`);
    fireEvent.click(button);
    fireEvent.click(button);

    await waitFor(() => expect(keyCount(`POST invite:${RES_B}`)).toBe(1));
    hold.release();
    await waitFor(() => expect(keyCount("GET list:Waitlisted:1")).toBe(2));
    expect(keyCount(`POST invite:${RES_B}`)).toBe(1);
  });

  it("occurrence-full: 'Não há vaga agora…', recarrega fila e detalhes (estado obsoleto)", async () => {
    reply(
      "GET details",
      details({ availableSlots: 1, confirmedCount: 9 }),
      details({ availableSlots: 0, confirmedCount: 10 }),
    );
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", listPage([waitlistItem(RES_B, "Bruno")]));
    reply(`POST invite:${RES_B}`, fail("occurrence-full", 409));

    await renderView();
    await openWaitlistTab();
    fireEvent.click(await screen.findByTestId(`reservation-invite-${RES_B}`));

    expect(
      await within(panelFeedback()).findByText(
        "Não há vaga agora. Libere uma vaga para convidar.",
      ),
    ).toBeInTheDocument();
    await waitFor(() => expect(keyCount("GET list:Waitlisted:1")).toBe(2));
    await waitFor(() => expect(keyCount("GET details")).toBe(2));
  });

  it("reservation-not-waitlisted (stale): mensagem própria e recarrega", async () => {
    reply("GET details", details({ availableSlots: 1, confirmedCount: 9 }));
    reply("GET list:Pending:1", listPage([]));
    reply(
      "GET list:Waitlisted:1",
      listPage([waitlistItem(RES_B, "Bruno")]),
      listPage([]),
    );
    reply(`POST invite:${RES_B}`, fail("reservation-not-waitlisted", 409));

    await renderView();
    await openWaitlistTab();
    fireEvent.click(await screen.findByTestId(`reservation-invite-${RES_B}`));

    expect(
      await within(panelFeedback()).findByText(
        "Essa pessoa já não está na lista de espera. Atualizamos a lista.",
      ),
    ).toBeInTheDocument();
    await waitFor(() => expect(keyCount("GET list:Waitlisted:1")).toBe(2));
    expect(await screen.findByTestId("organizer-list-empty")).toHaveTextContent(
      "Ninguém na espera ainda.",
    );
  });

  it("occurrence-closed: mostra o aviso de partida encerrada e recarrega", async () => {
    reply("GET details", details({ availableSlots: 1, confirmedCount: 9 }));
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", listPage([waitlistItem(RES_B, "Bruno")]));
    reply(`POST invite:${RES_B}`, fail("occurrence-closed", 409));

    await renderView();
    await openWaitlistTab();
    fireEvent.click(await screen.findByTestId(`reservation-invite-${RES_B}`));

    expect(
      await within(panelFeedback()).findByText(
        "Essa partida já foi encerrada ou cancelada.",
      ),
    ).toBeInTheDocument();
    await waitFor(() => expect(keyCount("GET list:Waitlisted:1")).toBe(2));
  });

  it("422 age-not-allowed: mensagem de idade e a pessoa segue na fila (sem recarregar)", async () => {
    reply("GET details", details({ availableSlots: 1, confirmedCount: 9 }));
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", listPage([waitlistItem(RES_B, "Bruno")]));
    reply(`POST invite:${RES_B}`, fail("age-not-allowed", 422));

    await renderView();
    await openWaitlistTab();
    fireEvent.click(await screen.findByTestId(`reservation-invite-${RES_B}`));

    expect(
      await within(panelFeedback()).findByText(
        "Essa pessoa não atende à faixa de idade da partida.",
      ),
    ).toBeInTheDocument();
    expect(screen.getByTestId(`reservation-item-${RES_B}`)).toBeVisible();
    expect(keyCount("GET list:Waitlisted:1")).toBe(1);
    expect(keyCount("GET details")).toBe(1);
  });

  it("422 birth-date-required: pede o perfil completo da pessoa e não recarrega", async () => {
    reply("GET details", details({ availableSlots: 1, confirmedCount: 9 }));
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", listPage([waitlistItem(RES_B, "Bruno")]));
    reply(`POST invite:${RES_B}`, fail("birth-date-required", 422));

    await renderView();
    await openWaitlistTab();
    fireEvent.click(await screen.findByTestId(`reservation-invite-${RES_B}`));

    expect(
      await within(panelFeedback()).findByText(
        "Essa pessoa precisa completar o perfil (data de nascimento) para ser convidada.",
      ),
    ).toBeInTheDocument();
    expect(keyCount("GET list:Waitlisted:1")).toBe(1);
  });

  it("403 not-organizer: 'Só o organizador…' (sem link de e-mail)", async () => {
    reply("GET details", details({ availableSlots: 1, confirmedCount: 9 }));
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", listPage([waitlistItem(RES_B, "Bruno")]));
    reply(`POST invite:${RES_B}`, fail("not-organizer", 403));

    await renderView();
    await openWaitlistTab();
    fireEvent.click(await screen.findByTestId(`reservation-invite-${RES_B}`));

    expect(
      await within(panelFeedback()).findByText(
        "Só o organizador da partida pode fazer isso.",
      ),
    ).toBeInTheDocument();
    expect(within(panelFeedback()).queryByRole("link")).toBeNull();
  });

  it("403 de e-mail não verificado: pede a confirmação com link", async () => {
    reply("GET details", details({ availableSlots: 1, confirmedCount: 9 }));
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", listPage([waitlistItem(RES_B, "Bruno")]));
    reply(`POST invite:${RES_B}`, fail("email-not-verified", 403));

    await renderView();
    await openWaitlistTab();
    fireEvent.click(await screen.findByTestId(`reservation-invite-${RES_B}`));

    expect(
      await within(panelFeedback()).findByText(
        "Confirme seu e-mail para gerenciar pedidos.",
      ),
    ).toBeInTheDocument();
    expect(
      within(panelFeedback()).getByRole("link", { name: "Confirmar e-mail" }),
    ).toHaveAttribute("href", "/verifique-seu-email");
  });

  it("404 reservation-not-found: 'Pedido não encontrado…' e recarrega", async () => {
    reply("GET details", details({ availableSlots: 1, confirmedCount: 9 }));
    reply("GET list:Pending:1", listPage([]));
    reply(
      "GET list:Waitlisted:1",
      listPage([waitlistItem(RES_B, "Bruno")]),
      listPage([]),
    );
    reply(`POST invite:${RES_B}`, fail("reservation-not-found", 404));

    await renderView();
    await openWaitlistTab();
    fireEvent.click(await screen.findByTestId(`reservation-invite-${RES_B}`));

    expect(
      await within(panelFeedback()).findByText(
        "Pedido não encontrado. Atualizamos a lista.",
      ),
    ).toBeInTheDocument();
    await waitFor(() => expect(keyCount("GET list:Waitlisted:1")).toBe(2));
  });

  it("erro genérico (500): mensagem genérica, sem recarregar", async () => {
    reply("GET details", details({ availableSlots: 1, confirmedCount: 9 }));
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Waitlisted:1", listPage([waitlistItem(RES_B, "Bruno")]));
    reply(`POST invite:${RES_B}`, fail("internal-error", 500));

    await renderView();
    await openWaitlistTab();
    fireEvent.click(await screen.findByTestId(`reservation-invite-${RES_B}`));

    expect(
      await within(panelFeedback()).findByText(
        "Não deu pra concluir agora. Tente de novo.",
      ),
    ).toBeInTheDocument();
    expect(keyCount("GET list:Waitlisted:1")).toBe(1);
    expect(screen.getByTestId(`reservation-invite-${RES_B}`)).toBeEnabled();
  });
});

// ---------------------------------------------------------------------------
// Regressão: abas Pendentes e Confirmados
// ---------------------------------------------------------------------------

describe("painel do organizador: regressão das abas existentes", () => {
  it("Pendentes continuam com Aprovar/Rejeitar e sem 'Convidar'", async () => {
    reply("GET details", details({ availableSlots: 2, confirmedCount: 8 }));
    reply(
      "GET list:Pending:1",
      listPage([item(RES_PENDING, "Paulo", "Pending")]),
    );

    await renderView();

    expect(
      await screen.findByTestId(`reservation-approve-${RES_PENDING}`),
    ).toBeEnabled();
    expect(
      screen.getByTestId(`reservation-reject-${RES_PENDING}`),
    ).toBeEnabled();
    expect(
      screen.queryByTestId(`reservation-invite-${RES_PENDING}`),
    ).toBeNull();
    expect(screen.queryByTestId("organizer-invite-hint")).toBeNull();
  });

  it("Confirmados continuam com 'Remover' e sem posição da fila", async () => {
    reply("GET details", details({ availableSlots: 2, confirmedCount: 8 }));
    reply("GET list:Pending:1", listPage([]));
    reply(
      "GET list:Confirmed:1",
      listPage([item(RES_CONFIRMED, "Tiago", "Confirmed")]),
    );

    await renderView();
    await screen.findByTestId("organizer-list-empty");
    fireEvent.click(screen.getByTestId("organizer-tab-confirmed"));

    expect(
      await screen.findByTestId(`reservation-remove-${RES_CONFIRMED}`),
    ).toBeEnabled();
    expect(
      screen.queryByTestId(`reservation-position-${RES_CONFIRMED}`),
    ).toBeNull();
    expect(
      screen.queryByTestId(`reservation-invite-${RES_CONFIRMED}`),
    ).toBeNull();
  });

  it("voltar de Lista de espera para Pendentes recarrega Pendentes (status=Pending, page=1)", async () => {
    reply("GET details", details({ availableSlots: 2, confirmedCount: 8 }));
    reply(
      "GET list:Pending:1",
      listPage([item(RES_PENDING, "Paulo", "Pending")]),
    );
    reply("GET list:Waitlisted:1", listPage([waitlistItem(RES_B, "Bruno")]));

    await renderView();
    await screen.findByTestId(`reservation-item-${RES_PENDING}`);
    await openWaitlistTab();
    await screen.findByTestId(`reservation-item-${RES_B}`);
    fireEvent.click(screen.getByTestId("organizer-tab-pending"));

    expect(
      await screen.findByTestId(`reservation-item-${RES_PENDING}`),
    ).toBeVisible();
    expect(keyCount("GET list:Pending:1")).toBe(2);
    expect(screen.queryByTestId(`reservation-item-${RES_B}`)).toBeNull();
  });
});
