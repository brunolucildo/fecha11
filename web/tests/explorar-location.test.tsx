import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import {
  act,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import ExplorarPage from "@/app/explorar/page";
import {
  UNREAD_COUNT_PATH,
  isUnreadCountCall,
} from "./support/notification-bell";

const UNREAD_COUNT_KEY = `GET ${UNREAD_COUNT_PATH}`;

/**
 * Tester, Fatia 2a de `.plans/0008-location-discovery-filters-plan.md`
 * (R1, R2, R4, R11 `distance`, R13): localização do navegador, busca manual
 * por endereço, raio, ordenação "Mais próximas" automática, corrida entre
 * geolocalização e escolhas manuais, respostas fora de ordem e `distanceKm`
 * no card.
 *
 * Mesmo padrão de `tests/explorar.test.tsx` (spec 0007): `next/navigation` e
 * `@/lib/auth-context` mockados; `fetch` global mockado com um roteador por
 * `"<METHOD> <url>"` (`apiFetch` repassa o caminho relativo e as `RequestInit`,
 * incluindo `signal`, direto para `fetch`).
 *
 * Controle de tempo (decisão do Tester): `navigator.geolocation` é um mock
 * cujo `getCurrentPosition` apenas guarda os callbacks; cada teste decide
 * quando (e com qual resultado) a geolocalização "resolve", chamando
 * `grantGeolocation` / `failGeolocation`. Respostas de `fetch` que precisam
 * chegar fora de ordem são `Promise`s controladas (`deferred`).
 */

const USER_ID = "11111111-2222-3333-4444-555555555555";
const EMAIL = "maria@example.com";
const LIST_PATH = "/api/v1/matches";
const SEARCH_LOCATION_KEY = "POST /api/v1/matches/search-location";

const SP_LAT = -23.5505199;
const SP_LNG = -46.6333094;
const SP_LAT_ROUNDED = -23.551;
const SP_LNG_ROUNDED = -46.633;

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

function fetchCalls() {
  return vi.mocked(fetch).mock.calls;
}

/** Chamadas da tela, sem a consulta de unread-count do sino (spec 0018). */
function apiCalls() {
  return fetchCalls().filter(([url]) => !isUnreadCountCall(url));
}

function callsTo(key: string) {
  return fetchCalls().filter(([url, init]) => {
    return `${init?.method ?? "GET"} ${String(url)}` === key;
  });
}

function callsWithLocation() {
  return fetchCalls().filter(([url]) => String(url).includes("lat="));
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

function listPage(items: ReturnType<typeof makeItem>[]) {
  return jsonResponse({
    items,
    page: 1,
    pageSize: 20,
    totalCount: items.length,
    hasNextPage: false,
  });
}

const OCC_A = "aaaaaaaa-0000-0000-0000-000000000001";
const OCC_B = "bbbbbbbb-0000-0000-0000-000000000002";
const OCC_C = "cccccccc-0000-0000-0000-000000000003";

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

// --- Respostas adiáveis ----------------------------------------------------

type Deferred = {
  resolve: (response: Response) => void;
  signal: AbortSignal | null | undefined;
};

function deferred(): {
  promise: Promise<Response>;
  deferredState: Deferred;
} {
  let resolveFn: (response: Response) => void = () => {};
  const promise = new Promise<Response>((resolve) => {
    resolveFn = resolve;
  });
  return {
    promise,
    deferredState: {
      resolve: (response) => resolveFn(response),
      signal: undefined,
    },
  };
}

async function settle(ms = 20) {
  await act(async () => {
    await new Promise((resolve) => setTimeout(resolve, ms));
  });
}

describe("ExplorarPage — localização (spec 0008, Fatia 2a)", () => {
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

    // O sino (spec 0018) consulta o unread-count ao montar; não é chamada da
    // tela, então é respondido aqui e separado em `apiCalls()` nas asserções.
    handlers[UNREAD_COUNT_KEY] = () => jsonResponse({ unreadCount: 0 });

    vi.stubGlobal(
      "fetch",
      vi.fn(async (url: string | URL | Request, init?: RequestInit) => {
        const key = `${init?.method ?? "GET"} ${String(url)}`;
        const handler = handlers[key];
        if (!handler) {
          throw new Error(`Chamada inesperada no teste: ${key}`);
        }
        return handler(init);
      }),
    );
  });

  afterEach(() => {
    removeGeolocation();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  // 9 (R13) — primeira página não espera a geolocalização.
  it("9. estado inicial (R13): a 1ª página é pedida sem lat/lng/sortBy enquanto a geolocalização ainda não respondeu", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      listPage([makeItem({ occurrenceId: OCC_A, name: "Inicial" })]);

    render(<ExplorarPage />);

    expect(await screen.findByTestId("explorar-list")).toBeInTheDocument();

    // A geolocalização foi pedida em paralelo, mas ainda não respondeu.
    expect(geoCalls).toHaveLength(1);
    expect(apiCalls()[0]?.[0]).toBe(`${LIST_PATH}?page=1`);
    expect(callsTo(`GET ${LIST_PATH}?page=1`)).toHaveLength(1);
    expect(apiCalls()).toHaveLength(1);
    expect(
      screen.queryByTestId("explorar-radius-select"),
    ).not.toBeInTheDocument();
    expect(screen.getByTestId("explorar-sort-select")).toHaveValue("Soon");
  });

  // 1 — geolocalização concedida.
  it("1. geolocalização concedida: aplica raio default (10 km), busca com lat/lng arredondados a 3 casas e muda para 'Mais próximas' sem escolha manual", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      listPage([makeItem({ occurrenceId: OCC_A, name: "Inicial" })]);
    handlers[
      `GET ${LIST_PATH}?page=1&lat=${SP_LAT_ROUNDED}&lng=${SP_LNG_ROUNDED}&radiusKm=10&sortBy=Distance`
    ] = () =>
      listPage([
        makeItem({ occurrenceId: OCC_B, name: "Perto", distanceKm: 1.2 }),
      ]);

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-list");

    await grantGeolocation(SP_LAT, SP_LNG);

    expect(
      await screen.findByText("Perto", { selector: "h3" }),
    ).toBeInTheDocument();

    expect(callsWithLocation()).toHaveLength(1);
    expect(
      callsTo(
        `GET ${LIST_PATH}?page=1&lat=${SP_LAT_ROUNDED}&lng=${SP_LNG_ROUNDED}&radiusKm=10&sortBy=Distance`,
      ),
    ).toHaveLength(1);
    expect(screen.getByTestId("explorar-radius-select")).toHaveValue("10");
    expect(screen.getByTestId("explorar-sort-select")).toHaveValue("Distance");
    expect(
      screen.queryByTestId("explorar-location-hint"),
    ).not.toBeInTheDocument();
  });

  it("1b. geolocalização concedida NÃO muda a ordenação se o usuário já tiver escolhido 'Em breve' manualmente (escolha explícita, mesmo sendo o default)", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () => listPage([]);
    handlers[`GET ${LIST_PATH}?page=1&sortBy=Distance`] = () =>
      listPage([makeItem({ occurrenceId: OCC_A, name: "Mais próxima?" })]);
    handlers[
      `GET ${LIST_PATH}?page=1&lat=${SP_LAT_ROUNDED}&lng=${SP_LNG_ROUNDED}&radiusKm=10`
    ] = () => listPage([makeItem({ occurrenceId: OCC_B, name: "Com local" })]);

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    // Usuário escolhe "Mais próximas" e depois "Em breve" (escolha explícita).
    fireEvent.change(screen.getByTestId("explorar-sort-select"), {
      target: { value: "Distance" },
    });
    await screen.findByText("Mais próxima?", { selector: "h3" });
    fireEvent.change(screen.getByTestId("explorar-sort-select"), {
      target: { value: "Soon" },
    });
    await waitFor(() => {
      expect(callsTo(`GET ${LIST_PATH}?page=1`)).toHaveLength(2);
    });

    await grantGeolocation(SP_LAT, SP_LNG);

    await screen.findByText("Com local", { selector: "h3" });
    expect(screen.getByTestId("explorar-sort-select")).toHaveValue("Soon");
    expect(
      callsTo(
        `GET ${LIST_PATH}?page=1&lat=${SP_LAT_ROUNDED}&lng=${SP_LNG_ROUNDED}&radiusKm=10`,
      ),
    ).toHaveLength(1);
    expect(String(callsWithLocation()[0]?.[0])).not.toContain("sortBy");
  });

  // 2 — negada.
  it("2. geolocalização negada (PERMISSION_DENIED): mostra a busca manual em destaque, sem raio nem localização aplicados", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () => listPage([]);

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    await failGeolocation(1);

    const hint = await screen.findByTestId("explorar-location-hint");
    expect(hint).toHaveTextContent(
      "Não foi possível obter sua localização. Busque por um endereço.",
    );
    expect(hint).toHaveClass("font-semibold");

    expect(
      screen.queryByTestId("explorar-radius-select"),
    ).not.toBeInTheDocument();
    expect(callsWithLocation()).toHaveLength(0);
    expect(screen.getByTestId("explorar-sort-select")).toHaveValue("Soon");
    expect(screen.getByTestId("explorar-address-input")).toBeInTheDocument();
  });

  // 3 — indisponível (API ausente ou erro de posição/timeout).
  it("3a. navigator.geolocation ausente: mesmo comportamento da negação (busca manual em destaque)", async () => {
    removeGeolocation();
    handlers[`GET ${LIST_PATH}?page=1`] = () => listPage([]);

    render(<ExplorarPage />);

    const hint = await screen.findByTestId("explorar-location-hint");
    expect(hint).toHaveTextContent(
      "Não foi possível obter sua localização. Busque por um endereço.",
    );
    expect(hint).toHaveClass("font-semibold");
    expect(
      screen.queryByTestId("explorar-radius-select"),
    ).not.toBeInTheDocument();
    expect(callsWithLocation()).toHaveLength(0);
    expect(await screen.findByTestId("explorar-empty")).toBeInTheDocument();
  });

  it.each([
    ["POSITION_UNAVAILABLE (code 2)", 2],
    ["TIMEOUT (code 3)", 3],
  ])(
    "3b. erro de geolocalização %s: mesmo comportamento da negação",
    async (_label, code) => {
      handlers[`GET ${LIST_PATH}?page=1`] = () => listPage([]);

      render(<ExplorarPage />);
      await screen.findByTestId("explorar-empty");

      await failGeolocation(code);

      const hint = await screen.findByTestId("explorar-location-hint");
      expect(hint).toHaveTextContent(
        "Não foi possível obter sua localização. Busque por um endereço.",
      );
      expect(hint).toHaveClass("font-semibold");
      expect(
        screen.queryByTestId("explorar-radius-select"),
      ).not.toBeInTheDocument();
      expect(callsWithLocation()).toHaveLength(0);
    },
  );

  // 4 — erro de geocodificação na busca manual.
  it.each([
    [
      "400 (endereço não encontrado)",
      400,
      "Endereço não encontrado. Tente ser mais específico.",
    ],
    [
      "503 (serviço indisponível)",
      503,
      "Serviço de busca de endereço indisponível no momento. Tente novamente.",
    ],
    [
      "429 (rate limit)",
      429,
      "Muitas buscas em pouco tempo. Aguarde um instante e tente de novo.",
    ],
    [
      "erro de rede",
      "network" as const,
      "Não foi possível buscar esse endereço agora. Tente novamente.",
    ],
  ])(
    "4. busca manual com %s mostra a mensagem correta e não trava a tela",
    async (_label, status, message) => {
      handlers[`GET ${LIST_PATH}?page=1`] = () =>
        listPage([makeItem({ occurrenceId: OCC_A, name: "Lista segue" })]);
      handlers[SEARCH_LOCATION_KEY] = () => {
        if (status === "network") {
          throw new TypeError("Failed to fetch");
        }
        return jsonResponse({ title: "erro" }, status);
      };

      render(<ExplorarPage />);
      await screen.findByTestId("explorar-list");

      fireEvent.change(screen.getByTestId("explorar-address-input"), {
        target: { value: "Rua inexistente, 0" },
      });
      fireEvent.click(screen.getByTestId("explorar-address-submit"));

      const error = await screen.findByTestId("explorar-address-error");
      expect(error).toHaveTextContent(message);
      expect(error).toHaveAttribute("role", "alert");

      // Não trava: botão reabilitado, lista continua visível, sem localização.
      expect(screen.getByTestId("explorar-address-submit")).toBeEnabled();
      expect(screen.getByTestId("explorar-address-submit")).toHaveTextContent(
        "Buscar",
      );
      expect(screen.getByTestId("explorar-list")).toBeInTheDocument();
      expect(
        screen.queryByTestId("explorar-radius-select"),
      ).not.toBeInTheDocument();
      expect(callsTo(SEARCH_LOCATION_KEY)).toHaveLength(1);
      expect(callsWithLocation()).toHaveLength(0);
    },
  );

  // 5 — sucesso da busca manual.
  it("5. busca manual com sucesso: aplica localização arredondada, mostra o seletor de raio e refaz a busca", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () => listPage([]);
    handlers[SEARCH_LOCATION_KEY] = () =>
      jsonResponse({ latitude: -23.5612345, longitude: -46.6558888 });
    handlers[
      `GET ${LIST_PATH}?page=1&lat=-23.561&lng=-46.656&radiusKm=10&sortBy=Distance`
    ] = () =>
      listPage([
        makeItem({
          occurrenceId: OCC_C,
          name: "Perto do endereço",
          distanceKm: 0.8,
        }),
      ]);

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    fireEvent.change(screen.getByTestId("explorar-address-input"), {
      target: { value: "  Av. Paulista, 1000  " },
    });
    fireEvent.click(screen.getByTestId("explorar-address-submit"));

    await screen.findByText("Perto do endereço", { selector: "h3" });

    const postCalls = callsTo(SEARCH_LOCATION_KEY);
    expect(postCalls).toHaveLength(1);
    expect(JSON.parse(String(postCalls[0]?.[1]?.body))).toEqual({
      address: "Av. Paulista, 1000",
    });

    expect(screen.getByTestId("explorar-radius-select")).toHaveValue("10");
    expect(screen.getByTestId("explorar-sort-select")).toHaveValue("Distance");
    expect(
      screen.queryByTestId("explorar-address-error"),
    ).not.toBeInTheDocument();
    expect(
      callsTo(
        `GET ${LIST_PATH}?page=1&lat=-23.561&lng=-46.656&radiusKm=10&sortBy=Distance`,
      ),
    ).toHaveLength(1);
  });

  // 6 — corrida de ordenação.
  it("6a. corrida: usuário escolhe 'Mais próximas' e depois 'Em breve' antes de a geolocalização resolver; ao resolver, a escolha 'Em breve' é preservada", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () => listPage([]);
    handlers[`GET ${LIST_PATH}?page=1&sortBy=Distance`] = () => listPage([]);
    handlers[
      `GET ${LIST_PATH}?page=1&lat=${SP_LAT_ROUNDED}&lng=${SP_LNG_ROUNDED}&radiusKm=10`
    ] = () => listPage([makeItem({ occurrenceId: OCC_A, name: "Após geo" })]);

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    fireEvent.change(screen.getByTestId("explorar-sort-select"), {
      target: { value: "Distance" },
    });
    await waitFor(() => {
      expect(callsTo(`GET ${LIST_PATH}?page=1&sortBy=Distance`)).toHaveLength(
        1,
      );
    });
    fireEvent.change(screen.getByTestId("explorar-sort-select"), {
      target: { value: "Soon" },
    });
    await waitFor(() => {
      expect(callsTo(`GET ${LIST_PATH}?page=1`)).toHaveLength(2);
    });

    // A geolocalização só resolve agora.
    await grantGeolocation(SP_LAT, SP_LNG);

    await screen.findByText("Após geo", { selector: "h3" });

    // A escolha do usuário ("Em breve") não foi sobrescrita por "Mais próximas".
    expect(screen.getByTestId("explorar-sort-select")).toHaveValue("Soon");
    expect(
      callsTo(
        `GET ${LIST_PATH}?page=1&lat=${SP_LAT_ROUNDED}&lng=${SP_LNG_ROUNDED}&radiusKm=10`,
      ),
    ).toHaveLength(1);
    expect(String(callsWithLocation()[0]?.[0])).not.toContain("sortBy");
    // Raio default é aplicado normalmente.
    expect(screen.getByTestId("explorar-radius-select")).toHaveValue("10");
  });

  it("6b. corrida: usuário escolhe 'Mais próximas' antes de a geolocalização resolver; a busca com localização mantém essa ordenação", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () => listPage([]);
    handlers[`GET ${LIST_PATH}?page=1&sortBy=Distance`] = () => listPage([]);
    handlers[
      `GET ${LIST_PATH}?page=1&lat=${SP_LAT_ROUNDED}&lng=${SP_LNG_ROUNDED}&radiusKm=10&sortBy=Distance`
    ] = () =>
      listPage([makeItem({ occurrenceId: OCC_B, name: "Geo com distância" })]);

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    fireEvent.change(screen.getByTestId("explorar-sort-select"), {
      target: { value: "Distance" },
    });
    await waitFor(() => {
      expect(callsTo(`GET ${LIST_PATH}?page=1&sortBy=Distance`)).toHaveLength(
        1,
      );
    });

    await grantGeolocation(SP_LAT, SP_LNG);

    await screen.findByText("Geo com distância", { selector: "h3" });
    expect(screen.getByTestId("explorar-sort-select")).toHaveValue("Distance");
    expect(screen.getByTestId("explorar-radius-select")).toHaveValue("10");
  });

  // 7 — respostas fora de ordem.
  it("7a. respostas fora de ordem: troca de raio em sequência; a resposta antiga (chegando depois) não sobrescreve a mais nova", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () => listPage([]);
    handlers[
      `GET ${LIST_PATH}?page=1&lat=${SP_LAT_ROUNDED}&lng=${SP_LNG_ROUNDED}&radiusKm=10&sortBy=Distance`
    ] = () => listPage([makeItem({ occurrenceId: OCC_A, name: "Raio 10" })]);

    const r20 = deferred();
    const r30 = deferred();
    handlers[
      `GET ${LIST_PATH}?page=1&lat=${SP_LAT_ROUNDED}&lng=${SP_LNG_ROUNDED}&radiusKm=20&sortBy=Distance`
    ] = (init) => {
      r20.deferredState.signal = init?.signal;
      return r20.promise;
    };
    handlers[
      `GET ${LIST_PATH}?page=1&lat=${SP_LAT_ROUNDED}&lng=${SP_LNG_ROUNDED}&radiusKm=30&sortBy=Distance`
    ] = (init) => {
      r30.deferredState.signal = init?.signal;
      return r30.promise;
    };

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    await grantGeolocation(SP_LAT, SP_LNG);
    await screen.findByText("Raio 10", { selector: "h3" });

    fireEvent.change(screen.getByTestId("explorar-radius-select"), {
      target: { value: "20" },
    });
    await waitFor(() => {
      expect(
        callsWithLocation().some(([url]) =>
          String(url).includes("radiusKm=20"),
        ),
      ).toBe(true);
    });
    fireEvent.change(screen.getByTestId("explorar-radius-select"), {
      target: { value: "30" },
    });
    await waitFor(() => {
      expect(
        callsWithLocation().some(([url]) =>
          String(url).includes("radiusKm=30"),
        ),
      ).toBe(true);
    });

    // A busca de 20 km foi abortada quando a de 30 km começou.
    expect(r20.deferredState.signal?.aborted).toBe(true);

    // Chega primeiro a resposta da mais nova (30 km)...
    await act(async () => {
      r30.deferredState.resolve(
        listPage([makeItem({ occurrenceId: OCC_C, name: "Raio 30 (novo)" })]),
      );
    });
    await screen.findByText("Raio 30 (novo)", { selector: "h3" });

    // ...e depois a resposta antiga (20 km), que não pode sobrescrever.
    await act(async () => {
      r20.deferredState.resolve(
        listPage([makeItem({ occurrenceId: OCC_B, name: "Raio 20 (antigo)" })]),
      );
    });
    await settle();

    expect(renderedCardIds()).toEqual([`match-card-${OCC_C}`]);
    expect(screen.queryByText("Raio 20 (antigo)")).not.toBeInTheDocument();
    expect(screen.getByTestId("explorar-radius-select")).toHaveValue("30");
  });

  it("7b. geolocalização que resolve depois de uma busca manual já aplicada é descartada (não sobrescreve a localização escolhida)", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () => listPage([]);
    handlers[SEARCH_LOCATION_KEY] = () =>
      jsonResponse({ latitude: -23.1, longitude: -46.2 });
    handlers[
      `GET ${LIST_PATH}?page=1&lat=-23.1&lng=-46.2&radiusKm=10&sortBy=Distance`
    ] = () => listPage([makeItem({ occurrenceId: OCC_A, name: "Manual" })]);

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    fireEvent.change(screen.getByTestId("explorar-address-input"), {
      target: { value: "Centro" },
    });
    fireEvent.click(screen.getByTestId("explorar-address-submit"));
    await screen.findByText("Manual", { selector: "h3" });

    // GPS resolve tardiamente, com outra coordenada.
    await grantGeolocation(-22.9, -43.2);
    await settle();

    expect(
      callsTo(
        `GET ${LIST_PATH}?page=1&lat=-22.9&lng=-43.2&radiusKm=10&sortBy=Distance`,
      ),
    ).toHaveLength(0);
    expect(
      callsTo(
        `GET ${LIST_PATH}?page=1&lat=-23.1&lng=-46.2&radiusKm=10&sortBy=Distance`,
      ),
    ).toHaveLength(1);
    expect(renderedCardIds()).toEqual([`match-card-${OCC_A}`]);
  });

  // 8 — distanceKm no card.
  it("8. distanceKm: item com distância mostra 'X,X km' (pt-BR); item com distanceKm null não renderiza o elemento", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      listPage([
        makeItem({
          occurrenceId: OCC_A,
          name: "Com distância",
          distanceKm: 3.456,
        }),
        makeItem({
          occurrenceId: OCC_B,
          name: "Sem distância",
          distanceKm: null,
        }),
      ]);

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-list");

    const withDistance = screen.getByTestId(`match-card-${OCC_A}`);
    const withoutDistance = screen.getByTestId(`match-card-${OCC_B}`);

    expect(
      within(withDistance).getByTestId("match-card-distance"),
    ).toHaveTextContent(/^3,5 km$/);
    expect(
      within(withoutDistance).queryByTestId("match-card-distance"),
    ).not.toBeInTheDocument();
  });

  it("corrida com a 1ª página: geolocalização concedida antes de a 1ª página resolver não deixa a lista presa em 'Carregando'", async () => {
    let resolveFirst: (response: Response) => void = () => {};
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      new Promise<Response>((resolve) => {
        resolveFirst = resolve;
      });
    handlers[
      `GET ${LIST_PATH}?page=1&lat=${SP_LAT_ROUNDED}&lng=${SP_LNG_ROUNDED}&radiusKm=10&sortBy=Distance`
    ] = () =>
      listPage([
        makeItem({ occurrenceId: OCC_A, name: "Só a com localização" }),
      ]);

    render(<ExplorarPage />);
    expect(screen.getByTestId("explorar-loading")).toBeInTheDocument();

    await grantGeolocation(SP_LAT, SP_LNG);
    await screen.findByText("Só a com localização", { selector: "h3" });

    // A 1ª página sem localização chega depois e é descartada.
    await act(async () => {
      resolveFirst(
        listPage([makeItem({ occurrenceId: OCC_B, name: "Antiga" })]),
      );
    });
    await settle();

    expect(renderedCardIds()).toEqual([`match-card-${OCC_A}`]);
    expect(screen.queryByText("Antiga")).not.toBeInTheDocument();
  });
});
