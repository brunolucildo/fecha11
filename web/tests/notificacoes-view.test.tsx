import { describe, expect, it, vi, beforeEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import NotificacoesPage from "@/app/notificacoes/page";

/**
 * Spec 0018 (Fatia 4): página `/notificacoes` com o mesmo feed do sino.
 * Anônimo é redirecionado ao login com `redirect=%2Fnotificacoes`; autenticado
 * carrega a página 1 do feed. `useAuth`, `apiFetch` e `next/navigation`
 * mockados.
 */

const pushMock = vi.fn();
const replaceMock = vi.fn();
const apiFetchMock = vi.fn();

type AuthStatus = "loading" | "anonymous" | "authenticated";
let currentStatus: AuthStatus = "authenticated";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: pushMock, replace: replaceMock }),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () =>
    currentStatus === "authenticated"
      ? {
          status: "authenticated",
          user: { id: "u-1", email: "maria@example.com" },
          login: vi.fn(),
          logout: vi.fn(),
        }
      : { status: currentStatus, user: null, login: vi.fn(), logout: vi.fn() },
}));

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetchMock(...args),
}));

const LIST_PAGE_1 = "/api/v1/me/notifications?page=1&pageSize=20";

function json(status: number, body?: unknown): Response {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function item(id: string, overrides: Partial<Record<string, unknown>> = {}) {
  return {
    id,
    type: "MatchRequested",
    text: `Texto ${id}`,
    link: `/matches/m-${id}`,
    createdAt: new Date().toISOString(),
    isRead: false,
    ...overrides,
  };
}

describe("página /notificacoes", () => {
  beforeEach(() => {
    currentStatus = "authenticated";
    apiFetchMock.mockReset();
    pushMock.mockClear();
    replaceMock.mockClear();
  });

  it("anônimo é levado ao login com redirect=%2Fnotificacoes e não consulta o feed", async () => {
    currentStatus = "anonymous";

    render(<NotificacoesPage />);

    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(
        "/login?redirect=%2Fnotificacoes",
      ),
    );
    expect(apiFetchMock).not.toHaveBeenCalled();
    expect(
      screen.queryByRole("heading", { name: "Notificações" }),
    ).not.toBeInTheDocument();
  });

  it("durante o loading da sessão mostra 'Carregando…' e não consulta o feed", () => {
    currentStatus = "loading";

    render(<NotificacoesPage />);

    expect(screen.getByText("Carregando…")).toBeInTheDocument();
    expect(replaceMock).not.toHaveBeenCalled();
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("autenticado carrega a página 1 e lista as notificações", async () => {
    apiFetchMock.mockImplementation(async (path: string) => {
      if (path !== LIST_PAGE_1) {
        throw new Error(`Chamada inesperada no teste: ${path}`);
      }
      return json(200, {
        items: [item("a"), item("b", { isRead: true })],
        unreadCount: 1,
        page: 1,
        pageSize: 20,
        hasNextPage: false,
      });
    });

    render(<NotificacoesPage />);

    expect(
      await screen.findByRole("heading", { name: "Notificações" }),
    ).toBeInTheDocument();
    expect(await screen.findByTestId("notification-item-a")).toHaveAttribute(
      "data-read",
      "false",
    );
    expect(screen.getByTestId("notification-item-b")).toHaveAttribute(
      "data-read",
      "true",
    );
    expect(
      apiFetchMock.mock.calls.filter(([path]) => path === LIST_PAGE_1),
    ).toHaveLength(1);
  });

  it("feed vazio mostra 'Nenhuma notificação ainda.'", async () => {
    apiFetchMock.mockResolvedValue(
      json(200, {
        items: [],
        unreadCount: 0,
        page: 1,
        pageSize: 20,
        hasNextPage: false,
      }),
    );

    render(<NotificacoesPage />);

    expect(await screen.findByTestId("notification-empty")).toHaveTextContent(
      "Nenhuma notificação ainda.",
    );
  });

  it("clicar num item com link interno marca como lido e navega", async () => {
    apiFetchMock.mockImplementation(
      async (path: string, init?: RequestInit) => {
        if (path === LIST_PAGE_1) {
          return json(200, {
            items: [item("a")],
            unreadCount: 1,
            page: 1,
            pageSize: 20,
            hasNextPage: false,
          });
        }
        if (
          path === "/api/v1/me/notifications/a/read" &&
          init?.method === "POST"
        ) {
          return new Response(null, { status: 204 });
        }
        throw new Error(`Chamada inesperada no teste: ${path}`);
      },
    );

    render(<NotificacoesPage />);
    fireEvent.click(await screen.findByTestId("notification-item-a"));

    await waitFor(() => expect(pushMock).toHaveBeenCalledWith("/matches/m-a"));
    expect(screen.getByTestId("notification-item-a")).toHaveAttribute(
      "data-read",
      "true",
    );
  });
});
