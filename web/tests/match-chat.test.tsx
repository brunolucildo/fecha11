import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, fireEvent, render, screen } from "@testing-library/react";
import { MatchChat } from "@/components/match-chat";
import type { ChatMessage, ChatPage } from "@/lib/chat";

/**
 * Spec 0026 (fatia 3): `MatchChat` carrega a conversa, envia, mantém o texto
 * quando o envio falha, atualiza por cursor a cada 10 s, pausa com a aba oculta
 * e para no primeiro 404 ("Você não participa mais deste chat").
 */

const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCCURRENCE_ID = "aaaaaaaa-0000-0000-0000-000000000001";
const CHAT_PATH = `/api/v1/matches/${MATCH_ID}/occurrences/${OCCURRENCE_ID}/chat`;

const fetchMock = vi.fn();
const unauthorized = vi.fn();

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => fetchMock(...args),
}));

function message(id: number, text: string | null, mine = false): ChatMessage {
  return {
    id,
    authorName: mine ? "Eu M." : "Rafa M.",
    isMine: mine,
    text,
    createdAt: "2026-12-12T20:00:00+00:00",
  };
}

function page(items: ChatMessage[], extra: Partial<ChatPage> = {}): Response {
  return new Response(
    JSON.stringify({ items, canWrite: true, hasMore: false, ...extra }),
    { status: 200, headers: { "Content-Type": "application/json" } },
  );
}

function problem(status: number, code: string): Response {
  return new Response(
    JSON.stringify({ type: `https://fecha11.app/errors/${code}` }),
    { status, headers: { "Content-Type": "application/json" } },
  );
}

async function renderChat() {
  render(
    <MatchChat
      matchId={MATCH_ID}
      occurrenceId={OCCURRENCE_ID}
      onUnauthorized={unauthorized}
    />,
  );
  await act(async () => {
    await vi.advanceTimersByTimeAsync(0);
  });
}

async function tick(ms: number) {
  await act(async () => {
    await vi.advanceTimersByTimeAsync(ms);
  });
}

beforeEach(() => {
  vi.useFakeTimers();
  fetchMock.mockReset();
  unauthorized.mockReset();
});

afterEach(() => {
  vi.useRealTimers();
});

