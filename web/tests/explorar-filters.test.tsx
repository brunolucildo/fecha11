import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import {
  act,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import ExplorarPage from "@/app/explorar/page";

/**
 * Tester, Fatia 2b de `.plans/0008-location-discovery-filters-plan.md`
 * (R3, R5–R10, R12): painel de filtros não geográficos (`MatchFilters`),
 * reinício de paginação ao trocar filtro, "Limpar filtros" (preserva
 * localização) e estado vazio condicionado a haver localização conhecida.
 *
 * Mesmo padrão de `tests/explorar-location.test.tsx` (Fatia 2a): `next/navigation`
 * e `@/lib/auth-context` mockados; `fetch` global mockado por
 * `"<METHOD> <url>"`; `navigator.geolocation` controlado pelo teste.
 *
 * Decisão do Tester: a verificação dos parâmetros é feita parseando a URL com
 * `URLSearchParams` (não por string exata), para não depender da ordem em que
 * `buildMatchesQuery` escreve os parâmetros — o contrato testado é o nome e o
 * valor de cada parâmetro, e a ausência de parâmetros inativos.
 *
 * Decisão do Tester: qualquer `GET /api/v1/matches?...` sem handler explícito
 * responde uma página vazia (`listPage([])`) — assim cada teste só registra
 * handler para a resposta que realmente importa, e continua verificando as
 * chamadas reais via `fetchCalls()`. Chamadas fora de `/api/v1/matches` seguem
 * falhando alto (chamada inesperada).
 */

const USER_ID = "11111111-2222-3333-4444-555555555555";
const EMAIL = "maria@example.com";
const LIST_PATH = "/api/v1/matches";

const SP_LAT = -23.5505199;
const SP_LNG = -46.6333094;
const SP_LAT_ROUNDED = "-23.551";
const SP_LNG_ROUNDED = "-46.633";

const OCC_A = "aaaaaaaa-0000-0000-0000-000000000001";
const OCC_B = "bbbbbbbb-0000-0000-0000-000000000002";
const OCC_C = "cccccccc-0000-0000-0000-000000000003";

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

type Handler = (init?: RequestInit) => Response | Promise<Response>;

const handlers: Record<string, Handler> = {};

function jsonResponse(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function makeItem(
  overrides: Partial<Record<string, unknown>> & {
    occurrenceId: string;
    name: string;
  },
) {
  return {
    matchId: `match-${overrides.occurrenceId}`,
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    startsAt: "2026-12-20T19:00:00+00:00",
    endsAt: "2026-12-20T21:00:00+00:00",
    isFree: false,
    pricePerParticipant: 15,
    totalCapacity: 10,
    availableSlots: 10,
    coverImageUrl: "/brand/match-cover-fallback.svg",
    distanceKm: null,
    ...overrides,
  };
}

function listPage(
  items: ReturnType<typeof makeItem>[],
  page = 1,
  hasNextPage = false,
) {
  return jsonResponse({
    items,
    page,
    pageSize: 20,
    totalCount: items.length,
    hasNextPage,
  });
}

function fetchCalls() {
  return vi.mocked(fetch).mock.calls;
}

function listCalls() {
  return fetchCalls().filter(([url]) => String(url).startsWith(LIST_PATH));
}

/** Parâmetros (parseados) da última chamada de listagem feita. */
function lastListParams(): URLSearchParams {
  const calls = listCalls();
  const last = calls[calls.length - 1];
  if (!last) {
    throw new Error("nenhuma chamada de listagem foi feita");
  }
  return new URL(String(last[0]), "http://localhost").searchParams;
}

function renderedCardIds(): string[] {
  const list = screen.getByTestId("explorar-list");
  return Array.from(list.querySelectorAll("article")).map(
    (element) => element.getAttribute("data-testid") ?? "",
  );
}

// --- Geolocalização controlada -------------------------------------------

type GeoCall = {
  success: PositionCallback;
  error: PositionErrorCallback;
};

let geoCalls: GeoCall[] = [];

function installGeolocation() {
  geoCalls = [];
  Object.defineProperty(window.navigator, "geolocation", {
    configurable: true,
    value: {
      getCurrentPosition: vi.fn(
        (success: PositionCallback, error: PositionErrorCallback) => {
          geoCalls.push({ success, error });
        },
      ),
    },
  });
}

function removeGeolocation() {
  delete (window.navigator as unknown as Record<string, unknown>).geolocation;
}

function lastGeoCall(): GeoCall {
  const call = geoCalls[geoCalls.length - 1];
  if (!call) {
    throw new Error("getCurrentPosition não foi chamado");
  }
  return call;
}

async function grantGeolocation(latitude: number, longitude: number) {
  await act(async () => {
    lastGeoCall().success({
      coords: { latitude, longitude },
    } as GeolocationPosition);
    await Promise.resolve();
  });
}

async function failGeolocation(code: number) {
  await act(async () => {
    lastGeoCall().error({
      code,
      message: "erro simulado",
      PERMISSION_DENIED: 1,
      POSITION_UNAVAILABLE: 2,
      TIMEOUT: 3,
    } as GeolocationPositionError);
    await Promise.resolve();
  });
}

// --- Helpers de interação -------------------------------------------------

function toggleChip(testId: string) {
  fireEvent.click(screen.getByTestId(testId));
}

function setSelect(testId: string, value: string) {
  fireEvent.change(screen.getByTestId(testId), { target: { value } });
}

function setInput(testId: string, value: string) {
  fireEvent.change(screen.getByTestId(testId), { target: { value } });
}

/** Espera a nova chamada de listagem aparecer e devolve seus parâmetros. */
async function waitForNewSearch(countBefore: number) {
  await waitFor(() => {
    expect(listCalls().length).toBeGreaterThan(countBefore);
  });
  return lastListParams();
}

describe("ExplorarPage — filtros (spec 0008, Fatia 2b)", () => {
  beforeEach(() => {
    replaceMock.mockReset();
    pushMock.mockReset();
    logoutMock.mockReset();
    currentAuth = {
      status: "authenticated",
      user: { id: USER_ID, email: EMAIL },
      logout: logoutMock,
    };

    for (const key of Object.keys(handlers)) {
      delete handlers[key];
    }

    installGeolocation();

    vi.stubGlobal(
      "fetch",
      vi.fn(async (url: string | URL | Request, init?: RequestInit) => {
        const key = `${init?.method ?? "GET"} ${String(url)}`;
        const handler = handlers[key];
        if (handler) {
          return handler(init);
        }
        if (key.startsWith(`GET ${LIST_PATH}`)) {
          return listPage([]);
        }
        throw new Error(`Chamada inesperada no teste: ${key}`);
      }),
    );
  });

  afterEach(() => {
    removeGeolocation();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  // ---------------------------------------------------------------------
  // 1 — cada filtro isoladamente dispara nova busca com page=1 e o parâmetro
  // correto (sem geolocalização: a query não tem lat/lng).
  // ---------------------------------------------------------------------

  it("1a. categoria: marcar um chip dispara busca com sportCategoryId=Futsal e page=1", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");
    const before = listCalls().length;

    toggleChip("match-filters-category-Futsal");

    const params = await waitForNewSearch(before);
    expect(params.get("page")).toBe("1");
    expect(params.get("sportCategoryId")).toBe("Futsal");
    expect(screen.getByTestId("match-filters-category-Futsal")).toHaveAttribute(
      "aria-pressed",
      "true",
    );
  });

  it("1a'. categoria: marcar 2 chips envia os dois valores separados por vírgula", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    toggleChip("match-filters-category-Futsal");
    toggleChip("match-filters-category-Society");

    await waitFor(() => {
      expect(lastListParams().get("sportCategoryId")).toBe("Futsal,Society");
    });
    expect(lastListParams().get("page")).toBe("1");
  });

  it("1a''. categoria: desmarcar o único chip remove o parâmetro da query", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    toggleChip("match-filters-category-Campo");
    await waitFor(() => {
      expect(lastListParams().get("sportCategoryId")).toBe("Campo");
    });

    toggleChip("match-filters-category-Campo");
    await waitFor(() => {
      expect(lastListParams().has("sportCategoryId")).toBe(false);
    });
    expect(screen.getByTestId("match-filters-category-Campo")).toHaveAttribute(
      "aria-pressed",
      "false",
    );
  });

  it("1b. nível: marcar 2 chips envia competitionLevelId com os dois valores e page=1", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    toggleChip("match-filters-level-Recreativo");
    toggleChip("match-filters-level-Campeonato");

    await waitFor(() => {
      expect(lastListParams().get("competitionLevelId")).toBe(
        "Recreativo,Campeonato",
      );
    });
    expect(lastListParams().get("page")).toBe("1");
  });

  it("1c. idade: só a mínima preenchida envia minAge e não envia maxAge", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    setInput("match-filters-min-age", "18");

    await waitFor(() => {
      expect(lastListParams().get("minAge")).toBe("18");
    });
    expect(lastListParams().has("maxAge")).toBe(false);
    expect(lastListParams().get("page")).toBe("1");
  });

  it("1c'. idade: só a máxima preenchida envia maxAge e não envia minAge", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    setInput("match-filters-max-age", "40");

    await waitFor(() => {
      expect(lastListParams().get("maxAge")).toBe("40");
    });
    expect(lastListParams().has("minAge")).toBe(false);
    expect(lastListParams().get("page")).toBe("1");
  });

  it("1c''. idade: mínima e máxima preenchidas juntas enviam os dois", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    setInput("match-filters-min-age", "18");
    setInput("match-filters-max-age", "35");

    await waitFor(() => {
      expect(lastListParams().get("minAge")).toBe("18");
      expect(lastListParams().get("maxAge")).toBe("35");
    });
  });

  it("1d. preço: 'Só gratuitas' envia isFree=true", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");
    const before = listCalls().length;

    toggleChip("match-filters-is-free");

    const params = await waitForNewSearch(before);
    expect(params.get("isFree")).toBe("true");
    expect(params.get("page")).toBe("1");
  });

  it("1e. vaga: 'Com vaga disponível' envia hasAvailableSlots=true", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");
    const before = listCalls().length;

    toggleChip("match-filters-has-available-slots");

    const params = await waitForNewSearch(before);
    expect(params.get("hasAvailableSlots")).toBe("true");
    expect(params.get("page")).toBe("1");
  });

  it("1e2. turma: 'Minha turma' envia fromMyGroups=true e some ao desmarcar", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");
    const before = listCalls().length;

    toggleChip("match-filters-from-my-groups");

    const params = await waitForNewSearch(before);
    expect(params.get("fromMyGroups")).toBe("true");
    expect(params.get("page")).toBe("1");

    const afterOn = listCalls().length;
    toggleChip("match-filters-from-my-groups");
    const cleared = await waitForNewSearch(afterOn);
    expect(cleared.has("fromMyGroups")).toBe(false);
  });

  it("1f. data: preencher a data envia startsOnDate com a data escolhida", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");
    const before = listCalls().length;

    setInput("match-filters-starts-on-date", "2026-12-20");

    const params = await waitForNewSearch(before);
    expect(params.get("startsOnDate")).toBe("2026-12-20");
    expect(params.get("page")).toBe("1");
  });

  it("1g. dia da semana: escolher um dia envia o nome exato do enum (dayOfWeek=Sunday)", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");
    const before = listCalls().length;

    setSelect("match-filters-day-of-week", "Sunday");

    const params = await waitForNewSearch(before);
    expect(params.get("dayOfWeek")).toBe("Sunday");
    expect(params.get("page")).toBe("1");
  });

  it("1h. horário: escolher uma janela envia o nome exato de MatchTimeOfDay (timeOfDay=Noite)", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");
    const before = listCalls().length;

    setSelect("match-filters-time-of-day", "Noite");

    const params = await waitForNewSearch(before);
    expect(params.get("timeOfDay")).toBe("Noite");
    expect(params.get("page")).toBe("1");
  });

  it("1i. filtros inativos (valores default) não aparecem na query da chamada inicial", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    const params = lastListParams();
    expect(params.get("page")).toBe("1");
    for (const key of [
      "sportCategoryId",
      "competitionLevelId",
      "minAge",
      "maxAge",
      "isFree",
      "hasAvailableSlots",
      "startsOnDate",
      "dayOfWeek",
      "timeOfDay",
      "sortBy",
      "lat",
      "lng",
      "radiusKm",
    ]) {
      expect(params.has(key), `parâmetro ${key} não deveria existir`).toBe(
        false,
      );
    }
  });

  // ---------------------------------------------------------------------
  // 2 — combinação de filtros na mesma query.
  // ---------------------------------------------------------------------

  it("2. combinação: categoria + nível + idade + vaga + data + dia + horário aparecem todos juntos na última busca", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    toggleChip("match-filters-category-Futsal");
    toggleChip("match-filters-level-Campeonato");
    setInput("match-filters-min-age", "18");
    setInput("match-filters-max-age", "35");
    toggleChip("match-filters-has-available-slots");
    setInput("match-filters-starts-on-date", "2026-12-20");
    setSelect("match-filters-day-of-week", "Saturday");
    setSelect("match-filters-time-of-day", "Manha");

    await waitFor(() => {
      const params = lastListParams();
      expect(params.get("sportCategoryId")).toBe("Futsal");
      expect(params.get("timeOfDay")).toBe("Manha");
    });

    const params = lastListParams();
    expect(params.get("page")).toBe("1");
    expect(params.get("sportCategoryId")).toBe("Futsal");
    expect(params.get("competitionLevelId")).toBe("Campeonato");
    expect(params.get("minAge")).toBe("18");
    expect(params.get("maxAge")).toBe("35");
    expect(params.get("hasAvailableSlots")).toBe("true");
    expect(params.get("startsOnDate")).toBe("2026-12-20");
    expect(params.get("dayOfWeek")).toBe("Saturday");
    expect(params.get("timeOfDay")).toBe("Manha");
    expect(params.has("isFree")).toBe(false);
  });

  // ---------------------------------------------------------------------
  // 3 — "Limpar filtros".
  // ---------------------------------------------------------------------

  it("3a. Limpar filtros com localização conhecida: reseta os 8 filtros, raio volta a 10 km, ordenação volta a 'Mais próximas' e a localização é preservada", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    // Localização conhecida (GPS concedido): ordenação vira "Mais próximas"
    // automaticamente (usuário ainda não escolheu nada).
    await grantGeolocation(SP_LAT, SP_LNG);
    await waitFor(() => {
      expect(screen.getByTestId("explorar-sort-select")).toHaveValue(
        "Distance",
      );
    });

    // Usuário muda raio e ordenação para "Mais recentes" e aplica vários filtros.
    setSelect("explorar-radius-select", "30");
    await waitFor(() => {
      expect(lastListParams().get("radiusKm")).toBe("30");
    });
    setSelect("explorar-sort-select", "Recent");
    await waitFor(() => {
      expect(lastListParams().get("sortBy")).toBe("Recent");
    });

    toggleChip("match-filters-category-Futsal");
    toggleChip("match-filters-level-Recreativo");
    setInput("match-filters-min-age", "18");
    setInput("match-filters-max-age", "40");
    toggleChip("match-filters-is-free");
    toggleChip("match-filters-has-available-slots");
    setInput("match-filters-starts-on-date", "2026-12-20");
    setSelect("match-filters-day-of-week", "Sunday");
    setSelect("match-filters-time-of-day", "Tarde");

    await waitFor(() => {
      expect(lastListParams().get("timeOfDay")).toBe("Tarde");
    });
    expect(lastListParams().get("radiusKm")).toBe("30");
    expect(lastListParams().get("sortBy")).toBe("Recent");

    // Limpar.
    toggleChip("match-filters-clear");

    await waitFor(() => {
      expect(lastListParams().get("sortBy")).toBe("Distance");
    });

    // (a) todos os filtros resetados (estado visual).
    expect(screen.getByTestId("match-filters-category-Futsal")).toHaveAttribute(
      "aria-pressed",
      "false",
    );
    expect(
      screen.getByTestId("match-filters-level-Recreativo"),
    ).toHaveAttribute("aria-pressed", "false");
    expect(screen.getByTestId("match-filters-min-age")).toHaveValue(null);
    expect(screen.getByTestId("match-filters-max-age")).toHaveValue(null);
    expect(screen.getByTestId("match-filters-is-free")).toHaveAttribute(
      "aria-pressed",
      "false",
    );
    expect(
      screen.getByTestId("match-filters-has-available-slots"),
    ).toHaveAttribute("aria-pressed", "false");
    expect(screen.getByTestId("match-filters-starts-on-date")).toHaveValue("");
    expect(screen.getByTestId("match-filters-day-of-week")).toHaveValue("");
    expect(screen.getByTestId("match-filters-time-of-day")).toHaveValue("");

    // (b) raio volta a 10 km; (c) ordenação volta a "Mais próximas";
    // (d) localização preservada (lat/lng continuam na query e o seletor de raio segue visível).
    expect(screen.getByTestId("explorar-radius-select")).toHaveValue("10");
    expect(screen.getByTestId("explorar-sort-select")).toHaveValue("Distance");

    const params = lastListParams();
    expect(params.get("page")).toBe("1");
    expect(params.get("lat")).toBe(SP_LAT_ROUNDED);
    expect(params.get("lng")).toBe(SP_LNG_ROUNDED);
    expect(params.get("radiusKm")).toBe("10");
    expect(params.get("sortBy")).toBe("Distance");
    for (const key of [
      "sportCategoryId",
      "competitionLevelId",
      "minAge",
      "maxAge",
      "isFree",
      "hasAvailableSlots",
      "startsOnDate",
      "dayOfWeek",
      "timeOfDay",
    ]) {
      expect(params.has(key), `${key} deveria ter sido limpo`).toBe(false);
    }
    expect(
      screen.queryByTestId("explorar-location-hint"),
    ).not.toBeInTheDocument();
  });

  it("3b. Limpar filtros sem localização conhecida: reseta os filtros, mantém ordenação em 'Em breve' e não envia lat/lng", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    // Geolocalização negada: nenhuma localização conhecida.
    await failGeolocation(1);
    await screen.findByTestId("explorar-location-hint");

    setSelect("explorar-sort-select", "Availability");
    await waitFor(() => {
      expect(lastListParams().get("sortBy")).toBe("Availability");
    });

    toggleChip("match-filters-category-Society");
    setInput("match-filters-min-age", "21");
    toggleChip("match-filters-has-available-slots");
    setSelect("match-filters-day-of-week", "Friday");

    await waitFor(() => {
      expect(lastListParams().get("dayOfWeek")).toBe("Friday");
    });

    toggleChip("match-filters-clear");

    await waitFor(() => {
      expect(lastListParams().get("page")).toBe("1");
      expect(lastListParams().has("sportCategoryId")).toBe(false);
    });

    expect(screen.getByTestId("explorar-sort-select")).toHaveValue("Soon");
    expect(
      screen.getByTestId("match-filters-category-Society"),
    ).toHaveAttribute("aria-pressed", "false");
    expect(screen.getByTestId("match-filters-min-age")).toHaveValue(null);
    expect(
      screen.getByTestId("match-filters-has-available-slots"),
    ).toHaveAttribute("aria-pressed", "false");
    expect(screen.getByTestId("match-filters-day-of-week")).toHaveValue("");

    const params = lastListParams();
    expect(params.has("lat")).toBe(false);
    expect(params.has("lng")).toBe(false);
    expect(params.has("radiusKm")).toBe(false);
    expect(params.has("sortBy")).toBe(false);
    expect(
      screen.queryByTestId("explorar-radius-select"),
    ).not.toBeInTheDocument();
  });

  // ---------------------------------------------------------------------
  // 4 — reinício de paginação (nunca "append" ao trocar filtro).
  // ---------------------------------------------------------------------

  it("4. aplicar filtro com page=2 já carregada reinicia em page=1 e substitui a lista (não acrescenta)", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      listPage([makeItem({ occurrenceId: OCC_A, name: "Pagina um" })], 1, true);
    handlers[`GET ${LIST_PATH}?page=2`] = () =>
      listPage(
        [makeItem({ occurrenceId: OCC_B, name: "Pagina dois" })],
        2,
        false,
      );
    handlers[`GET ${LIST_PATH}?page=1&sportCategoryId=Futsal`] = () =>
      listPage([makeItem({ occurrenceId: OCC_C, name: "Filtrada" })], 1, false);

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-list");

    fireEvent.click(screen.getByTestId("carregar-mais-button"));
    await waitFor(() => {
      expect(renderedCardIds()).toEqual([
        `match-card-${OCC_A}`,
        `match-card-${OCC_B}`,
      ]);
    });

    const before = listCalls().length;
    toggleChip("match-filters-category-Futsal");

    const params = await waitForNewSearch(before);
    expect(params.get("page")).toBe("1");
    expect(params.get("sportCategoryId")).toBe("Futsal");

    await waitFor(() => {
      expect(renderedCardIds()).toEqual([`match-card-${OCC_C}`]);
    });
    expect(
      screen.queryByText("Pagina um", { selector: "h3" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByText("Pagina dois", { selector: "h3" }),
    ).not.toBeInTheDocument();
    // Nenhuma chamada de página 2 depois da troca de filtro.
    const afterFilter = listCalls().slice(before);
    expect(afterFilter.every(([url]) => !String(url).includes("page=2"))).toBe(
      true,
    );
  });

  // ---------------------------------------------------------------------
  // 5 — estado vazio.
  // ---------------------------------------------------------------------

  it("5a. estado vazio COM localização conhecida: sugere ampliar o raio e mostra 'Limpar filtros'", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    await grantGeolocation(SP_LAT, SP_LNG);
    const empty = await screen.findByTestId("explorar-empty");

    expect(empty).toHaveTextContent(
      "Nenhuma partida encontrada. Tente ampliar o raio ou remover alguns filtros.",
    );
    expect(screen.getByTestId("explorar-empty-clear")).toHaveTextContent(
      "Limpar filtros",
    );
  });

  it("5b. estado vazio SEM localização conhecida: só sugere remover filtros, sem mencionar raio; botão 'Limpar filtros' presente", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    await failGeolocation(1);

    const empty = screen.getByTestId("explorar-empty");
    expect(empty).toHaveTextContent(
      "Nenhuma partida encontrada. Tente remover alguns filtros.",
    );
    expect(empty).not.toHaveTextContent(/raio/i);
    expect(screen.getByTestId("explorar-empty-clear")).toHaveTextContent(
      "Limpar filtros",
    );
  });

  it("5c. botão explorar-empty-clear aciona o mesmo handleClearFilters: reseta filtros e mantém a localização", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    await grantGeolocation(SP_LAT, SP_LNG);
    await screen.findByTestId("explorar-empty");

    toggleChip("match-filters-category-Futsal");
    setInput("match-filters-max-age", "30");
    await waitFor(() => {
      expect(lastListParams().get("sportCategoryId")).toBe("Futsal");
    });

    const before = listCalls().length;
    fireEvent.click(screen.getByTestId("explorar-empty-clear"));

    const params = await waitForNewSearch(before);
    expect(params.get("page")).toBe("1");
    expect(params.has("sportCategoryId")).toBe(false);
    expect(params.has("maxAge")).toBe(false);
    expect(params.get("lat")).toBe(SP_LAT_ROUNDED);
    expect(params.get("lng")).toBe(SP_LNG_ROUNDED);
    expect(params.get("radiusKm")).toBe("10");
    expect(params.get("sortBy")).toBe("Distance");

    expect(screen.getByTestId("match-filters-category-Futsal")).toHaveAttribute(
      "aria-pressed",
      "false",
    );
    expect(screen.getByTestId("match-filters-max-age")).toHaveValue(null);
  });

  it("5d. botão explorar-empty-clear sem localização aciona handleClearFilters: reseta filtros e não envia lat/lng", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    await failGeolocation(1);
    toggleChip("match-filters-level-Campeonato");
    await waitFor(() => {
      expect(lastListParams().get("competitionLevelId")).toBe("Campeonato");
    });

    const before = listCalls().length;
    fireEvent.click(screen.getByTestId("explorar-empty-clear"));

    const params = await waitForNewSearch(before);
    expect(params.get("page")).toBe("1");
    expect(params.has("competitionLevelId")).toBe(false);
    expect(params.has("lat")).toBe(false);
    expect(
      screen.getByTestId("match-filters-level-Campeonato"),
    ).toHaveAttribute("aria-pressed", "false");
  });
});
