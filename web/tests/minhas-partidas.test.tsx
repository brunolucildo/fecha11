import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { MyMatchesView } from "@/app/minhas-partidas/my-matches-view";
import { routeApiFetch } from "./support/notification-bell";

/**
 * Tester, Fatia 3 da spec 0012 (`.plans/0012-my-matches-plan.md`, Revisão do
 * Advisor I6-I10 e N4/N7): tela "Minhas partidas" em nível de componente.
 *
 * Fetch roteado por chave (caminho + seção + página), com fila de respostas
 * (a última se repete). Abas, subseções (skeleton, vazio, erro + retry,
 * "Carregar mais" sem duplicar), badges de motivo, pedidos pendentes (#pedidos),
 * anônimo (redirect para login) e 403.
 */

const LOGIN_REDIRECT = "/login?redirect=%2Fminhas-partidas";
const USER_ID = "11111111-2222-3333-4444-555555555555";
const EMAIL = "maria@example.com";

const { apiFetchMock } = vi.hoisted(() => ({ apiFetchMock: vi.fn() }));
const { replaceMock } = vi.hoisted(() => ({ replaceMock: vi.fn() }));

// O sino (unread-count) é respondido por `routeApiFetch`, para não consumir a fila de respostas da tela.
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => routeApiFetch(apiFetchMock, args),
}));

// Busca da URL simulada: `replace` grava a nova query para o `rerender` a ler.
let currentSearch = "";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: vi.fn() }),
  useSearchParams: () => new URLSearchParams(currentSearch),
}));

type AuthValue =
  | {
      status: "authenticated";
      user: { id: string; email: string };
      logout: () => void;
    }
  | { status: "anonymous"; user: null; logout: () => void };

let currentAuth: AuthValue;

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => currentAuth,
}));

// ---------------------------------------------------------------------------
// Fetch por chave.
// ---------------------------------------------------------------------------

type Factory = () => Response | Promise<Response>;

const queues = new Map<string, Factory[]>();
const calls: string[] = [];

function reply(key: string, ...factories: Factory[]) {
  queues.set(key, factories);
}

function keyOfPath(path: string): string {
  const url = new URL(path, "http://test.local");
  return `${url.pathname}|${url.searchParams.get("section")}|${url.searchParams.get("page")}`;
}

function callsFor(key: string): number {
  return calls.filter((call) => call === key).length;
}

function pathCalls(pathname: string): string[] {
  return calls.filter((call) => call.startsWith(`${pathname}|`));
}

const RES_PATH = "/api/v1/me/reservations";
const ORG_PATH = "/api/v1/me/matches";

const jsonResponse = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

const listPage =
  (items: unknown[], hasNextPage = false, page = 1): Factory =>
  () =>
    jsonResponse({ items, page, pageSize: 20, hasNextPage });

const fail =
  (status: number): Factory =>
  () =>
    jsonResponse({ title: `erro ${status}`, status }, status);

const hanging: Factory = () => new Promise<Response>(() => {});

const START = "2026-12-20T22:00:00+00:00";

function reservation(id: string, overrides: Record<string, unknown> = {}) {
  return {
    reservationId: id,
    status: "Confirmed",
    reason: null,
    matchId: `match-${id}`,
    occurrenceId: `occ-${id}`,
    matchName: `Pelada ${id}`,
    sportCategoryId: "Futsal",
    startsAt: START,
    city: "São Paulo",
    state: "SP",
    matchStatus: "Active",
    occurrenceStatus: "Active",
    isOrganizer: false,
    availableSlots: 3,
    totalCapacity: 10,
    confirmedCount: 7,
    ...overrides,
  };
}

function organized(id: string, overrides: Record<string, unknown> = {}) {
  return {
    matchId: `match-${id}`,
    occurrenceId: id,
    name: `Org ${id}`,
    sportCategoryId: "Futsal",
    startsAt: START,
    city: "São Paulo",
    state: "SP",
    matchStatus: "Active",
    occurrenceStatus: "Active",
    totalCapacity: 10,
    confirmedCount: 2,
    availableSlots: 8,
    pendingCount: 0,
    ...overrides,
  };
}

function setSearch(url: string) {
  currentSearch = url.split("?")[1] ?? "";
}

