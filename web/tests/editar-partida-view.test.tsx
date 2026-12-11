import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { EditMatchView } from "@/app/matches/[id]/editar/edit-match-view";
import type { EditableMatchDetails } from "@/lib/match-series-edit";

/**
 * Tester, spec 0014 Fatias 3c/3d (`.plans/0014-match-occurrence-independent-editing-plan.md`,
 * UI §7.4): corpo da tela `/matches/{id}/editar` — sessão, permissão, 404/410,
 * erro de carga com nova tentativa, abas ARIA (setas, Home/End, `?aba=serie`)
 * e rótulos de partida de uma data só.
 */

const { apiFetchMock } = vi.hoisted(() => ({ apiFetchMock: vi.fn() }));

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetchMock(...args),
}));

const replaceMock = vi.fn();
vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: vi.fn() }),
  useSearchParams: () => new URLSearchParams(),
}));

type AuthValue =
  | {
      status: "authenticated";
      user: { id: string; email: string };
      logout: () => void;
    }
  | { status: "anonymous"; user: null; logout: () => void };

let currentAuth: AuthValue;
vi.mock("@/lib/auth-context", () => ({
  useAuth: () => currentAuth,
}));

const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCC_ID = "aaaaaaaa-0000-0000-0000-000000000002";
const PINNED_NOW = new Date("2026-12-07T15:00:00Z");

function fixture(
  overrides: Partial<EditableMatchDetails> = {},
): EditableMatchDetails {
  return {
    matchId: MATCH_ID,
    occurrenceId: OCC_ID,
    name: "Pelada da Quarta",
    description: null,
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    minAge: null,
    maxAge: null,
    isFree: false,
    pricePerParticipant: 20,
    approvalMode: "Automatic",
    additionalInstructions: null,
    startsAt: "2026-12-27T22:00:00.000Z",
    endsAt: "2026-12-28T01:30:00.000Z",
    totalCapacity: 10,
    minimumPlayers: 5,
    confirmedCount: 0,
    isOrganizer: true,
    neighborhood: "Centro",
    city: "São Paulo",
    state: "SP",
    address: { street: "Rua das Flores, 100", zipCode: "01310100" },
    occurrenceStatus: "Active",
    occurrenceCount: 4,
    ...overrides,
  };
}

function jsonResponse(status: number, body: unknown) {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function renderView(
  props: {
    occurrenceId?: string | null;
    initialTab?: "occurrence" | "series";
  } = {},
) {
  return render(
    <EditMatchView
      matchId={MATCH_ID}
      occurrenceId={
        props.occurrenceId === undefined ? OCC_ID : props.occurrenceId
      }
      initialTab={props.initialTab ?? "occurrence"}
    />,
  );
}

beforeEach(() => {
  replaceMock.mockReset();
  apiFetchMock.mockReset();
  currentAuth = {
    status: "authenticated",
    user: { id: "u1", email: "maria@example.com" },
    logout: vi.fn(),
  };
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(PINNED_NOW);
});

afterEach(() => {
  vi.useRealTimers();
  window.history.replaceState(null, "", "/");
});

describe("sessão e permissão", () => {
  it("sem sessão: não chama a API e manda para o login com retorno à edição", async () => {
    currentAuth = { status: "anonymous", user: null, logout: vi.fn() };
    renderView();

    expect(screen.getByTestId("editar-partida-loading")).toBeInTheDocument();
    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(
        `/login?redirect=${encodeURIComponent(
          `/matches/${MATCH_ID}/editar?occurrenceId=${OCC_ID}`,
        )}`,
      ),
    );
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("sem sessão e sem occurrenceId: o retorno é a edição da partida", async () => {
    currentAuth = { status: "anonymous", user: null, logout: vi.fn() };
    renderView({ occurrenceId: null });

    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(
        `/login?redirect=${encodeURIComponent(`/matches/${MATCH_ID}/editar`)}`,
      ),
    );
  });

  it("carrega com ?occurrenceId= e mostra o nome da partida", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, fixture()));
    renderView();

    expect(await screen.findByTestId("editar-partida-name")).toHaveTextContent(
      "Pelada da Quarta",
    );
    expect(apiFetchMock).toHaveBeenCalledWith(
      `/api/v1/matches/${MATCH_ID}?occurrenceId=${OCC_ID}`,
      { signal: expect.anything() },
    );
  });

  it("sem occurrenceId carrega a partida sem query", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, fixture()));
    renderView({ occurrenceId: null });

    await screen.findByTestId("editar-partida-name");
    expect(apiFetchMock.mock.calls[0][0]).toBe(`/api/v1/matches/${MATCH_ID}`);
  });

  it("quem não organiza vê a mensagem e um link para o detalhe da data", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(200, fixture({ isOrganizer: false })),
    );
    renderView();

    const message = await screen.findByTestId("editar-partida-not-organizer");
    expect(message).toHaveTextContent(
      "Você não é o organizador desta partida.",
    );
    expect(
      screen.getByRole("link", { name: "Voltar para a partida" }),
    ).toHaveAttribute("href", `/matches/${MATCH_ID}?occurrenceId=${OCC_ID}`);
    expect(screen.queryByTestId("editar-partida-tab-occurrence")).toBeNull();
  });
});