describe("MatchChat", () => {
  it("mostra o estado vazio quando não há mensagens", async () => {
    fetchMock.mockResolvedValueOnce(page([]));
    await renderChat();

    expect(screen.getByTestId("chat-empty")).toBeTruthy();
    expect(fetchMock.mock.calls[0][0]).toBe(CHAT_PATH);
  });

  it("lista mensagens, marca as minhas e mostra mensagem removida", async () => {
    fetchMock.mockResolvedValueOnce(
      page([message(1, "Bora!"), message(2, "Fechou", true), message(3, null)]),
    );
    await renderChat();

    const items = screen.getAllByTestId("chat-message");
    expect(items).toHaveLength(3);
    expect(items[0].textContent).toContain("Rafa M.");
    expect(items[0].textContent).toContain("Bora!");
    expect(items[1].textContent).toContain("Você");
    expect(items[2].textContent).toContain("mensagem removida");
  });

  it("envia a mensagem, limpa o campo e a adiciona à lista", async () => {
    fetchMock.mockResolvedValueOnce(page([]));
    await renderChat();
    fetchMock.mockResolvedValueOnce(
      new Response(JSON.stringify(message(9, "Cheguei", true)), {
        status: 201,
        headers: { "Content-Type": "application/json" },
      }),
    );

    fireEvent.change(screen.getByTestId("chat-input"), {
      target: { value: "  Cheguei  " },
    });
    await act(async () => {
      fireEvent.click(screen.getByTestId("chat-send"));
    });

    const [url, init] = fetchMock.mock.calls[1];
    expect(url).toBe(CHAT_PATH);
    expect(init.method).toBe("POST");
    expect(JSON.parse(init.body)).toEqual({ text: "Cheguei" });
    expect(screen.getAllByTestId("chat-message")).toHaveLength(1);
    expect(
      (screen.getByTestId("chat-input") as HTMLTextAreaElement).value,
    ).toBe("");
  });

  it("falha no envio mantém o texto e mostra o erro", async () => {
    fetchMock.mockResolvedValueOnce(page([]));
    await renderChat();
    fetchMock.mockResolvedValueOnce(problem(500, "server-error"));

    fireEvent.change(screen.getByTestId("chat-input"), {
      target: { value: "Oi" },
    });
    await act(async () => {
      fireEvent.click(screen.getByTestId("chat-send"));
    });

    expect(screen.getByTestId("chat-send-error")).toBeTruthy();
    expect(
      (screen.getByTestId("chat-input") as HTMLTextAreaElement).value,
    ).toBe("Oi");
  });

  it("chat-closed no envio vira só leitura", async () => {
    fetchMock.mockResolvedValueOnce(page([message(1, "Fim")]));
    await renderChat();
    fetchMock.mockResolvedValueOnce(problem(409, "chat-closed"));

    fireEvent.change(screen.getByTestId("chat-input"), {
      target: { value: "Oi" },
    });
    await act(async () => {
      fireEvent.click(screen.getByTestId("chat-send"));
    });

    expect(screen.getByTestId("chat-closed")).toBeTruthy();
    expect(screen.queryByTestId("chat-input")).toBeNull();
  });

  it("canWrite=false mostra só leitura sem campo", async () => {
    fetchMock.mockResolvedValueOnce(
      page([message(1, "Fim")], { canWrite: false }),
    );
    await renderChat();

    expect(screen.getByTestId("chat-closed")).toBeTruthy();
    expect(screen.queryByTestId("chat-input")).toBeNull();
  });

  it("atualiza a cada 10 s por cursor e pausa com a aba oculta", async () => {
    fetchMock.mockResolvedValueOnce(page([message(1, "A")]));
    await renderChat();

    fetchMock.mockResolvedValueOnce(page([message(2, "B")]));
    await tick(10_000);
    expect(fetchMock.mock.calls[1][0]).toBe(`${CHAT_PATH}?after=1`);
    expect(screen.getAllByTestId("chat-message")).toHaveLength(2);

    Object.defineProperty(document, "hidden", {
      value: true,
      configurable: true,
    });
    await tick(30_000);
    expect(fetchMock).toHaveBeenCalledTimes(2);

    Object.defineProperty(document, "hidden", {
      value: false,
      configurable: true,
    });
    fetchMock.mockResolvedValueOnce(page([]));
    await tick(10_000);
    expect(fetchMock).toHaveBeenCalledTimes(3);
  });

  it("repete a busca enquanto houver mais mensagens novas", async () => {
    fetchMock.mockResolvedValueOnce(page([message(1, "A")]));
    await renderChat();

    fetchMock.mockResolvedValueOnce(page([message(2, "B")], { hasMore: true }));
    fetchMock.mockResolvedValueOnce(page([message(3, "C")]));
    await tick(10_000);

    expect(fetchMock.mock.calls[1][0]).toBe(`${CHAT_PATH}?after=1`);
    expect(fetchMock.mock.calls[2][0]).toBe(`${CHAT_PATH}?after=2`);
    expect(screen.getAllByTestId("chat-message")).toHaveLength(3);
  });

  it("o primeiro 404 mostra a mensagem de acesso perdido e para o polling", async () => {
    fetchMock.mockResolvedValueOnce(page([message(1, "A")]));
    await renderChat();

    fetchMock.mockResolvedValueOnce(problem(404, "chat-not-found"));
    await tick(10_000);

    expect(screen.getByTestId("chat-gone").textContent).toContain(
      "Você não participa mais deste chat",
    );
    await tick(60_000);
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it("carga inicial com falha oferece tentar de novo", async () => {
    fetchMock.mockResolvedValueOnce(problem(500, "server-error"));
    await renderChat();
    expect(screen.getByTestId("chat-load-error")).toBeTruthy();

    fetchMock.mockResolvedValueOnce(page([message(1, "A")]));
    await act(async () => {
      fireEvent.click(screen.getByTestId("chat-retry"));
    });
    expect(screen.getAllByTestId("chat-message")).toHaveLength(1);
  });

  it("carrega mensagens anteriores com o cursor before", async () => {
    fetchMock.mockResolvedValueOnce(page([message(5, "E")], { hasMore: true }));
    await renderChat();

    fetchMock.mockResolvedValueOnce(page([message(3, "C"), message(4, "D")]));
    await act(async () => {
      fireEvent.click(screen.getByTestId("chat-load-older"));
    });

    expect(fetchMock.mock.calls[1][0]).toBe(`${CHAT_PATH}?before=5`);
    const texts = screen
      .getAllByTestId("chat-message")
      .map((item) => item.textContent);
    expect(texts[0]).toContain("C");
    expect(texts[2]).toContain("E");
    expect(screen.queryByTestId("chat-load-older")).toBeNull();
  });

  it("401 chama onUnauthorized", async () => {
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 401 }));
    await renderChat();
    expect(unauthorized).toHaveBeenCalledTimes(1);
  });
});
