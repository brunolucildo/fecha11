import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, fireEvent, render, screen } from "@testing-library/react";
import { ConversationsView } from "@/app/mensagens/conversations-view";
import { ConversationView } from "@/app/mensagens/[id]/conversation-view";
import { StartConversationButton } from "@/components/start-conversation-button";

/**
 * Spec 0027 (fatia 4): lista de conversas, conversa (envio, polling, bloqueio,
 * denúncia) e botão de iniciar conversa. Fetch roteado por método + caminho.
 */

const CONV_ID = "bbbbbbbb-0000-0000-0000-000000000001";
const BASE = `/api/v1/conversations/${CONV_ID}`;

const { apiFetch, pushMock, replaceMock, router } = vi.hoisted(() => {
  const push = vi.fn();
  const replace = vi.fn();
  // Referência estável, como o roteador real: ele entra nas dependências dos efeitos.
  return {
    apiFetch: vi.fn(),
    pushMock: push,
    replaceMock: replace,
    router: { push, replace },
  };
});

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetch(...args),
}));
vi.mock("next/navigation", () => ({
  useRouter: () => router,
  useParams: () => ({ id: CONV_ID }),
}));

let currentAuth: { status: string };
vi.mock("@/lib/auth-context", () => ({ useAuth: () => currentAuth }));

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
const problem = (status: number, code: string) =>
  json(status, { type: `https://fecha11.app/errors/${code}` });

type Route = () => Response | Promise<Response>;
function route(routes: Record<string, Route>) {
  apiFetch.mockImplementation((path: string, options?: RequestInit) => {
    const key = `${options?.method ?? "GET"} ${path}`;
    const handler = routes[key];
    return Promise.resolve(handler ? handler() : json(404, {}));
  });
}

const msg = (id: number, text: string | null, mine = false) => ({
  id,
  isMine: mine,
  text,
  createdAt: "2026-12-12T20:00:00+00:00",
});
const dmPage = (
  items: ReturnType<typeof msg>[],
  extra: Record<string, unknown> = {},
) => ({
  counterpartName: "Rafa M.",
  blockedByMe: false,
  canWrite: true,
  hasMore: false,
  items,
  ...extra,
});

async function settle(ms = 0) {
  await act(async () => {
    await vi.advanceTimersByTimeAsync(ms);
  });
}

beforeEach(() => {
  vi.useFakeTimers();
  apiFetch.mockReset();
  pushMock.mockReset();
  replaceMock.mockReset();
  currentAuth = { status: "authenticated" };
});

afterEach(() => {
  vi.useRealTimers();
});

describe("ConversationsView", () => {
  it("vazio: explica que a conversa começa pelo contexto", async () => {
    route({ "GET /api/v1/conversations": () => json(200, { items: [] }) });
    render(<ConversationsView />);
    await settle();
    expect(screen.getByTestId("conversations-empty")).toBeTruthy();
  });

  it("lista conversas com prévia e indicador de não lida", async () => {
    route({
      "GET /api/v1/conversations": () =>
        json(200, {
          items: [
            {
              id: CONV_ID,
              counterpartName: "Rafa M.",
              lastMessageAt: "2026-12-12T20:00:00+00:00",
              preview: "Bora?",
              unread: true,
              blockedByMe: false,
            },
          ],
        }),
    });
    render(<ConversationsView />);
    await settle();
    expect(screen.getByText("Rafa M.")).toBeTruthy();
    expect(screen.getByText("Bora?")).toBeTruthy();
    expect(screen.getByTestId(`conversation-unread-${CONV_ID}`)).toBeTruthy();
  });

  it("erro: mostra aviso e tenta de novo", async () => {
    let calls = 0;
    route({
      "GET /api/v1/conversations": () =>
        ++calls === 1 ? json(500, {}) : json(200, { items: [] }),
    });
    render(<ConversationsView />);
    await settle();
    expect(screen.getByTestId("conversations-error")).toBeTruthy();
    fireEvent.click(screen.getByTestId("conversations-retry"));
    await settle();
    expect(screen.getByTestId("conversations-empty")).toBeTruthy();
  });

  it("anônimo vai para o login", async () => {
    currentAuth = { status: "anonymous" };
    render(<ConversationsView />);
    await settle();
    expect(replaceMock).toHaveBeenCalledWith("/login?redirect=%2Fmensagens");
  });
});