describe("estados de carga", () => {
  it("404 mostra 'Partida não encontrada'", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(404, { type: "https://fecha11.app/errors/match-not-found" }),
    );
    renderView();
    expect(
      await screen.findByTestId("editar-partida-not-found"),
    ).toHaveTextContent("Partida não encontrada");
  });

  it("410 (partida cancelada) mostra a tela de cancelada e não o formulário", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(410, undefined));
    renderView();
    const cancelled = await screen.findByTestId("editar-partida-cancelled");
    expect(cancelled).toHaveTextContent("Esta partida foi cancelada");
    expect(cancelled).toHaveTextContent(
      "Partida cancelada não pode ser editada.",
    );
    expect(screen.queryByRole("tablist")).toBeNull();
  });

  it("erro de carga (500) mostra alerta e 'Tentar novamente' recarrega com sucesso", async () => {
    apiFetchMock
      .mockResolvedValueOnce(jsonResponse(500, undefined))
      .mockResolvedValueOnce(jsonResponse(200, fixture()));
    renderView();

    const alert = await screen.findByTestId("editar-partida-load-error");
    expect(alert).toHaveAttribute("role", "alert");
    fireEvent.click(screen.getByTestId("editar-partida-retry"));

    expect(await screen.findByTestId("editar-partida-name")).toHaveTextContent(
      "Pelada da Quarta",
    );
    expect(apiFetchMock).toHaveBeenCalledTimes(2);
  });

  it("falha de rede também cai no erro de carga com nova tentativa", async () => {
    apiFetchMock
      .mockRejectedValueOnce(new TypeError("Failed to fetch"))
      .mockResolvedValueOnce(jsonResponse(200, fixture()));
    renderView();

    expect(
      await screen.findByTestId("editar-partida-load-error"),
    ).toHaveTextContent(
      "Não foi possível carregar a partida agora. Tente novamente.",
    );
    fireEvent.click(screen.getByTestId("editar-partida-retry"));
    await screen.findByTestId("editar-partida-name");
  });
});