beforeEach(() => {
  vi.clearAllMocks();
  queues.clear();
  calls.length = 0;
  currentSearch = "";
  currentAuth = {
    status: "authenticated",
    user: { id: USER_ID, email: EMAIL },
    logout: vi.fn(),
  };
  replaceMock.mockImplementation((url: string) => setSearch(url));
  apiFetchMock.mockImplementation((path: string) => {
    const key = keyOfPath(path);
    calls.push(key);
    const queue = queues.get(key);
    if (queue === undefined || queue.length === 0) {
      return Promise.reject(new Error(`fetch não mapeado: ${key}`));
    }
    const factory = queue.length > 1 ? queue.shift()! : queue[0];
    return Promise.resolve().then(factory);
  });
});

function section(testId: string) {
  return screen.getByTestId(testId);
}

// ---------------------------------------------------------------------------
// Abas.
// ---------------------------------------------------------------------------

describe("abas de Minhas partidas", () => {
  it("expõe tablist com duas abas e marca Participações como selecionada por padrão", async () => {
    reply(`${RES_PATH}|Confirmed|1`, listPage([]));
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    const tablist = screen.getByRole("tablist");
    const tabs = within(tablist).getAllByRole("tab");
    expect(tabs.map((tab) => tab.textContent)).toEqual([
      "Participações",
      "Organizadas",
    ]);
    expect(tabs[0]).toHaveAttribute("aria-selected", "true");
    expect(tabs[1]).toHaveAttribute("aria-selected", "false");
    expect(tabs[0]).toHaveAttribute(
      "aria-controls",
      "minhas-partidas-panel-participacoes",
    );
    expect(tabs[1]).toHaveAttribute(
      "aria-controls",
      "minhas-partidas-panel-organizadas",
    );
    expect(
      screen.getByTestId("minhas-partidas-panel-participacoes"),
    ).toHaveAttribute("id", "minhas-partidas-panel-participacoes");
  });

  it("sem ?aba não monta nem busca as seções organizadas", async () => {
    reply(`${RES_PATH}|Confirmed|1`, listPage([]));
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    await waitFor(() =>
      expect(
        screen.getByTestId("my-section-confirmed-empty"),
      ).toBeInTheDocument(),
    );
    expect(screen.queryByTestId("my-section-active")).toBeNull();
    expect(
      screen.queryByTestId("minhas-partidas-panel-organizadas"),
    ).toBeNull();
    expect(pathCalls(ORG_PATH)).toEqual([]);
  });

  it("clicar em Organizadas troca a URL para ?aba=organizadas e só então busca", async () => {
    reply(`${RES_PATH}|Confirmed|1`, listPage([]));
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    reply(`${ORG_PATH}|Active|1`, listPage([organized("o1")]));
    reply(`${ORG_PATH}|Past|1`, listPage([]));
    const { rerender } = render(<MyMatchesView />);
    await waitFor(() =>
      expect(
        screen.getByTestId("my-section-confirmed-empty"),
      ).toBeInTheDocument(),
    );
    expect(pathCalls(ORG_PATH)).toEqual([]);

    fireEvent.click(screen.getByTestId("minhas-partidas-tab-organizadas"));
    expect(replaceMock).toHaveBeenLastCalledWith(
      "/minhas-partidas?aba=organizadas",
      { scroll: false },
    );

    rerender(<MyMatchesView />);
    const organizedTab = screen.getByTestId("minhas-partidas-tab-organizadas");
    expect(organizedTab).toHaveAttribute("aria-selected", "true");
    expect(
      screen.getByTestId("minhas-partidas-tab-participacoes"),
    ).toHaveAttribute("aria-selected", "false");
    await waitFor(() =>
      expect(screen.getByTestId("my-organized-o1")).toBeInTheDocument(),
    );
    expect(callsFor(`${ORG_PATH}|Active|1`)).toBe(1);
    expect(callsFor(`${ORG_PATH}|Past|1`)).toBe(1);
  });

  it("abre direto em ?aba=organizadas, com o painel organizadas visível", async () => {
    setSearch("/minhas-partidas?aba=organizadas");
    reply(`${ORG_PATH}|Active|1`, listPage([]));
    reply(`${ORG_PATH}|Past|1`, listPage([]));
    render(<MyMatchesView />);

    await waitFor(() =>
      expect(screen.getByTestId("my-section-active-empty")).toBeInTheDocument(),
    );
    expect(
      screen.getByTestId("minhas-partidas-panel-organizadas"),
    ).not.toHaveAttribute("hidden");
    expect(
      screen.getByTestId("minhas-partidas-panel-participacoes"),
    ).toHaveAttribute("hidden");
  });

  it("setas, Home e End navegam entre as abas (com volta circular)", async () => {
    reply(`${RES_PATH}|Confirmed|1`, listPage([]));
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    const { rerender } = render(<MyMatchesView />);
    await waitFor(() =>
      expect(
        screen.getByTestId("my-section-confirmed-empty"),
      ).toBeInTheDocument(),
    );

    // Cada tecla é seguida de rerender: a aba ativa vem da URL (searchParams),
    // que o mock de `replace` atualiza, mas só o rerender a relê.
    function press(tabId: string, key: string) {
      fireEvent.keyDown(screen.getByTestId(tabId), { key });
      rerender(<MyMatchesView />);
    }

    press("minhas-partidas-tab-participacoes", "ArrowRight");
    expect(replaceMock).toHaveBeenLastCalledWith(
      "/minhas-partidas?aba=organizadas",
      { scroll: false },
    );

    // Com Organizadas ativa: ArrowRight volta para Participações (circular).
    press("minhas-partidas-tab-organizadas", "ArrowRight");
    expect(replaceMock).toHaveBeenLastCalledWith("/minhas-partidas", {
      scroll: false,
    });

    press("minhas-partidas-tab-participacoes", "ArrowLeft");
    expect(replaceMock).toHaveBeenLastCalledWith(
      "/minhas-partidas?aba=organizadas",
      { scroll: false },
    );

    press("minhas-partidas-tab-organizadas", "Home");
    expect(replaceMock).toHaveBeenLastCalledWith("/minhas-partidas", {
      scroll: false,
    });

    press("minhas-partidas-tab-participacoes", "End");
    expect(replaceMock).toHaveBeenLastCalledWith(
      "/minhas-partidas?aba=organizadas",
      { scroll: false },
    );
  });
});

