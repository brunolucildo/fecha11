import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import ExplorarPage from "@/app/explorar/page";

/**
 * Spec 0016, Fatia 3 (`.plans/0016-interactive-map-plan.md`): visão Mapa
 * dentro de `/explorar` — toggle, `?view=mapa`, carregador de pins próprio
 * (cap de 200, erro parcial), lista que não busca na visão Mapa e redirect
 * de anônimo preservando a visão. O mapa é o `FakeMapView`
 * (`NEXT_PUBLIC_MAPS_FAKE=1`).
 */

const replaceMock = vi.fn();
let currentSearch = "";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: vi.fn() }),
  useSearchParams: () => new URLSearchParams(currentSearch),
}));

type AuthValue =
  | {
      status: "authenticated";
      user: { id: string; email: string };
      logout: () => void;
    }
  | { status: "anonymous"; user: null; logout: () => void };

let currentAuth: AuthValue = {
  status: "authenticated",
  user: { id: "u1", email: "maria@example.com" },
  logout: () => {},
};

vi.mock("@/lib/auth-context", () => ({ useAuth: () => currentAuth }));

type Handler = (
  url: string,
  init?: RequestInit,
) => Response | Promise<Response>;
let handler: Handler;

function jsonResponse(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function item(n: number, lat = -23.55, lng = -46.63) {
  const id = `occ-${String(n).padStart(4, "0")}`;
  return {
    occurrenceId: id,
    matchId: `match-${id}`,
    name: `Pelada ${n}`,
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    startsAt: "2026-12-20T19:00:00+00:00",
    endsAt: "2026-12-20T21:00:00+00:00",
    isFree: false,
    pricePerParticipant: 15,
    totalCapacity: 10,
    availableSlots: 10,
    coverImageUrl: "/brand/match-cover-fallback.svg",
    latitude: lat,
    longitude: lng,
  };
}

/** Página `page` de um conjunto de `total` partidas, 50 por página. */
function pageOf(url: string, total: number) {
  const page = Number(new URL(url, "http://x").searchParams.get("page"));
  const start = (page - 1) * 50;
  const count = Math.max(0, Math.min(50, total - start));
  return jsonResponse({
    items: Array.from({ length: count }, (_, i) => item(start + i + 1)),
    page,
    pageSize: 50,
    totalCount: total,
    hasNextPage: start + count < total,
  });
}

function listCalls() {
  return vi
    .mocked(fetch)
    .mock.calls.map(([url]) => String(url))
    .filter((url) => url.startsWith("/api/v1/matches"));
}

describe("ExplorarPage — visão Mapa", () => {
  beforeEach(() => {
    replaceMock.mockReset();
    currentSearch = "";
    currentAuth = {
      status: "authenticated",
      user: { id: "u1", email: "maria@example.com" },
      logout: () => {},
    };
    vi.stubEnv("NEXT_PUBLIC_MAPS_FAKE", "1");
    handler = (url) => pageOf(url, 3);
    vi.stubGlobal(
      "fetch",
      vi.fn(async (url: string | URL | Request, init?: RequestInit) =>
        handler(String(url), init),
      ),
    );
  });

  afterEach(() => {
    window.history.replaceState({}, "", "/");
    vi.unstubAllGlobals();
    vi.unstubAllEnvs();
    vi.restoreAllMocks();
  });

  it("abre na Lista por padrão e não monta o mapa", async () => {
    render(<ExplorarPage />);
    expect(await screen.findByTestId("explorar-list")).toBeInTheDocument();
    expect(screen.queryByTestId("match-map")).not.toBeInTheDocument();
    expect(screen.getByTestId("explorar-view-lista")).toHaveAttribute(
      "aria-pressed",
      "true",
    );
  });

  it("view inválido cai na Lista", async () => {
    currentSearch = "view=satelite";
    render(<ExplorarPage />);
    expect(await screen.findByTestId("explorar-list")).toBeInTheDocument();
    expect(screen.queryByTestId("match-map")).not.toBeInTheDocument();
  });

  it("alternar para Mapa atualiza a URL, carrega os pins e agrupa no mesmo ponto", async () => {
    render(<ExplorarPage />);
    await screen.findByTestId("explorar-list");

    fireEvent.click(screen.getByTestId("explorar-view-mapa"));

    expect(replaceMock).toHaveBeenCalledWith("/explorar?view=mapa");
    const pin = await screen.findByTestId("map-pin--23.55,-46.63");
    expect(pin).toHaveTextContent("3");
    expect(screen.queryByTestId("explorar-list")).not.toBeInTheDocument();
  });

  it("?view=mapa abre direto no Mapa e a lista não busca", async () => {
    currentSearch = "view=mapa";
    render(<ExplorarPage />);

    expect(
      await screen.findByTestId("map-pin--23.55,-46.63"),
    ).toBeInTheDocument();
    expect(screen.queryByTestId("explorar-list")).not.toBeInTheDocument();
    // Só a paginação do mapa (page=1); a lista nunca chamou.
    expect(listCalls()).toEqual(["/api/v1/matches?page=1"]);
  });

  it("voltar para a Lista refaz a busca da lista quando ficou desatualizada", async () => {
    currentSearch = "view=mapa";
    render(<ExplorarPage />);
    await screen.findByTestId("map-pin--23.55,-46.63");

    fireEvent.click(screen.getByTestId("explorar-view-lista"));

    expect(replaceMock).toHaveBeenCalledWith("/explorar");
    expect(await screen.findByTestId("explorar-list")).toBeInTheDocument();
    expect(listCalls().length).toBe(2);
  });

  it("filtro aplicado no Mapa vale na Lista", async () => {
    currentSearch = "view=mapa";
    render(<ExplorarPage />);
    await screen.findByTestId("map-pin--23.55,-46.63");

    fireEvent.click(screen.getByTestId("match-filters-category-Futsal"));
    await waitFor(() =>
      expect(
        listCalls().some((u) => u.includes("sportCategoryId=Futsal")),
      ).toBe(true),
    );

    fireEvent.click(screen.getByTestId("explorar-view-lista"));
    await screen.findByTestId("explorar-list");
    const last = listCalls().at(-1)!;
    expect(last).toContain("sportCategoryId=Futsal");
    expect(screen.getByTestId("match-filters-category-Futsal")).toHaveAttribute(
      "aria-pressed",
      "true",
    );
  });

  it("limita a 200 pins (4 páginas) e mostra o aviso de truncamento", async () => {
    handler = (url) => pageOf(url, 500);
    currentSearch = "view=mapa";
    render(<ExplorarPage />);

    expect(await screen.findByTestId("map-truncated")).toBeInTheDocument();
    expect(listCalls().filter((u) => u.includes("page=")).length).toBe(4);
    expect(listCalls().some((u) => u.includes("page=5"))).toBe(false);
  });

  it("falha na página 3 mantém os pins, mostra erro parcial e o retry retoma da página 3", async () => {
    let failThird = true;
    handler = (url) => {
      if (url.includes("page=3") && failThird) {
        return jsonResponse({}, 500);
      }
      return pageOf(url, 150);
    };
    currentSearch = "view=mapa";
    render(<ExplorarPage />);

    expect(await screen.findByTestId("map-partial-error")).toBeInTheDocument();
    expect(screen.getByTestId("map-pin--23.55,-46.63")).toHaveTextContent(
      "100",
    );

    failThird = false;
    fireEvent.click(screen.getByTestId("map-retry-partial"));

    await waitFor(() =>
      expect(screen.getByTestId("map-pin--23.55,-46.63")).toHaveTextContent(
        "150",
      ),
    );
    expect(screen.queryByTestId("map-partial-error")).not.toBeInTheDocument();
    const calls = listCalls();
    expect(calls.filter((u) => u.includes("page=1")).length).toBe(1);
    expect(calls.filter((u) => u.includes("page=3")).length).toBe(2);
  });

  it("falha na 1ª página mostra o erro do mapa e o retry recarrega", async () => {
    let fail = true;
    handler = (url) => (fail ? jsonResponse({}, 500) : pageOf(url, 2));
    currentSearch = "view=mapa";
    render(<ExplorarPage />);

    expect(await screen.findByTestId("map-error")).toBeInTheDocument();
    fail = false;
    fireEvent.click(screen.getByTestId("map-retry"));
    expect(
      await screen.findByTestId("map-pin--23.55,-46.63"),
    ).toBeInTheDocument();
  });

  it("anônimo em ?view=mapa vê o convite a entrar, sem redirect e sem montar o mapa", async () => {
    // A visão vem da URL real (a hidratação pode trazer `useSearchParams` vazio).
    window.history.replaceState({}, "", "/explorar?view=mapa");
    currentAuth = { status: "anonymous", user: null, logout: () => {} };
    currentSearch = "view=mapa";
    render(<ExplorarPage />);

    expect(
      await screen.findByTestId("explorar-mapa-convite"),
    ).toBeInTheDocument();
    expect(replaceMock).not.toHaveBeenCalledWith(
      expect.stringContaining("/login"),
    );
    expect(screen.queryByTestId("match-map")).not.toBeInTheDocument();
    expect(screen.queryByTestId("explorar-map-panel")).not.toBeInTheDocument();
    // Sem sessão o mapa não carrega pins: nenhuma chamada de paginação do mapa.
    expect(listCalls().some((u) => u.includes("page="))).toBe(false);
  });

  it("anônimo na Lista não é redirecionado: a lista carrega sem sessão", async () => {
    currentAuth = { status: "anonymous", user: null, logout: () => {} };
    render(<ExplorarPage />);

    expect(await screen.findByTestId("explorar-list")).toBeInTheDocument();
    expect(replaceMock).not.toHaveBeenCalled();
    expect(
      screen.queryByTestId("explorar-mapa-convite"),
    ).not.toBeInTheDocument();
  });

  it("o convite do mapa leva ao login preservando a visão Mapa", async () => {
    currentAuth = { status: "anonymous", user: null, logout: () => {} };
    currentSearch = "view=mapa";
    render(<ExplorarPage />);

    const link = await screen.findByTestId("explorar-mapa-convite-link");
    expect(link).toHaveAttribute(
      "href",
      "/login?redirect=%2Fexplorar%3Fview%3Dmapa",
    );
  });
});