describe("abas ARIA", () => {
  it("partida com várias datas: 'Esta data' e 'Toda a série'; a primeira começa selecionada", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, fixture()));
    renderView();

    const occurrenceTab = await screen.findByTestId(
      "editar-partida-tab-occurrence",
    );
    const seriesTab = screen.getByTestId("editar-partida-tab-series");
    expect(occurrenceTab).toHaveTextContent("Esta data");
    expect(seriesTab).toHaveTextContent("Toda a série");
    expect(occurrenceTab).toHaveAttribute("aria-selected", "true");
    expect(seriesTab).toHaveAttribute("aria-selected", "false");
    expect(occurrenceTab).toHaveAttribute("tabindex", "0");
    expect(seriesTab).toHaveAttribute("tabindex", "-1");
    expect(screen.getByRole("tabpanel")).toHaveAttribute(
      "aria-labelledby",
      "editar-partida-tab-occurrence",
    );
    expect(
      screen.getByTestId("editar-partida-occurrence-form"),
    ).toBeInTheDocument();
  });

  it("partida de uma data só: rótulos 'Data e capacidade' e 'Dados da partida'", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(200, fixture({ occurrenceCount: 1 })),
    );
    renderView();

    expect(
      await screen.findByTestId("editar-partida-tab-occurrence"),
    ).toHaveTextContent("Data e capacidade");
    expect(screen.getByTestId("editar-partida-tab-series")).toHaveTextContent(
      "Dados da partida",
    );
  });

  it("seta para a direita muda de aba e move o foco; a última volta para a primeira", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, fixture()));
    renderView();
    const occurrenceTab = await screen.findByTestId(
      "editar-partida-tab-occurrence",
    );

    fireEvent.keyDown(occurrenceTab, { key: "ArrowRight" });

    const seriesTab = screen.getByTestId("editar-partida-tab-series");
    expect(seriesTab).toHaveAttribute("aria-selected", "true");
    expect(seriesTab).toHaveFocus();
    expect(
      screen.getByTestId("editar-partida-series-form"),
    ).toBeInTheDocument();

    fireEvent.keyDown(seriesTab, { key: "ArrowRight" });
    expect(occurrenceTab).toHaveAttribute("aria-selected", "true");
    expect(occurrenceTab).toHaveFocus();
  });

  it("seta para a esquerda na primeira aba vai para a última", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, fixture()));
    renderView();
    const occurrenceTab = await screen.findByTestId(
      "editar-partida-tab-occurrence",
    );

    fireEvent.keyDown(occurrenceTab, { key: "ArrowLeft" });

    expect(screen.getByTestId("editar-partida-tab-series")).toHaveAttribute(
      "aria-selected",
      "true",
    );
  });

  it("Home e End vão para a primeira e a última aba", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, fixture()));
    renderView();
    const occurrenceTab = await screen.findByTestId(
      "editar-partida-tab-occurrence",
    );
    const seriesTab = screen.getByTestId("editar-partida-tab-series");

    fireEvent.keyDown(occurrenceTab, { key: "End" });
    expect(seriesTab).toHaveAttribute("aria-selected", "true");
    expect(seriesTab).toHaveFocus();

    fireEvent.keyDown(seriesTab, { key: "Home" });
    expect(occurrenceTab).toHaveAttribute("aria-selected", "true");
    expect(occurrenceTab).toHaveFocus();
  });

  it("trocar de aba atualiza a URL com ?aba=serie sem recarregar; voltar tira o parâmetro", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, fixture()));
    renderView();
    const occurrenceTab = await screen.findByTestId(
      "editar-partida-tab-occurrence",
    );

    fireEvent.click(screen.getByTestId("editar-partida-tab-series"));
    expect(window.location.search).toContain("aba=serie");
    expect(window.location.search).toContain(`occurrenceId=${OCC_ID}`);
    expect(apiFetchMock).toHaveBeenCalledTimes(1);

    fireEvent.click(occurrenceTab);
    expect(window.location.search).not.toContain("aba=");
    expect(window.location.search).toContain(`occurrenceId=${OCC_ID}`);
  });

  it("?aba=serie abre direto na aba 'Toda a série'", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, fixture()));
    renderView({ initialTab: "series" });

    expect(
      await screen.findByTestId("editar-partida-tab-series"),
    ).toHaveAttribute("aria-selected", "true");
    expect(
      screen.getByTestId("editar-partida-series-form"),
    ).toBeInTheDocument();
    expect(screen.queryByTestId("editar-partida-occurrence-form")).toBeNull();
    expect(screen.getByRole("tabpanel")).toHaveAttribute(
      "aria-labelledby",
      "editar-partida-tab-series",
    );
  });

  it("aba 'Toda a série' sem endereço carregado mostra erro, sem o formulário", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(200, fixture({ address: null })),
    );
    renderView({ initialTab: "series" });

    expect(
      await screen.findByText(
        "Não foi possível carregar o endereço da partida. Recarregue a página.",
      ),
    ).toBeInTheDocument();
    expect(screen.queryByTestId("editar-partida-series-form")).toBeNull();
  });
});