// ---------------------------------------------------------------------------
// Subseções: estados e paginação.
// ---------------------------------------------------------------------------

describe("subseções de participações", () => {
  it("cada seção busca a própria lista com o nome de seção em PascalCase", async () => {
    reply(`${RES_PATH}|Confirmed|1`, listPage([]));
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    await waitFor(() => {
      expect(callsFor(`${RES_PATH}|Confirmed|1`)).toBe(1);
      expect(callsFor(`${RES_PATH}|Pending|1`)).toBe(1);
      expect(callsFor(`${RES_PATH}|History|1`)).toBe(1);
      expect(callsFor(`${RES_PATH}|Cancelled|1`)).toBe(1);
    });
    expect(apiFetchMock).toHaveBeenCalledWith(
      "/api/v1/me/reservations?section=Confirmed&page=1&pageSize=20",
      expect.anything(),
    );
  });

  it("mostra skeleton enquanto a seção carrega", () => {
    reply(`${RES_PATH}|Confirmed|1`, hanging);
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    expect(
      within(section("my-section-confirmed")).getByTestId(
        "my-matches-skeleton",
      ),
    ).toBeInTheDocument();
  });

  it("mostra o vazio dedicado de Confirmadas com link para explorar", async () => {
    reply(`${RES_PATH}|Confirmed|1`, listPage([]));
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    const empty = await screen.findByTestId("my-section-confirmed-empty");
    expect(empty).toHaveTextContent("Nenhuma vaga confirmada por enquanto");
    expect(
      within(empty).getByRole("link", { name: "Explorar partidas" }),
    ).toHaveAttribute("href", "/explorar");
    expect(screen.getByTestId("my-section-pending-empty")).toHaveTextContent(
      "Nenhum pedido esperando resposta do organizador.",
    );
    expect(screen.getByTestId("my-section-history-empty")).toHaveTextContent(
      "Os jogos que você já disputou vão aparecer aqui.",
    );
    expect(screen.getByTestId("my-section-cancelled-empty")).toHaveTextContent(
      "Nada cancelado por aqui.",
    );
  });

  it("erro mostra aviso e 'Tentar de novo' recarrega a seção", async () => {
    reply(`${RES_PATH}|Confirmed|1`, fail(500), listPage([reservation("r1")]));
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    const error = await screen.findByTestId("my-section-confirmed-error");
    expect(error).toHaveTextContent("Não deu pra carregar essa lista agora.");

    fireEvent.click(screen.getByTestId("my-section-confirmed-retry"));
    expect(await screen.findByTestId("my-reservation-r1")).toBeInTheDocument();
    expect(callsFor(`${RES_PATH}|Confirmed|1`)).toBe(2);
    expect(screen.queryByTestId("my-section-confirmed-error")).toBeNull();
  });

  it("403 mostra o aviso de e-mail não confirmado, sem lista", async () => {
    reply(`${RES_PATH}|Confirmed|1`, fail(403));
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    const forbidden = await screen.findByTestId(
      "my-section-confirmed-forbidden",
    );
    expect(forbidden).toHaveTextContent(
      "Confirme seu e-mail para ver suas partidas.",
    );
    expect(
      within(forbidden).getByRole("link", { name: "Confirmar e-mail" }),
    ).toHaveAttribute("href", "/verifique-seu-email");
    expect(screen.queryByTestId("my-section-confirmed-retry")).toBeNull();
  });

  it("'Carregar mais' anexa a página seguinte sem duplicar reservationId", async () => {
    reply(
      `${RES_PATH}|Confirmed|1`,
      listPage([reservation("r1"), reservation("r2")], true, 1),
    );
    reply(
      `${RES_PATH}|Confirmed|2`,
      listPage([reservation("r2"), reservation("r3")], false, 2),
    );
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    const more = await screen.findByTestId("my-section-confirmed-load-more");
    fireEvent.click(more);

    await waitFor(() =>
      expect(screen.getByTestId("my-reservation-r3")).toBeInTheDocument(),
    );
    const confirmed = section("my-section-confirmed");
    expect(within(confirmed).getAllByTestId(/^my-reservation-/)).toHaveLength(
      3,
    );
    expect(within(confirmed).getAllByTestId("my-reservation-r2")).toHaveLength(
      1,
    );
    expect(screen.queryByTestId("my-section-confirmed-load-more")).toBeNull();
    expect(apiFetchMock).toHaveBeenCalledWith(
      "/api/v1/me/reservations?section=Confirmed&page=2&pageSize=20",
    );
  });

  it("falha em 'Carregar mais' mantém os itens e mostra aviso", async () => {
    reply(`${RES_PATH}|Confirmed|1`, listPage([reservation("r1")], true, 1));
    reply(`${RES_PATH}|Confirmed|2`, fail(500));
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    fireEvent.click(
      await screen.findByTestId("my-section-confirmed-load-more"),
    );
    expect(
      await screen.findByText(
        "Não deu pra carregar mais agora. Tente de novo.",
      ),
    ).toBeInTheDocument();
    expect(screen.getByTestId("my-reservation-r1")).toBeInTheDocument();
    expect(screen.getByTestId("my-section-confirmed-load-more")).toBeEnabled();
  });
});

