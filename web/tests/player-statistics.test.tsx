import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { PlayerStatistics } from "@/components/player-statistics";

const apiFetch = vi.fn();
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetch(...args),
}));

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

const stats = (overrides: Record<string, unknown> = {}) => ({
  totalPlayed: 0,
  byCategory: [],
  byLevel: [],
  organized: 0,
  longestStreak: 0,
  ...overrides,
});

describe("PlayerStatistics (spec 0022)", () => {
  beforeEach(() => apiFetch.mockReset());

  it("mostra carregando e depois os números com rótulos de categoria e nível", async () => {
    apiFetch.mockResolvedValueOnce(
      json(
        200,
        stats({
          totalPlayed: 4,
          organized: 2,
          longestStreak: 3,
          byCategory: [
            { id: "Futsal", count: 3 },
            { id: "Society", count: 1 },
          ],
          byLevel: [{ id: "Rachao", count: 4 }],
        }),
      ),
    );
    render(<PlayerStatistics userId="u1" />);

    expect(screen.getByTestId("player-statistics-loading")).toBeTruthy();
    expect(
      (await screen.findByTestId("player-statistics-played")).textContent,
    ).toBe("4");
    expect(screen.getByTestId("player-statistics-organized").textContent).toBe(
      "2",
    );
    expect(screen.getByTestId("player-statistics-streak").textContent).toBe(
      "3",
    );
    expect(
      screen.getByTestId("player-statistics-categories").textContent,
    ).toContain("Futsal: 3");
    expect(
      screen.getByTestId("player-statistics-levels").textContent,
    ).toContain("Rachão: 4");
    expect(apiFetch.mock.calls[0][0]).toBe("/api/v1/users/u1/statistics");
  });

  it("sem histórico mostra o convite com link para explorar, não erro", async () => {
    apiFetch.mockResolvedValueOnce(json(200, stats()));
    render(<PlayerStatistics userId="u1" />);

    const empty = await screen.findByTestId("player-statistics-empty");
    expect(empty.textContent).toContain(
      "Você ainda não jogou nenhuma partida.",
    );
    expect(empty.querySelector("a")?.getAttribute("href")).toBe("/explorar");
    expect(screen.queryByTestId("player-statistics-error")).toBeNull();
  });

  it("só organizada já mostra os números (não é estado vazio)", async () => {
    apiFetch.mockResolvedValueOnce(json(200, stats({ organized: 1 })));
    render(<PlayerStatistics userId="u1" />);
    expect(
      (await screen.findByTestId("player-statistics-organized")).textContent,
    ).toBe("1");
    expect(screen.queryByTestId("player-statistics-empty")).toBeNull();
  });

  it("erro mostra aviso e tentar de novo refaz a consulta", async () => {
    apiFetch
      .mockResolvedValueOnce(new Response(null, { status: 500 }))
      .mockResolvedValueOnce(json(200, stats({ totalPlayed: 1 })));
    render(<PlayerStatistics userId="u1" />);

    fireEvent.click(await screen.findByTestId("player-statistics-retry"));
    expect(
      (await screen.findByTestId("player-statistics-played")).textContent,
    ).toBe("1");
    expect(apiFetch).toHaveBeenCalledTimes(2);
  });

  it("falha de rede cai no estado de erro", async () => {
    apiFetch.mockRejectedValueOnce(new Error("rede"));
    render(<PlayerStatistics userId="u1" />);
    expect(await screen.findByTestId("player-statistics-error")).toBeTruthy();
  });

  it("401 chama o callback de sessão expirada", async () => {
    apiFetch.mockResolvedValueOnce(new Response(null, { status: 401 }));
    const onUnauthorized = vi.fn();
    render(<PlayerStatistics userId="u1" onUnauthorized={onUnauthorized} />);
    await waitFor(() => expect(onUnauthorized).toHaveBeenCalledTimes(1));
  });
});
