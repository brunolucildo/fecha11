import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import {
  act,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { NotificationBell } from "@/components/notification-bell";

/**
 * Spec 0018 (Fatia 4): sino de notificações, popover com o feed, marcar como
 * lida (item e "todas"), "Carregar mais", polling (60 s, foco da aba, aba
 * oculta, parada após 401/403 e cleanup). `useAuth`, `apiFetch` (módulo
 * `@/lib/session`) e `next/navigation` são mockados; sem back-end real.
 */

const UNREAD_PATH = "/api/v1/me/notifications/unread-count";
const LIST_PAGE_1 = "/api/v1/me/notifications?page=1&pageSize=20";
const LIST_PAGE_2 = "/api/v1/me/notifications?page=2&pageSize=20";

const pushMock = vi.fn();
const apiFetchMock = vi.fn();

type AuthValue =
  | { status: "loading"; user: null; login: () => void; logout: () => void }
  | { status: "anonymous"; user: null; login: () => void; logout: () => void }
  | {
      status: "authenticated";
      user: { id: string; email: string };
      login: () => void;
      logout: () => void;
    };

let currentAuth: AuthValue;

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: pushMock, replace: vi.fn() }),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => currentAuth,
}));

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetchMock(...args),
}));

const AUTHENTICATED: AuthValue = {
  status: "authenticated",
  user: { id: "u-1", email: "maria@example.com" },
  login: vi.fn(),
  logout: vi.fn(),
};

type Handler = (init?: RequestInit) => Response | Promise<Response>;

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

function listPage(
  items: ReturnType<typeof item>[],
  options: { unreadCount: number; hasNextPage?: boolean; page?: number },
) {
  return {
    items,
    unreadCount: options.unreadCount,
    page: options.page ?? 1,
    pageSize: 20,
    hasNextPage: options.hasNextPage ?? false,
  };
}

/** Roteia `apiFetch` por "MÉTODO path"; chamada não prevista falha o teste. */
function routeApi(routes: Record<string, Handler>) {
  apiFetchMock.mockImplementation(async (path: string, init?: RequestInit) => {
    const key = `${init?.method ?? "GET"} ${path}`;
    const handler = routes[key];
    if (!handler) {
      throw new Error(`Chamada inesperada no teste: ${key}`);
    }
    return handler(init);
  });
}

function callsTo(key: string) {
  return apiFetchMock.mock.calls.filter(
    ([path, init]) =>
      `${(init as RequestInit | undefined)?.method ?? "GET"} ${String(path)}` ===
      key,
  );
}

function bellButton(name: string) {
  return screen.getByRole("button", { name });
}

async function openPopover() {
  fireEvent.click(screen.getByTestId("notification-bell"));
  await screen.findByTestId("notification-popover");
}

function setHidden(hidden: boolean) {
  Object.defineProperty(document, "hidden", {
    configurable: true,
    get: () => hidden,
  });
}