describe("badges e cartões de participações", () => {
  it("mostra o motivo de cada reserva na seção Canceladas", async () => {
    reply(`${RES_PATH}|Confirmed|1`, listPage([]));
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(
      `${RES_PATH}|Cancelled|1`,
      listPage([
        reservation("c1", { status: "Cancelled", reason: "Cancelled" }),
        reservation("c2", { status: "Rejected", reason: "Rejected" }),
        reservation("c3", { status: "Removed", reason: "Removed" }),
        reservation("c4", { status: "Confirmed", reason: "MatchCancelled" }),
        reservation("c5", { status: "Pending", reason: "Expired" }),
      ]),
    );
    render(<MyMatchesView />);

    const cancelled = section("my-section-cancelled");
    await within(cancelled).findByTestId("my-reservation-c5");
    const reasons = within(cancelled)
      .getAllByTestId("my-matches-reason")
      .map((node) => node.textContent);
    expect(reasons).toEqual([
      "Cancelada por você",
      "Pedido recusado",
      "Removido da partida",
      "Partida cancelada",
      "Pedido sem resposta",
    ]);
  });

  it("não mostra motivo nas seções que não são Canceladas", async () => {
    reply(
      `${RES_PATH}|Confirmed|1`,
      listPage([reservation("r1", { reason: "Cancelled" })]),
    );
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    await screen.findByTestId("my-reservation-r1");
    expect(screen.queryByTestId("my-matches-reason")).toBeNull();
  });

  // P-6 da 0013: o back nunca devolve isOrganizer=true em /me/reservations (reservas do organizador
  // nas próprias ocorrências são ocultadas), então o selo não tem caminho real pela API hoje.
  // Este teste cobre só o contrato de renderização do componente, que permanece.
  it("selo 'Você organiza' aparece só quando isOrganizer é verdadeiro", async () => {
    reply(
      `${RES_PATH}|Confirmed|1`,
      listPage([
        reservation("r1", { isOrganizer: true }),
        reservation("r2", { isOrganizer: false }),
      ]),
    );
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    await screen.findByTestId("my-reservation-r2");
    const badges = screen.getAllByTestId("my-matches-organizer-badge");
    expect(badges).toHaveLength(1);
    expect(badges[0]).toHaveTextContent("Você organiza");
    expect(
      within(screen.getByTestId("my-reservation-r1")).getByTestId(
        "my-matches-organizer-badge",
      ),
    ).toBeInTheDocument();
    expect(
      within(screen.getByTestId("my-reservation-r2")).queryByTestId(
        "my-matches-organizer-badge",
      ),
    ).toBeNull();
  });

  it("conta as vagas já preenchidas (spec 0033): 15 vagas, 7 livres, confirmedCount 1 mostra 8/15", async () => {
    reply(
      `${RES_PATH}|Confirmed|1`,
      listPage([
        reservation("r1", {
          confirmedCount: 1,
          availableSlots: 7,
          totalCapacity: 15,
        }),
      ]),
    );
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    const card = await screen.findByTestId("my-reservation-r1");
    expect(within(card).getByTestId("my-matches-confirmed")).toHaveTextContent(
      "8/15 confirmados",
    );
  });

  it("mostra X/Y confirmados e link para o detalhe da partida", async () => {
    reply(
      `${RES_PATH}|Confirmed|1`,
      listPage([
        reservation("r1", {
          confirmedCount: 4,
          availableSlots: 6,
          totalCapacity: 10,
        }),
      ]),
    );
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    const card = await screen.findByTestId("my-reservation-r1");
    expect(within(card).getByTestId("my-matches-confirmed")).toHaveTextContent(
      "4/10 confirmados",
    );
    // Spec 0013 (A5): link leva à ocorrência da própria reserva.
    expect(within(card).getByRole("link")).toHaveAttribute(
      "href",
      "/matches/match-r1?occurrenceId=occ-r1",
    );
  });
});