describe("ConversationView", () => {
  it("lista as mensagens e mostra mensagem removida", async () => {
    route({
      [`GET ${BASE}/messages`]: () =>
        json(200, dmPage([msg(1, "Oi"), msg(2, "Fala", true), msg(3, null)])),
    });
    render(<ConversationView />);
    await settle();
    expect(screen.getAllByTestId("conversation-message")).toHaveLength(3);
    expect(screen.getByText("mensagem removida")).toBeTruthy();
    expect(screen.getByTestId("conversation-title").textContent).toBe(
      "Rafa M.",
    );
  });

  it("envia e limpa o campo; falha mantém o texto", async () => {
    let fail = true;
    route({
      [`GET ${BASE}/messages`]: () => json(200, dmPage([])),
      [`POST ${BASE}/messages`]: () =>
        fail ? problem(409, "message-not-sent") : json(201, msg(5, "Oi", true)),
    });
    render(<ConversationView />);
    await settle();
    const input = screen.getByTestId(
      "conversation-input",
    ) as HTMLTextAreaElement;
    fireEvent.change(input, { target: { value: "Oi" } });
    fireEvent.click(screen.getByTestId("conversation-send"));
    await settle();
    expect(screen.getByTestId("conversation-notice").textContent).toContain(
      "Não foi possível enviar a mensagem.",
    );
    expect(input.value).toBe("Oi");

    fail = false;
    fireEvent.click(screen.getByTestId("conversation-send"));
    await settle();
    expect(input.value).toBe("");
    expect(screen.getAllByTestId("conversation-message")).toHaveLength(1);
  });

  it("atualiza por cursor a cada 10 s e pausa com a aba oculta", async () => {
    const urls: string[] = [];
    route({
      [`GET ${BASE}/messages`]: () => json(200, dmPage([msg(1, "Oi")])),
      [`GET ${BASE}/messages?after=1`]: () => {
        return json(200, dmPage([msg(2, "Chegou")]));
      },
    });
    apiFetch.mockImplementation((path: string) => {
      urls.push(path);
      return Promise.resolve(
        path.endsWith("after=1")
          ? json(200, dmPage([msg(2, "Chegou")]))
          : json(200, dmPage([msg(1, "Oi")])),
      );
    });
    render(<ConversationView />);
    await settle();
    await settle(10_000);
    expect(urls).toContain(`${BASE}/messages?after=1`);
    expect(screen.getAllByTestId("conversation-message")).toHaveLength(2);

    const before = urls.length;
    Object.defineProperty(document, "hidden", {
      configurable: true,
      get: () => true,
    });
    await settle(30_000);
    expect(urls.length).toBe(before);
    Object.defineProperty(document, "hidden", {
      configurable: true,
      get: () => false,
    });
  });

  it("para no 404 e mostra o aviso", async () => {
    route({
      [`GET ${BASE}/messages`]: () => problem(404, "conversation-not-found"),
    });
    render(<ConversationView />);
    await settle();
    expect(screen.getByTestId("conversation-gone")).toBeTruthy();
  });

  it("bloquear desabilita o envio e Desbloquear volta", async () => {
    route({
      [`GET ${BASE}/messages`]: () => json(200, dmPage([msg(1, "Oi")])),
      [`PUT ${BASE}/block`]: () => new Response(null, { status: 204 }),
      [`DELETE ${BASE}/block`]: () => new Response(null, { status: 204 }),
    });
    render(<ConversationView />);
    await settle();
    fireEvent.click(screen.getByTestId("conversation-block"));
    await settle();
    expect(screen.queryByTestId("conversation-input")).toBeNull();
    expect(screen.getByTestId("conversation-block").textContent).toBe(
      "Desbloquear",
    );
    fireEvent.click(screen.getByTestId("conversation-block"));
    await settle();
    expect(screen.getByTestId("conversation-input")).toBeTruthy();
  });

  it("denuncia com motivo e confirma", async () => {
    let body = "";
    apiFetch.mockImplementation((path: string, options?: RequestInit) => {
      if (path === `${BASE}/report`) {
        body = String(options?.body);
        return Promise.resolve(json(201, { received: true }));
      }
      return Promise.resolve(json(200, dmPage([msg(1, "Oi")])));
    });
    render(<ConversationView />);
    await settle();
    fireEvent.click(screen.getByTestId("conversation-report-toggle"));
    fireEvent.change(screen.getByTestId("conversation-report-reason"), {
      target: { value: "  Spam  " },
    });
    fireEvent.click(screen.getByTestId("conversation-report-submit"));
    await settle();
    expect(JSON.parse(body)).toEqual({ reason: "Spam" });
    expect(screen.getByTestId("conversation-notice").textContent).toContain(
      "Denúncia enviada",
    );
  });
});

describe("StartConversationButton", () => {
  it("inicia e navega para a conversa", async () => {
    route({
      "POST /api/v1/conversations": () =>
        json(200, { id: CONV_ID, counterpartName: "Rafa M." }),
    });
    render(
      <StartConversationButton
        target={{ kind: "MatchOrganizer", matchId: "m1" }}
      />,
    );
    fireEvent.click(screen.getByTestId("start-conversation"));
    await settle();
    expect(pushMock).toHaveBeenCalledWith(`/mensagens/${CONV_ID}`);
  });

  it("erro 404 uniforme mostra mensagem genérica e não navega", async () => {
    route({
      "POST /api/v1/conversations": () => problem(404, "target-not-found"),
    });
    render(
      <StartConversationButton
        target={{ kind: "MatchOrganizer", matchId: "m1" }}
      />,
    );
    fireEvent.click(screen.getByTestId("start-conversation"));
    await settle();
    expect(pushMock).not.toHaveBeenCalled();
    expect(
      screen.getByTestId("start-conversation-error").textContent,
    ).toContain("Não foi possível iniciar a conversa");
  });
});