describe("NotificationBell", () => {
  beforeEach(() => {
    currentAuth = AUTHENTICATED;
    apiFetchMock.mockReset();
    pushMock.mockClear();
    setHidden(false);
  });

  afterEach(() => {
    vi.useRealTimers();
    // Remove o override de `document.hidden` (volta ao getter do protótipo).
    delete (document as unknown as { hidden?: boolean }).hidden;
  });

  describe("autenticação", () => {
    it("não renderiza e não consulta a API para usuário anônimo", () => {
      currentAuth = {
        status: "anonymous",
        user: null,
        login: vi.fn(),
        logout: vi.fn(),
      };
      routeApi({});

      render(<NotificationBell />);

      expect(screen.queryByTestId("notification-bell")).not.toBeInTheDocument();
      expect(apiFetchMock).not.toHaveBeenCalled();
    });

    it("não renderiza durante o loading da sessão", () => {
      currentAuth = {
        status: "loading",
        user: null,
        login: vi.fn(),
        logout: vi.fn(),
      };
      routeApi({});

      render(<NotificationBell />);

      expect(screen.queryByTestId("notification-bell")).not.toBeInTheDocument();
      expect(apiFetchMock).not.toHaveBeenCalled();
    });
  });

  describe("contagem e aria-label", () => {
    it("consulta unread-count ao montar e mostra a contagem", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 3 }),
      });

      render(<NotificationBell />);

      expect(
        await screen.findByTestId("notification-bell-count"),
      ).toHaveTextContent("3");
      expect(bellButton("Notificações, 3 não lidas")).toBeInTheDocument();
      expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(1);
    });

    it("uma não lida: aria-label singular 'Notificações, 1 não lida'", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 1 }),
      });

      render(<NotificationBell />);

      expect(
        await screen.findByTestId("notification-bell-count"),
      ).toHaveTextContent("1");
      expect(bellButton("Notificações, 1 não lida")).toBeInTheDocument();
    });

    it("sem não lidas: aria-label 'Notificações' e sem badge", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 0 }),
      });

      render(<NotificationBell />);

      await waitFor(() =>
        expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(1),
      );
      expect(bellButton("Notificações")).toBeInTheDocument();
      expect(
        screen.queryByTestId("notification-bell-count"),
      ).not.toBeInTheDocument();
    });

    it("badge mostra 99 no limite e '99+' acima", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 99 }),
      });
      const { unmount } = render(<NotificationBell />);
      expect(
        await screen.findByTestId("notification-bell-count"),
      ).toHaveTextContent(/^99$/);
      unmount();

      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 150 }),
      });
      render(<NotificationBell />);
      expect(
        await screen.findByTestId("notification-bell-count"),
      ).toHaveTextContent(/^99\+$/);
      expect(bellButton("Notificações, 150 não lidas")).toBeInTheDocument();
    });

    it("falha de rede no unread-count mantém o sino com contagem zero", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => {
          throw new TypeError("network down");
        },
      });

      render(<NotificationBell />);

      await waitFor(() =>
        expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(1),
      );
      expect(bellButton("Notificações")).toBeInTheDocument();
    });
  });

  describe("polling", () => {
    it("busca ao montar, a cada 60 s, e ao voltar o foco da aba", async () => {
      vi.useFakeTimers();
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 1 }),
      });

      render(<NotificationBell />);
      expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(1);

      await act(async () => {
        await vi.advanceTimersByTimeAsync(59_999);
      });
      expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(1);

      await act(async () => {
        await vi.advanceTimersByTimeAsync(1);
      });
      expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(2);

      await act(async () => {
        document.dispatchEvent(new Event("visibilitychange"));
        await Promise.resolve();
      });
      expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(3);
    });

    it("não consulta com a aba oculta (intervalo e visibilitychange)", async () => {
      vi.useFakeTimers();
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 1 }),
      });

      render(<NotificationBell />);
      expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(1);

      setHidden(true);
      await act(async () => {
        await vi.advanceTimersByTimeAsync(120_000);
        document.dispatchEvent(new Event("visibilitychange"));
        await Promise.resolve();
      });

      expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(1);
    });

    it("para após 401/403 repetidos e não consulta mais", async () => {
      vi.useFakeTimers();
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(401),
      });

      render(<NotificationBell />);
      await act(async () => {
        await Promise.resolve();
      });
      expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(1);

      // Segunda falha de autenticação consecutiva: o polling para.
      await act(async () => {
        document.dispatchEvent(new Event("visibilitychange"));
        await Promise.resolve();
      });
      expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(2);

      await act(async () => {
        await vi.advanceTimersByTimeAsync(180_000);
        document.dispatchEvent(new Event("visibilitychange"));
        await Promise.resolve();
      });
      expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(2);
    });

    it("faz cleanup ao desmontar: sem timer nem listener de foco", async () => {
      vi.useFakeTimers();
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 0 }),
      });

      const { unmount } = render(<NotificationBell />);
      expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(1);

      unmount();

      await act(async () => {
        await vi.advanceTimersByTimeAsync(180_000);
        document.dispatchEvent(new Event("visibilitychange"));
        await Promise.resolve();
      });
      expect(callsTo(`GET ${UNREAD_PATH}`)).toHaveLength(1);
    });
  });

  describe("popover e feed", () => {
    it("abrir o popover recarrega a página 1 do feed", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 2 }),
        [`GET ${LIST_PAGE_1}`]: () =>
          json(
            200,
            listPage([item("a"), item("b", { isRead: true })], {
              unreadCount: 2,
            }),
          ),
      });

      render(<NotificationBell />);
      await screen.findByTestId("notification-bell-count");
      expect(callsTo(`GET ${LIST_PAGE_1}`)).toHaveLength(0);

      await openPopover();

      expect(
        await screen.findByTestId("notification-item-a"),
      ).toBeInTheDocument();
      expect(callsTo(`GET ${LIST_PAGE_1}`)).toHaveLength(1);
    });

    it("mostra o estado de carregamento enquanto o feed não chega", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 0 }),
        [`GET ${LIST_PAGE_1}`]: () => new Promise<Response>(() => {}),
      });

      render(<NotificationBell />);
      await openPopover();

      expect(await screen.findByTestId("notification-loading")).toHaveAttribute(
        "aria-busy",
        "true",
      );
    });

    it("feed vazio mostra 'Nenhuma notificação ainda.'", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 0 }),
        [`GET ${LIST_PAGE_1}`]: () =>
          json(200, listPage([], { unreadCount: 0 })),
      });

      render(<NotificationBell />);
      await openPopover();

      expect(await screen.findByTestId("notification-empty")).toHaveTextContent(
        "Nenhuma notificação ainda.",
      );
    });

    it("erro ao carregar mostra alerta e 'Tentar de novo' recarrega", async () => {
      let attempts = 0;
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 1 }),
        [`GET ${LIST_PAGE_1}`]: () => {
          attempts += 1;
          return attempts === 1
            ? json(500)
            : json(200, listPage([item("a")], { unreadCount: 1 }));
        },
      });

      render(<NotificationBell />);
      await openPopover();

      expect(await screen.findByTestId("notification-error")).toHaveAttribute(
        "role",
        "alert",
      );

      fireEvent.click(screen.getByTestId("notification-retry"));

      expect(
        await screen.findByTestId("notification-item-a"),
      ).toBeInTheDocument();
      expect(
        screen.queryByTestId("notification-error"),
      ).not.toBeInTheDocument();
    });

    it("itens não lidos são destacados com 'não lida' (sr-only); lidos não", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 1 }),
        [`GET ${LIST_PAGE_1}`]: () =>
          json(
            200,
            listPage([item("a"), item("b", { isRead: true })], {
              unreadCount: 1,
            }),
          ),
      });

      render(<NotificationBell />);
      await openPopover();

      const unread = await screen.findByTestId("notification-item-a");
      const read = screen.getByTestId("notification-item-b");

      expect(unread).toHaveAttribute("data-read", "false");
      expect(within(unread).getByText("não lida")).toBeInTheDocument();
      expect(read).toHaveAttribute("data-read", "true");
      expect(within(read).queryByText("não lida")).not.toBeInTheDocument();
    });

    it("'Carregar mais' acrescenta a página 2 sem duplicar itens por id", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 2 }),
        [`GET ${LIST_PAGE_1}`]: () =>
          json(
            200,
            listPage([item("a"), item("b")], {
              unreadCount: 2,
              hasNextPage: true,
            }),
          ),
        [`GET ${LIST_PAGE_2}`]: () =>
          json(
            200,
            listPage([item("b"), item("c")], {
              unreadCount: 2,
              page: 2,
            }),
          ),
      });

      render(<NotificationBell />);
      await openPopover();
      await screen.findByTestId("notification-item-a");

      fireEvent.click(screen.getByTestId("notification-load-more"));

      expect(
        await screen.findByTestId("notification-item-c"),
      ).toBeInTheDocument();
      const list = screen.getByTestId("notification-popover");
      expect(
        list.querySelectorAll('[data-testid^="notification-item-"]'),
      ).toHaveLength(3);
      expect(
        screen.queryByTestId("notification-load-more"),
      ).not.toBeInTheDocument();
    });

    it("reabrir o popover (reload) durante 'Carregar mais' não deixa o botão preso em 'Carregando…'", async () => {
      let releasePage2: (response: Response) => void = () => {};
      let page2Calls = 0;
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 2 }),
        [`GET ${LIST_PAGE_1}`]: () =>
          json(
            200,
            listPage([item("a"), item("b")], {
              unreadCount: 2,
              hasNextPage: true,
            }),
          ),
        [`GET ${LIST_PAGE_2}`]: () => {
          page2Calls += 1;
          if (page2Calls === 1) {
            // Primeira tentativa fica pendente até o teste liberar a resposta.
            return new Promise<Response>((resolve) => {
              releasePage2 = resolve;
            });
          }
          return json(200, listPage([item("c")], { unreadCount: 2, page: 2 }));
        },
      });

      render(<NotificationBell />);
      await openPopover();
      await screen.findByTestId("notification-item-a");

      fireEvent.click(screen.getByTestId("notification-load-more"));
      const loadMoreButton = screen.getByTestId("notification-load-more");
      expect(loadMoreButton).toHaveTextContent("Carregando…");

      // Fecha e reabre o popover: dispara reload (página 1) enquanto a página 2 está pendente.
      fireEvent.click(screen.getByTestId("notification-bell"));
      await waitFor(() =>
        expect(
          screen.queryByTestId("notification-popover"),
        ).not.toBeInTheDocument(),
      );
      fireEvent.click(screen.getByTestId("notification-bell"));
      await screen.findByTestId("notification-popover");
      await waitFor(() =>
        expect(callsTo(`GET ${LIST_PAGE_1}`).length).toBeGreaterThanOrEqual(2),
      );

      // O botão volta a "Carregar mais" (não fica preso em "Carregando…").
      await waitFor(() =>
        expect(screen.getByTestId("notification-load-more")).toHaveTextContent(
          "Carregar mais",
        ),
      );
      expect(screen.getByTestId("notification-load-more")).toBeEnabled();

      // A resposta tardia da página 2 (de antes do reload) não pode quebrar o feed.
      await act(async () => {
        releasePage2(
          json(200, listPage([item("z")], { unreadCount: 2, page: 2 })),
        );
      });
      expect(
        screen.queryByTestId("notification-item-z"),
      ).not.toBeInTheDocument();

      // E o botão continua funcionando.
      fireEvent.click(screen.getByTestId("notification-load-more"));
      expect(
        await screen.findByTestId("notification-item-c"),
      ).toBeInTheDocument();
      expect(callsTo(`GET ${LIST_PAGE_2}`)).toHaveLength(2);
    });

    it("'Ver todas' aponta para /notificacoes", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 0 }),
        [`GET ${LIST_PAGE_1}`]: () =>
          json(200, listPage([], { unreadCount: 0 })),
      });

      render(<NotificationBell />);
      await openPopover();

      expect(screen.getByTestId("notification-see-all")).toHaveAttribute(
        "href",
        "/notificacoes",
      );
    });
  });

  describe("marcar como lida ao clicar", () => {
    it("POST ok: contagem -1, item lido e navega para o link interno", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 2 }),
        [`GET ${LIST_PAGE_1}`]: () =>
          json(200, listPage([item("a"), item("b")], { unreadCount: 2 })),
        "POST /api/v1/me/notifications/a/read": () =>
          new Response(null, { status: 204 }),
      });

      render(<NotificationBell />);
      await screen.findByTestId("notification-bell-count");
      await openPopover();

      fireEvent.click(await screen.findByTestId("notification-item-a"));

      await waitFor(() =>
        expect(pushMock).toHaveBeenCalledWith("/matches/m-a"),
      );
      expect(screen.getByTestId("notification-bell-count")).toHaveTextContent(
        "1",
      );
      // Navegar fecha o popover (onNavigate), então o item sai do DOM.
      expect(
        screen.queryByTestId("notification-item-a"),
      ).not.toBeInTheDocument();
    });

    it.each([["//evil.example/x"], ["http://evil.example/x"]])(
      "link '%s' é marcado como lido mas NÃO é seguido",
      async (link) => {
        routeApi({
          [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 1 }),
          [`GET ${LIST_PAGE_1}`]: () =>
            json(200, listPage([item("a", { link })], { unreadCount: 1 })),
          "POST /api/v1/me/notifications/a/read": () =>
            new Response(null, { status: 204 }),
        });

        render(<NotificationBell />);
        await openPopover();

        fireEvent.click(await screen.findByTestId("notification-item-a"));

        await waitFor(() =>
          expect(screen.getByTestId("notification-item-a")).toHaveAttribute(
            "data-read",
            "true",
          ),
        );
        expect(pushMock).not.toHaveBeenCalled();
      },
    );

    it("POST falha: mostra erro, mantém não lida, não navega e não muda a contagem", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 2 }),
        [`GET ${LIST_PAGE_1}`]: () =>
          json(200, listPage([item("a")], { unreadCount: 2 })),
        "POST /api/v1/me/notifications/a/read": () => json(500),
      });

      render(<NotificationBell />);
      await screen.findByTestId("notification-bell-count");
      await openPopover();

      fireEvent.click(await screen.findByTestId("notification-item-a"));

      expect(
        await screen.findByTestId("notification-action-error"),
      ).toHaveTextContent("Não deu para marcar como lida. Tente de novo.");
      expect(screen.getByTestId("notification-item-a")).toHaveAttribute(
        "data-read",
        "false",
      );
      expect(pushMock).not.toHaveBeenCalled();
      expect(screen.getByTestId("notification-bell-count")).toHaveTextContent(
        "2",
      );
    });
  });

  describe("marcar todas como lidas", () => {
    it("ok: zera a contagem, remove o badge e marca todos como lidos", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 2 }),
        [`GET ${LIST_PAGE_1}`]: () =>
          json(200, listPage([item("a"), item("b")], { unreadCount: 2 })),
        "POST /api/v1/me/notifications/read-all": () =>
          new Response(null, { status: 204 }),
      });

      render(<NotificationBell />);
      await screen.findByTestId("notification-bell-count");
      await openPopover();
      await screen.findByTestId("notification-item-a");

      fireEvent.click(screen.getByTestId("notification-read-all"));

      await waitFor(() =>
        expect(
          screen.queryByTestId("notification-bell-count"),
        ).not.toBeInTheDocument(),
      );
      expect(bellButton("Notificações")).toBeInTheDocument();
      expect(screen.getByTestId("notification-item-a")).toHaveAttribute(
        "data-read",
        "true",
      );
      expect(screen.getByTestId("notification-item-b")).toHaveAttribute(
        "data-read",
        "true",
      );
      expect(screen.getByTestId("notification-read-all")).toBeDisabled();
    });

    it("falha: mostra erro, mantém contagem e itens não lidos", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 2 }),
        [`GET ${LIST_PAGE_1}`]: () =>
          json(200, listPage([item("a"), item("b")], { unreadCount: 2 })),
        "POST /api/v1/me/notifications/read-all": () => json(500),
      });

      render(<NotificationBell />);
      await screen.findByTestId("notification-bell-count");
      await openPopover();
      await screen.findByTestId("notification-item-a");

      fireEvent.click(screen.getByTestId("notification-read-all"));

      expect(
        await screen.findByTestId("notification-action-error"),
      ).toHaveTextContent(
        "Não deu para marcar todas como lidas. Tente de novo.",
      );
      expect(screen.getByTestId("notification-bell-count")).toHaveTextContent(
        "2",
      );
      expect(screen.getByTestId("notification-item-a")).toHaveAttribute(
        "data-read",
        "false",
      );
    });

    it("fica desabilitado quando não há não lidas", async () => {
      routeApi({
        [`GET ${UNREAD_PATH}`]: () => json(200, { unreadCount: 0 }),
        [`GET ${LIST_PAGE_1}`]: () =>
          json(
            200,
            listPage([item("a", { isRead: true })], { unreadCount: 0 }),
          ),
      });

      render(<NotificationBell />);
      await openPopover();
      await screen.findByTestId("notification-item-a");

      expect(screen.getByTestId("notification-read-all")).toBeDisabled();
    });
  });
});
