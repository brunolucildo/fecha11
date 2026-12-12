import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { Badges } from "@/components/badges";

const apiFetch = vi.fn();
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetch(...args),
}));

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

const catalog = (unlockedIds: string[] = []) => ({
  items: [
    ["FirstMatch", "1ª partida", "Jogue a sua primeira partida.", "⚽"],
    ["FiveMatches", "5 partidas", "Jogue 5 partidas.", "🏅"],
  ].map(([id, name, description, icon]) => ({
    id,
    name,
    description,
    icon,
    unlocked: unlockedIds.includes(id),
    unlockedAt: unlockedIds.includes(id) ? "2026-12-12T15:00:00+00:00" : null,
  })),
});

describe("Badges (spec 0023)", () => {
  beforeEach(() => apiFetch.mockReset());

  it("mostra carregando e depois o catálogo com bloqueados visíveis e a descrição", async () => {
    apiFetch.mockResolvedValueOnce(json(200, catalog(["FirstMatch"])));
    render(<Badges />);

    expect(screen.getByTestId("badges-loading")).toBeTruthy();
    const first = await screen.findByTestId("badge-FirstMatch");
    expect(first.getAttribute("data-unlocked")).toBe("true");
    expect(first.textContent).toContain("Desbloqueado em");
    const locked = screen.getByTestId("badge-FiveMatches");
    expect(locked.getAttribute("data-unlocked")).toBe("false");
    expect(locked.textContent).toContain("Jogue 5 partidas.");
    expect(screen.getByTestId("badges-summary").textContent).toBe(
      "1 de 2 conquistados",
    );
    expect(apiFetch.mock.calls[0][0]).toBe("/api/v1/me/badges");
  });

  it("perfil novo: tudo bloqueado, sem erro", async () => {
    apiFetch.mockResolvedValueOnce(json(200, catalog()));
    render(<Badges />);

    await screen.findByTestId("badge-FirstMatch");
    expect(screen.getByTestId("badges-summary").textContent).toBe(
      "0 de 2 conquistados",
    );
    expect(screen.queryByTestId("badges-error")).toBeNull();
  });

  it("erro fica isolado e o retry recarrega", async () => {
    apiFetch
      .mockResolvedValueOnce(json(500, {}))
      .mockResolvedValueOnce(json(200, catalog(["FirstMatch"])));
    render(<Badges />);

    expect((await screen.findByTestId("badges-error")).textContent).toContain(
      "Não foi possível carregar os emblemas agora.",
    );
    fireEvent.click(screen.getByTestId("badges-retry"));

    await screen.findByTestId("badge-FirstMatch");
    expect(screen.queryByTestId("badges-error")).toBeNull();
    expect(apiFetch).toHaveBeenCalledTimes(2);
  });

  it("falha de rede também vira erro com retry", async () => {
    apiFetch.mockRejectedValueOnce(new Error("offline"));
    render(<Badges />);
    expect(await screen.findByTestId("badges-retry")).toBeTruthy();
  });

  it("401 avisa o pai e mostra o erro", async () => {
    apiFetch.mockResolvedValueOnce(json(401, {}));
    const onUnauthorized = vi.fn();
    render(<Badges onUnauthorized={onUnauthorized} />);

    await waitFor(() => expect(onUnauthorized).toHaveBeenCalledTimes(1));
    expect(await screen.findByTestId("badges-error")).toBeTruthy();
  });
});
