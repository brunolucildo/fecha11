import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import {
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import ExplorarPage from "@/app/explorar/page";
import { getAccessToken, setAccessToken } from "@/lib/session";

/**
 * Tester, Fatia 2 de `.plans/0007-match-listing-plan.md` (R1–R5, nível de
 * componente): tela `/explorar` — loading, vazio, erro/retry na 1ª página,
 * lista na ordem recebida, campos do card, "carregar mais" (sucesso e falha)
 * e visitante anônimo vendo a lista sem redirect (spec 0031).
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

// Conta as chamadas de `markAnonymous` (queda da sessão no meio da tela).
let markAnonymousCalls = 0;

// Espelha o `AuthProvider` real: `markAnonymous` é estável entre renders e,
// ao ser chamado, troca o estado e re-renderiza a tela (useSyncExternalStore).
vi.mock("@/lib/auth-context", async () => {
  const React = await import("react");
  const listeners = new Set<() => void>();
  const subscribe = (listener: () => void) => {
    listeners.add(listener);
    return () => {
      listeners.delete(listener);
    };
  };
  const markAnonymous = () => {
    markAnonymousCalls += 1;
    currentAuth = { status: "anonymous", user: null, logout: logoutMock };
    for (const listener of listeners) {
      listener();
    }
  };
  return {
    useAuth: () => {
      const snapshot = React.useSyncExternalStore(subscribe, () => currentAuth);
      return { ...snapshot, markAnonymous };
    },
  };
});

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
    markAnonymousCalls = 0;
    setAccessToken(null);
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
    setAccessToken(null);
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

  it("7b. 429 em 'carregar mais' mostra a mensagem de limite, mantém a 1ª página e o retry repete a 2ª", async () => {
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
    let page2Attempts = 0;
    handlers[`GET ${LIST_PATH}?page=2`] = () => {
      page2Attempts += 1;
      if (page2Attempts === 1) {
        return jsonResponse({ title: "Too Many Requests" }, 429);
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

    const alert = await screen.findByTestId("carregar-mais-error");
    expect(alert).toHaveTextContent(
      "Muitas buscas em pouco tempo. Aguarde um instante e tente de novo.",
    );
    expect(alert).not.toHaveTextContent("Não foi possível carregar");
    expect(screen.queryByTestId("explorar-error")).not.toBeInTheDocument();
    expect(screen.getByTestId(`match-card-${OCC_A}`)).toBeInTheDocument();
    expect(screen.getByTestId(`match-card-${OCC_B}`)).toBeInTheDocument();

    fireEvent.click(screen.getByTestId("carregar-mais-retry"));

    await waitFor(() => {
      expect(renderedCardIds()).toHaveLength(3);
    });
    expect(callsTo(`GET ${LIST_PATH}?page=2`)).toHaveLength(2);
    expect(callsTo(`GET ${LIST_PATH}?page=1`)).toHaveLength(1);
  });

  it("8. visitante anônimo vê a lista (sem redirect) e a API é chamada sem Authorization", async () => {
    currentAuth = { status: "anonymous", user: null, logout: logoutMock };
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      jsonResponse({
        items: [makeItem({ occurrenceId: OCC_A, name: "Pelada pública" })],
        page: 1,
        pageSize: 20,
        totalCount: 1,
        hasNextPage: false,
      });

    render(<ExplorarPage />);

    await waitFor(() => {
      expect(renderedCardIds()).toEqual([`match-card-${OCC_A}`]);
    });
    expect(replaceMock).not.toHaveBeenCalled();
    // Sem token em memória (estado real de um visitante), a chamada sai sem
    // Authorization, sem 401 e, portanto, sem nenhuma tentativa de refresh.
    expect(getAccessToken()).toBeNull();
    const calls = callsTo(`GET ${LIST_PATH}?page=1`);
    expect(calls).toHaveLength(1);
    const headers = new Headers(calls[0][1]?.headers);
    expect(headers.get("Authorization")).toBeNull();
    expect(callsTo("POST /api/v1/auth/refresh")).toHaveLength(0);
    expect(markAnonymousCalls).toBe(0);
  });

  it("8b. anônimo não vê 'Minhas partidas' nem 'Minha turma', e a requisição não leva fromMyGroups", async () => {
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
    await screen.findByTestId("explorar-empty");

    expect(
      screen.queryByTestId("explorar-minhas-partidas-link"),
    ).not.toBeInTheDocument();
    expect(screen.queryByText("Minhas partidas")).toBeNull();
    expect(
      screen.queryByTestId("match-filters-from-my-groups"),
    ).not.toBeInTheDocument();
    expect(screen.queryByText("Minha turma")).toBeNull();
    for (const [url] of fetchCalls()) {
      expect(String(url)).not.toContain("fromMyGroups");
    }
  });

  it("8c. logado continua vendo 'Minhas partidas' e 'Minha turma'", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      jsonResponse({
        items: [],
        page: 1,
        pageSize: 20,
        totalCount: 0,
        hasNextPage: false,
      });

    render(<ExplorarPage />);
    await screen.findByTestId("explorar-empty");

    expect(
      screen.getByTestId("explorar-minhas-partidas-link"),
    ).toBeInTheDocument();
    expect(
      screen.getByTestId("match-filters-from-my-groups"),
    ).toBeInTheDocument();
  });

  it("9. 429 na 1ª página mostra a mensagem de limite e o botão 'Tentar de novo' refaz a chamada", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      jsonResponse({ title: "Too Many Requests" }, 429);

    render(<ExplorarPage />);

    const alert = await screen.findByTestId("explorar-error");
    expect(alert).toHaveTextContent(
      "Muitas buscas em pouco tempo. Aguarde um instante e tente de novo.",
    );
    expect(alert).not.toHaveTextContent("Não foi possível carregar");

    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      jsonResponse({
        items: [],
        page: 1,
        pageSize: 20,
        totalCount: 0,
        hasNextPage: false,
      });
    fireEvent.click(
      within(alert).getByRole("button", { name: "Tentar de novo" }),
    );

    expect(await screen.findByTestId("explorar-empty")).toBeInTheDocument();
    expect(screen.queryByTestId("explorar-error")).not.toBeInTheDocument();
    expect(callsTo(`GET ${LIST_PATH}?page=1`)).toHaveLength(2);
  });

  it("9b. erro 500 na 1ª página mostra a mensagem genérica, não a de limite", async () => {
    handlers[`GET ${LIST_PATH}?page=1`] = () =>
      jsonResponse({ title: "Erro" }, 500);

    render(<ExplorarPage />);

    const alert = await screen.findByTestId("explorar-error");
    expect(alert).toHaveTextContent(
      "Não foi possível carregar as partidas agora. Tente novamente.",
    );
    expect(alert).not.toHaveTextContent("Muitas buscas");
  });

  it("10. logado cuja renovação falha (401 com token nulo) refaz a lista sem token, como anônimo", async () => {
    // O logado perdeu a sessão de verdade: há um token em memória, a 1ª chamada
    // leva `Bearer tok`, a renovação falha (401) e o `apiFetch` zera o token.
    // Então `apiFetchOrAnonymous` marca a sessão como anônima e refaz a mesma
    // chamada uma vez, sem Authorization.
    setAccessToken("tok");
    handlers[`POST /api/v1/auth/refresh`] = () =>
      jsonResponse({ title: "Unauthorized" }, 401);
    let attempt = 0;
    handlers[`GET ${LIST_PATH}?page=1`] = () => {
      attempt += 1;
      if (attempt === 1) {
        return jsonResponse({ title: "Unauthorized" }, 401);
      }
      return jsonResponse({
        items: [makeItem({ occurrenceId: OCC_A, name: "Pelada" })],
        page: 1,
        pageSize: 20,
        totalCount: 1,
        hasNextPage: false,
      });
    };

    render(<ExplorarPage />);

    await waitFor(() => {
      expect(renderedCardIds()).toEqual([`match-card-${OCC_A}`]);
    });
    const calls = callsTo(`GET ${LIST_PATH}?page=1`);
    expect(calls).toHaveLength(2);
    expect(new Headers(calls[0][1]?.headers).get("Authorization")).toBe(
      "Bearer tok",
    );
    expect(new Headers(calls[1][1]?.headers).get("Authorization")).toBeNull();

    // A renovação foi tentada exatamente uma vez e falhou.
    expect(callsTo("POST /api/v1/auth/refresh")).toHaveLength(1);
    expect(getAccessToken()).toBeNull();

    // Queda para anônimo efetiva: markAnonymous chamado, sem "Minha turma" nem
    // "Minhas partidas" na tela.
    expect(markAnonymousCalls).toBe(1);
    expect(currentAuth.status).toBe("anonymous");
    expect(
      screen.queryByTestId("explorar-minhas-partidas-link"),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByTestId("match-filters-from-my-groups"),
    ).not.toBeInTheDocument();
    expect(screen.queryByText("Minha turma")).toBeNull();
  });
});
