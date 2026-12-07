import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import {
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import ExplorarPage from "@/app/explorar/page";

/**
 * Tester, Fatia 2 de `.plans/0007-match-listing-plan.md` (R1–R5, nível de
 * componente): tela `/explorar` — loading, vazio, erro/retry na 1ª página,
 * lista na ordem recebida, campos do card, "carregar mais" (sucesso e falha)
 * e redirecionamento de visitante anônimo.
 *
 * Mesmo padrão de `tests/perfil.test.tsx`: `next/navigation` e
 * `@/lib/auth-context` mockados; `fetch` global mockado com um roteador por
 * `"<METHOD> <path>"` (`apiFetch` chama `fetch` com caminho relativo).
 */

const USER_ID = "11111111-2222-3333-4444-555555555555";
const EMAIL = "maria@example.com";
const LIST_PATH = "/api/v1/matches";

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

// Mutável por teste (o mock é lazy: a fábrica só lê `currentAuth` ao ser chamada).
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

function callsTo(key: string) {
  return fetchCalls().filter(([url, init]) => {
    return `${init?.method ?? "GET"} ${String(url)}` === key;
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
    ...overrides,
  };
}

const OCC_A = "aaaaaaaa-0000-0000-0000-000000000001";
const OCC_B = "bbbbbbbb-0000-0000-0000-000000000002";
const OCC_C = "cccccccc-0000-0000-0000-000000000003";
const OCC_D = "dddddddd-0000-0000-0000-000000000004";

function renderedCardIds(): string[] {
  const list = screen.getByTestId("explorar-list");
  return Array.from(list.querySelectorAll("article")).map(
    (element) => element.getAttribute("data-testid") ?? "",
  );
}

describe("ExplorarPage (/explorar)", () => {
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
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it("1. antes da 1ª página resolver, mostra explorar-loading", () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () => new Promise<Response>(() => {});

    render(<ExplorarPage />);

    expect(screen.getByTestId("explorar-loading")).toBeInTheDocument();
    expect(screen.queryByTestId("explorar-list")).not.toBeInTheDocument();
    expect(screen.queryByTestId("explorar-empty")).not.toBeInTheDocument();
  });

  it("2. 1ª página vazia mostra explorar-empty e não mostra explorar-list", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      jsonResponse({
        items: [],
        page: 1,
        pageSize: 20,
        totalCount: 0,
        hasNextPage: false,
      });

    render(<ExplorarPage />);

    expect(await screen.findByTestId("explorar-empty")).toBeInTheDocument();
    expect(screen.queryByTestId("explorar-list")).not.toBeInTheDocument();
    expect(
      screen.queryByTestId("carregar-mais-button"),
    ).not.toBeInTheDocument();
  });

  it("3. erro na 1ª página mostra explorar-error e o retry refaz a chamada e mostra a lista", async () => {
    let attempts = 0;
    handlers[`GET ${LIST_PATH}?page=1`] = () => {
      attempts += 1;
      if (attempts === 1) {
        return jsonResponse({}, 500);
      }
      return jsonResponse({
        items: [makeItem({ occurrenceId: OCC_A, name: "Pelada A" })],
        page: 1,
        pageSize: 20,
        totalCount: 1,
        hasNextPage: false,
      });
    };

    render(<ExplorarPage />);

    expect(await screen.findByTestId("explorar-error")).toBeInTheDocument();
    expect(screen.queryByTestId("explorar-list")).not.toBeInTheDocument();

    fireEvent.click(screen.getByTestId("explorar-retry"));

    expect(await screen.findByTestId("explorar-list")).toBeInTheDocument();
    expect(screen.queryByTestId("explorar-error")).not.toBeInTheDocument();
    expect(callsTo(`GET ${LIST_PATH}?page=1`)).toHaveLength(2);
    expect(renderedCardIds()).toEqual([`match-card-${OCC_A}`]);
  });

  it("3b. falha de rede na 1ª página também mostra explorar-error", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () => {
      throw new TypeError("Failed to fetch");
    };

    render(<ExplorarPage />);

    expect(await screen.findByTestId("explorar-error")).toBeInTheDocument();
    expect(screen.getByTestId("explorar-retry")).toBeInTheDocument();
  });

  it("4. lista com itens mostra um card por item, na ordem recebida, sem carregar-mais quando hasNextPage=false", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      jsonResponse({
        items: [
          makeItem({ occurrenceId: OCC_B, name: "Segunda na ordem" }),
          makeItem({ occurrenceId: OCC_A, name: "Primeira na ordem" }),
          makeItem({ occurrenceId: OCC_C, name: "Terceira na ordem" }),
        ],
        page: 1,
        pageSize: 20,
        totalCount: 3,
        hasNextPage: false,
      });

    render(<ExplorarPage />);

    expect(await screen.findByTestId("explorar-list")).toBeInTheDocument();
    expect(renderedCardIds()).toEqual([
      `match-card-${OCC_B}`,
      `match-card-${OCC_A}`,
      `match-card-${OCC_C}`,
    ]);
    expect(
      screen.queryByTestId("carregar-mais-button"),
    ).not.toBeInTheDocument();
    expect(screen.queryByTestId("explorar-empty")).not.toBeInTheDocument();
  });

  it("5. campos do card: preço em BRL, vagas, categoria e nível em português; gratuita mostra 'Gratuito'", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      jsonResponse({
        items: [
          makeItem({
            occurrenceId: OCC_A,
            name: "Paga",
            isFree: false,
            pricePerParticipant: 15,
            availableSlots: 6,
            sportCategoryId: "Futsal",
            competitionLevelId: "Recreativo",
          }),
          makeItem({
            occurrenceId: OCC_B,
            name: "Gratuita",
            isFree: true,
            pricePerParticipant: null,
            availableSlots: 4,
            sportCategoryId: "Society",
            competitionLevelId: "Rachao",
          }),
        ],
        page: 1,
        pageSize: 20,
        totalCount: 2,
        hasNextPage: false,
      });

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-list");

    const paid = screen.getByTestId(`match-card-${OCC_A}`);
    const free = screen.getByTestId(`match-card-${OCC_B}`);

    const paidPrice = within(paid).getByTestId("match-card-price");
    expect(paidPrice.textContent).toMatch(/R\$\s?15,00/);

    expect(within(paid).getByTestId("match-card-vagas")).toHaveTextContent("6");
    expect(within(paid).getByTestId("match-card-category")).toHaveTextContent(
      "Futsal",
    );
    expect(within(paid).getByTestId("match-card-level")).toHaveTextContent(
      "Recreativo",
    );
    expect(within(paid).getByTestId("match-card-name")).toHaveTextContent(
      "Paga",
    );

    expect(within(free).getByTestId("match-card-price")).toHaveTextContent(
      "Gratuito",
    );
    expect(
      within(free).getByTestId("match-card-price").textContent,
    ).not.toMatch(/R\$/);
    expect(within(free).getByTestId("match-card-vagas")).toHaveTextContent("4");
    expect(within(free).getByTestId("match-card-category")).toHaveTextContent(
      "Society",
    );
    expect(within(free).getByTestId("match-card-level")).toHaveTextContent(
      "Rachão",
    );
  });

  it("6. carregar mais com sucesso acrescenta a 2ª página sem remover a 1ª e esconde o botão quando hasNextPage=false", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      jsonResponse({
        items: [
          makeItem({ occurrenceId: OCC_A, name: "Pág 1 - A" }),
          makeItem({ occurrenceId: OCC_B, name: "Pág 1 - B" }),
        ],
        page: 1,
        pageSize: 2,
        totalCount: 4,
        hasNextPage: true,
      });
    handlers[`GET ${LIST_PATH}?page=2`] = () =>
      jsonResponse({
        items: [
          makeItem({ occurrenceId: OCC_C, name: "Pág 2 - C" }),
          makeItem({ occurrenceId: OCC_D, name: "Pág 2 - D" }),
        ],
        page: 2,
        pageSize: 2,
        totalCount: 4,
        hasNextPage: false,
      });

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-list");

    fireEvent.click(screen.getByTestId("carregar-mais-button"));

    await waitFor(() => {
      expect(renderedCardIds()).toHaveLength(4);
    });

    expect(renderedCardIds()).toEqual([
      `match-card-${OCC_A}`,
      `match-card-${OCC_B}`,
      `match-card-${OCC_C}`,
      `match-card-${OCC_D}`,
    ]);
    expect(screen.getByTestId(`match-card-${OCC_A}`)).toBeInTheDocument();
    expect(screen.getByTestId(`match-card-${OCC_C}`)).toBeInTheDocument();
    expect(callsTo(`GET ${LIST_PATH}?page=1`)).toHaveLength(1);
    expect(callsTo(`GET ${LIST_PATH}?page=2`)).toHaveLength(1);
    expect(
      screen.queryByTestId("carregar-mais-button"),
    ).not.toBeInTheDocument();
    expect(screen.queryByTestId("carregar-mais-error")).not.toBeInTheDocument();
  });

  it("7. falha ao carregar a 2ª página mantém os itens da 1ª, mostra carregar-mais-error e o retry repete só a página 2", async () => {
    let page2Attempts = 0;
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      jsonResponse({
        items: [
          makeItem({ occurrenceId: OCC_A, name: "Pág 1 - A" }),
          makeItem({ occurrenceId: OCC_B, name: "Pág 1 - B" }),
        ],
        page: 1,
        pageSize: 2,
        totalCount: 4,
        hasNextPage: true,
      });
    handlers[`GET ${LIST_PATH}?page=2`] = () => {
      page2Attempts += 1;
      if (page2Attempts === 1) {
        throw new TypeError("Failed to fetch");
      }
      return jsonResponse({
        items: [makeItem({ occurrenceId: OCC_C, name: "Pág 2 - C" })],
        page: 2,
        pageSize: 2,
        totalCount: 3,
        hasNextPage: false,
      });
    };

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-list");

    fireEvent.click(screen.getByTestId("carregar-mais-button"));

    expect(
      await screen.findByTestId("carregar-mais-error"),
    ).toBeInTheDocument();

    // Itens da 1ª página continuam visíveis; nada de tela de erro cheia.
    expect(screen.getByTestId("explorar-list")).toBeInTheDocument();
    expect(screen.getByTestId(`match-card-${OCC_A}`)).toBeInTheDocument();
    expect(screen.getByTestId(`match-card-${OCC_B}`)).toBeInTheDocument();
    expect(screen.queryByTestId("explorar-error")).not.toBeInTheDocument();
    expect(screen.getByTestId("carregar-mais-retry")).toBeInTheDocument();

    fireEvent.click(screen.getByTestId("carregar-mais-retry"));

    await waitFor(() => {
      expect(renderedCardIds()).toHaveLength(3);
    });
    expect(renderedCardIds()).toEqual([
      `match-card-${OCC_A}`,
      `match-card-${OCC_B}`,
      `match-card-${OCC_C}`,
    ]);

    // O retry repetiu a página 2 (não a 1).
    expect(callsTo(`GET ${LIST_PATH}?page=2`)).toHaveLength(2);
    expect(callsTo(`GET ${LIST_PATH}?page=1`)).toHaveLength(1);
    expect(screen.queryByTestId("carregar-mais-error")).not.toBeInTheDocument();
  });

  it("8. visitante anônimo é redirecionado para /login?redirect=/explorar e não chama a API", async () => {
    currentAuth = { status: "anonymous", user: null, logout: logoutMock };
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      jsonResponse({
        items: [],
        page: 1,
        pageSize: 20,
        totalCount: 0,
        hasNextPage: false,
      });

    render(<ExplorarPage />);

    await waitFor(() => {
      expect(replaceMock).toHaveBeenCalledWith("/login?redirect=/explorar");
    });
    expect(callsTo(`GET ${LIST_PATH}?page=1`)).toHaveLength(0);
  });
});
