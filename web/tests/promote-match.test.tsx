import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { PromoteMatch } from "@/components/promote-match";

/**
 * Tester, Fatia 7 (R10, R11, R18): bloco "Divulgar sua pelada" da tela de
 * sucesso da criação. Link curto visível, copiar com retorno, abrir o painel
 * e "Gerar novo link" refletido no bloco. Painel real (não mockado); só a
 * chamada de API e o clipboard são simulados.
 */

const apiFetch = vi.fn();
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetch(...args),
}));

const MATCH_ID = "7b9c1d2e-1111-4222-8333-444455556666";
const ORIGIN = window.location.origin;

function setClipboard(value: unknown) {
  Object.defineProperty(navigator, "clipboard", {
    configurable: true,
    writable: true,
    value,
  });
}

function baseProps() {
  return {
    matchId: MATCH_ID,
    shareCode: "abcdefgh",
    name: "Pelada da Quarta",
    startsAt: "2026-12-23T22:00:00Z",
    neighborhood: "Pinheiros",
    city: "São Paulo",
  };
}

describe("PromoteMatch (Divulgar sua pelada)", () => {
  beforeEach(() => {
    apiFetch.mockReset();
    setClipboard(undefined);
  });

  it("mostra o título e o link curto pronto", () => {
    render(<PromoteMatch {...baseProps()} />);

    expect(
      screen.getByRole("heading", { name: "Divulgar sua pelada" }),
    ).toBeInTheDocument();
    expect(screen.getByTestId("criar-partida-divulgar-link")).toHaveTextContent(
      `${ORIGIN}/p/abcdefgh`,
    );
  });

  it("'Copiar link' grava o link e mostra 'Link copiado'", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    setClipboard({ writeText });
    render(<PromoteMatch {...baseProps()} />);

    fireEvent.click(screen.getByTestId("criar-partida-divulgar-copy"));

    await waitFor(() =>
      expect(
        screen.getByTestId("criar-partida-divulgar-feedback"),
      ).toHaveTextContent("Link copiado"),
    );
    expect(writeText).toHaveBeenCalledWith(`${ORIGIN}/p/abcdefgh`);
  });

  it("falha ao copiar mostra 'Não foi possível copiar o link'", async () => {
    setClipboard({ writeText: vi.fn().mockRejectedValue(new Error("negado")) });
    render(<PromoteMatch {...baseProps()} />);

    fireEvent.click(screen.getByTestId("criar-partida-divulgar-copy"));

    await waitFor(() =>
      expect(
        screen.getByTestId("criar-partida-divulgar-feedback"),
      ).toHaveTextContent("Não foi possível copiar o link"),
    );
  });

  it("'Compartilhar' abre o painel com o mesmo link", () => {
    render(<PromoteMatch {...baseProps()} />);
    expect(screen.queryByTestId("share-panel")).not.toBeInTheDocument();

    fireEvent.click(screen.getByTestId("criar-partida-divulgar-share"));

    const panel = screen.getByTestId("share-panel");
    expect(panel).toBeInTheDocument();
    expect(screen.getByTestId("share-panel-url")).toHaveValue(
      `${ORIGIN}/p/abcdefgh`,
    );
  });

  it("'Gerar novo link' no painel atualiza o bloco e o painel com o código novo", async () => {
    apiFetch.mockResolvedValue(
      new Response(JSON.stringify({ shareCode: "zyxwvuts" }), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      }),
    );
    render(<PromoteMatch {...baseProps()} />);

    fireEvent.click(screen.getByTestId("criar-partida-divulgar-share"));
    fireEvent.click(screen.getByTestId("share-panel-regenerate"));
    fireEvent.click(screen.getByTestId("share-panel-regenerate-confirm"));

    await waitFor(() =>
      expect(
        screen.getByTestId("criar-partida-divulgar-link"),
      ).toHaveTextContent(`${ORIGIN}/p/zyxwvuts`),
    );
    expect(screen.getByTestId("share-panel-url")).toHaveValue(
      `${ORIGIN}/p/zyxwvuts`,
    );
    expect(apiFetch).toHaveBeenCalledWith(
      `/api/v1/matches/${MATCH_ID}/share-code/regenerate`,
      { method: "POST" },
    );
    // o painel só é aberto pelo organizador da própria tela de sucesso
    const panel = screen.getByTestId("share-panel");
    expect(
      within(panel).getByTestId("share-panel-regenerate"),
    ).toBeInTheDocument();
  });
});