// ---------------------------------------------------------------------------
// Organizadas.
// ---------------------------------------------------------------------------

describe("subseções de organizadas", () => {
  function openOrganized() {
    setSearch("/minhas-partidas?aba=organizadas");
  }

  it("pedidos pendentes em Ativas: badge no plural e link com #pedidos", async () => {
    openOrganized();
    reply(
      `${ORG_PATH}|Active|1`,
      listPage([
        organized("o1", { pendingCount: 1 }),
        organized("o2", { pendingCount: 3 }),
      ]),
    );
    reply(`${ORG_PATH}|Past|1`, listPage([]));
    render(<MyMatchesView />);

    const first = await screen.findByTestId("my-organized-o1");
    expect(within(first).getByTestId("my-matches-pending")).toHaveTextContent(
      "1 pedido pendente",
    );
    expect(within(first).getByRole("link")).toHaveAttribute(
      "href",
      "/matches/match-o1?occurrenceId=o1#pedidos",
    );

    const second = screen.getByTestId("my-organized-o2");
    expect(within(second).getByTestId("my-matches-pending")).toHaveTextContent(
      "3 pedidos pendentes",
    );
    expect(within(second).getByRole("link")).toHaveAttribute(
      "href",
      "/matches/match-o2?occurrenceId=o2#pedidos",
    );
  });

  it("sem pendentes não há badge nem #pedidos no link", async () => {
    openOrganized();
    reply(
      `${ORG_PATH}|Active|1`,
      listPage([organized("o1", { pendingCount: 0 })]),
    );
    reply(`${ORG_PATH}|Past|1`, listPage([]));
    render(<MyMatchesView />);

    const card = await screen.findByTestId("my-organized-o1");
    expect(within(card).queryByTestId("my-matches-pending")).toBeNull();
    expect(within(card).getByRole("link")).toHaveAttribute(
      "href",
      "/matches/match-o1?occurrenceId=o1",
    );
  });

  it("em Passadas nunca mostra pendentes nem #pedidos, mesmo com pendingCount > 0", async () => {
    openOrganized();
    reply(`${ORG_PATH}|Active|1`, listPage([]));
    reply(
      `${ORG_PATH}|Past|1`,
      listPage([
        organized("p1", {
          pendingCount: 2,
          occurrenceStatus: "Active",
          startsAt: "2026-11-01T22:00:00+00:00",
        }),
      ]),
    );
    render(<MyMatchesView />);

    const card = await screen.findByTestId("my-organized-p1");
    expect(within(card).queryByTestId("my-matches-pending")).toBeNull();
    expect(within(card).getByRole("link")).toHaveAttribute(
      "href",
      "/matches/match-p1?occurrenceId=p1",
    );
    expect(within(card).getByRole("link").getAttribute("href")).not.toContain(
      "#pedidos",
    );
  });

  it("partida ou ocorrência cancelada mostra 'Partida cancelada'", async () => {
    openOrganized();
    reply(`${ORG_PATH}|Active|1`, listPage([]));
    reply(
      `${ORG_PATH}|Past|1`,
      listPage([
        organized("p1", { matchStatus: "Cancelled" }),
        organized("p2", { occurrenceStatus: "Cancelled" }),
        organized("p3"),
      ]),
    );
    render(<MyMatchesView />);

    await screen.findByTestId("my-organized-p3");
    expect(
      within(screen.getByTestId("my-organized-p1")).getByTestId(
        "my-matches-cancelled",
      ),
    ).toHaveTextContent("Partida cancelada");
    expect(
      within(screen.getByTestId("my-organized-p2")).getByTestId(
        "my-matches-cancelled",
      ),
    ).toBeInTheDocument();
    expect(
      within(screen.getByTestId("my-organized-p3")).queryByTestId(
        "my-matches-cancelled",
      ),
    ).toBeNull();
  });

  it("vazios, erro e 'Carregar mais' sem duplicar occurrenceId", async () => {
    openOrganized();
    reply(`${ORG_PATH}|Active|1`, listPage([]));
    reply(`${ORG_PATH}|Past|1`, fail(500));
    const { unmount } = render(<MyMatchesView />);

    expect(
      await screen.findByTestId("my-section-active-empty"),
    ).toHaveTextContent(
      "Você não tem partidas ativas. Crie uma e chame a galera.",
    );
    expect(
      within(screen.getByTestId("my-section-active-empty")).getByRole("link", {
        name: "Criar partida",
      }),
    ).toHaveAttribute("href", "/partidas/criar");
    expect(
      await screen.findByTestId("my-section-past-error"),
    ).toBeInTheDocument();
    unmount();

    // Segunda renderização: paginação de Ativas sem duplicar.
    queues.clear();
    calls.length = 0;
    reply(
      `${ORG_PATH}|Active|1`,
      listPage([organized("o1"), organized("o2")], true, 1),
    );
    reply(
      `${ORG_PATH}|Active|2`,
      listPage([organized("o2"), organized("o3")], false, 2),
    );
    reply(`${ORG_PATH}|Past|1`, listPage([]));
    render(<MyMatchesView />);

    fireEvent.click(await screen.findByTestId("my-section-active-load-more"));
    await waitFor(() =>
      expect(screen.getByTestId("my-organized-o3")).toBeInTheDocument(),
    );
    expect(
      within(screen.getByTestId("my-section-active")).getAllByTestId(
        "my-organized-o2",
      ),
    ).toHaveLength(1);
  });

  it("aba Organizadas: 401 redireciona para login", async () => {
    openOrganized();
    reply(`${ORG_PATH}|Active|1`, fail(401));
    reply(`${ORG_PATH}|Past|1`, listPage([]));
    render(<MyMatchesView />);

    // O redirect preserva a aba Organizadas.
    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(
        "/login?redirect=%2Fminhas-partidas%3Faba%3Dorganizadas",
      ),
    );
  });
});

// ---------------------------------------------------------------------------
// Autenticação.
// ---------------------------------------------------------------------------

describe("acesso", () => {
  it("visitante anônimo vai para o login e nenhuma API é chamada", async () => {
    currentAuth = { status: "anonymous", user: null, logout: vi.fn() };
    render(<MyMatchesView />);

    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(LOGIN_REDIRECT),
    );
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("401 em uma seção de participações redireciona para o login", async () => {
    reply(`${RES_PATH}|Confirmed|1`, fail(401));
    reply(`${RES_PATH}|Pending|1`, listPage([]));
    reply(`${RES_PATH}|History|1`, listPage([]));
    reply(`${RES_PATH}|Cancelled|1`, listPage([]));
    render(<MyMatchesView />);

    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(LOGIN_REDIRECT),
    );
  });
});
