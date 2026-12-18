import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { SharePanel, type SharePanelProps } from "@/components/share-panel";

/**
 * Tester, Fatia 5 (R11, R18): painel de compartilhamento. Link curto na
 * caixa, copiar com retorno visível, botão nativo só com `navigator.share`,
 * atalhos WhatsApp/Telegram com href e `rel` seguros, e "Gerar novo link"
 * com confirmação, atualização do link e erro (429) sem trocar o link.
 */

const apiFetch = vi.fn();
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetch(...args),
}));

const MATCH_ID = "7b9c1d2e-1111-4222-8333-444455556666";
const GUID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const ORIGIN = window.location.origin;

function setNavigator(name: "share" | "clipboard", value: unknown) {
  Object.defineProperty(navigator, name, {
    configurable: true,
    writable: true,
    value,
  });
}

function removeNavigator(name: "share" | "clipboard") {
  Reflect.deleteProperty(navigator, name);
}

function baseProps(overrides: Partial<SharePanelProps> = {}): SharePanelProps {
  return {
    open: true,
    onClose: vi.fn(),
    shareCode: "abcdefgh",
    name: "Pelada da Quarta",
    startsAt: "2026-12-23T22:00:00Z",
    neighborhood: "Pinheiros",
    city: "São Paulo",
    occurrenceId: null,
    canRegenerate: false,
    matchId: MATCH_ID,
    onRegenerated: vi.fn(),
    ...overrides,
  };
}

const urlInput = () =>
  screen.getByTestId("share-panel-url") as HTMLInputElement;

describe("SharePanel (spec 0038, R11, R18)", () => {
  beforeEach(() => {
    apiFetch.mockReset();
    removeNavigator("share");
    removeNavigator("clipboard");
  });

  it("renderiza com open e mostra o link curto correto", () => {
    render(<SharePanel {...baseProps()} />);
    expect(screen.getByTestId("share-panel")).toBeInTheDocument();
    expect(urlInput().value).toBe(`${ORIGIN}/p/abcdefgh`);
  });

  it("inclui ?occurrenceId= quando a data é informada", () => {
    render(<SharePanel {...baseProps({ occurrenceId: GUID })} />);
    expect(urlInput().value).toBe(`${ORIGIN}/p/abcdefgh?occurrenceId=${GUID}`);
  });

  it("'Copiar link' chama clipboard.writeText com o link e mostra 'Link copiado'", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    setNavigator("clipboard", { writeText });
    render(<SharePanel {...baseProps()} />);

    fireEvent.click(screen.getByTestId("share-panel-copy"));

    expect(await screen.findByText("Link copiado")).toBeInTheDocument();
    expect(writeText).toHaveBeenCalledWith(`${ORIGIN}/p/abcdefgh`);
  });

  it("falha do clipboard mostra 'Não foi possível copiar o link'", async () => {
    setNavigator("clipboard", {
      writeText: vi.fn().mockRejectedValue(new Error("denied")),
    });
    render(<SharePanel {...baseProps()} />);

    fireEvent.click(screen.getByTestId("share-panel-copy"));

    expect(
      await screen.findByText("Não foi possível copiar o link"),
    ).toBeInTheDocument();
  });

  it("sem navigator.share, o botão 'Compartilhar' não aparece", () => {
    render(<SharePanel {...baseProps()} />);
    expect(screen.queryByTestId("share-panel-native")).toBeNull();
  });

  it("com navigator.share, o botão aparece e chama share com o link", async () => {
    const share = vi.fn().mockResolvedValue(undefined);
    setNavigator("share", share);
    render(<SharePanel {...baseProps()} />);

    fireEvent.click(screen.getByTestId("share-panel-native"));

    await waitFor(() => expect(share).toHaveBeenCalledTimes(1));
    expect(share.mock.calls[0][0]).toMatchObject({
      title: "Pelada da Quarta",
      url: `${ORIGIN}/p/abcdefgh`,
    });
  });

  it("AbortError (cancelar a folha) não mostra erro", async () => {
    setNavigator(
      "share",
      vi.fn().mockRejectedValue(new DOMException("cancelled", "AbortError")),
    );
    render(<SharePanel {...baseProps()} />);

    fireEvent.click(screen.getByTestId("share-panel-native"));

    await waitFor(() => expect(navigator.share).toHaveBeenCalled());
    expect(
      screen.queryByText("Não foi possível compartilhar o link"),
    ).toBeNull();
  });

  it("outra falha do share mostra erro", async () => {
    setNavigator("share", vi.fn().mockRejectedValue(new Error("boom")));
    render(<SharePanel {...baseProps()} />);

    fireEvent.click(screen.getByTestId("share-panel-native"));

    expect(
      await screen.findByText("Não foi possível compartilhar o link"),
    ).toBeInTheDocument();
  });

  it("WhatsApp e Telegram têm href correto e rel='noopener noreferrer'", () => {
    render(<SharePanel {...baseProps()} />);
    const shareUrl = `${ORIGIN}/p/abcdefgh`;

    const wa = screen.getByTestId("share-panel-whatsapp");
    expect(wa.tagName).toBe("A");
    expect(wa).toHaveAttribute("target", "_blank");
    expect(wa).toHaveAttribute("rel", "noopener noreferrer");
    const waHref = new URL(wa.getAttribute("href") ?? "");
    expect(`${waHref.origin}${waHref.pathname}`).toBe("https://wa.me/");
    const waText = waHref.searchParams.get("text") ?? "";
    expect(waText).toContain("Pelada da Quarta");
    expect(waText).toContain(shareUrl);
    expect(waText).toContain("Pinheiros, São Paulo");

    const tg = screen.getByTestId("share-panel-telegram");
    expect(tg.tagName).toBe("A");
    expect(tg).toHaveAttribute("target", "_blank");
    expect(tg).toHaveAttribute("rel", "noopener noreferrer");
    const tgHref = new URL(tg.getAttribute("href") ?? "");
    expect(`${tgHref.origin}${tgHref.pathname}`).toBe("https://t.me/share/url");
    expect(tgHref.searchParams.get("url")).toBe(shareUrl);
    expect(tgHref.searchParams.get("text")).toContain("Pelada da Quarta");
  });

  it("'Gerar novo link' só aparece com canRegenerate", () => {
    const { unmount } = render(<SharePanel {...baseProps()} />);
    expect(screen.queryByTestId("share-panel-regenerate")).toBeNull();
    unmount();

    render(<SharePanel {...baseProps({ canRegenerate: true })} />);
    expect(screen.getByTestId("share-panel-regenerate")).toBeInTheDocument();
  });

  it("'Gerar novo link' pede confirmação antes de chamar a API", () => {
    render(<SharePanel {...baseProps({ canRegenerate: true })} />);

    fireEvent.click(screen.getByTestId("share-panel-regenerate"));

    expect(apiFetch).not.toHaveBeenCalled();
    expect(
      screen.getByTestId("share-panel-regenerate-confirm"),
    ).toBeInTheDocument();
  });

  it("cancelar a confirmação não chama a API", () => {
    render(<SharePanel {...baseProps({ canRegenerate: true })} />);

    fireEvent.click(screen.getByTestId("share-panel-regenerate"));
    fireEvent.click(screen.getByTestId("share-panel-regenerate-cancel"));

    expect(apiFetch).not.toHaveBeenCalled();
    expect(screen.getByTestId("share-panel-regenerate")).toBeInTheDocument();
  });

  it("confirmar atualiza o link, chama onRegenerated e mostra a confirmação", async () => {
    apiFetch.mockResolvedValue(
      new Response(JSON.stringify({ shareCode: "zyxwvuts" }), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      }),
    );
    const onRegenerated = vi.fn();
    render(
      <SharePanel {...baseProps({ canRegenerate: true, onRegenerated })} />,
    );

    fireEvent.click(screen.getByTestId("share-panel-regenerate"));
    fireEvent.click(screen.getByTestId("share-panel-regenerate-confirm"));

    expect(await screen.findByText(/Novo link gerado/)).toBeInTheDocument();
    expect(urlInput().value).toBe(`${ORIGIN}/p/zyxwvuts`);
    expect(onRegenerated).toHaveBeenCalledWith("zyxwvuts");
    expect(apiFetch).toHaveBeenCalledWith(
      `/api/v1/matches/${MATCH_ID}/share-code/regenerate`,
      { method: "POST" },
    );
  });

  it("429 mostra erro, mantém o link antigo e não chama onRegenerated", async () => {
    apiFetch.mockResolvedValue(new Response("", { status: 429 }));
    const onRegenerated = vi.fn();
    render(
      <SharePanel {...baseProps({ canRegenerate: true, onRegenerated })} />,
    );

    fireEvent.click(screen.getByTestId("share-panel-regenerate"));
    fireEvent.click(screen.getByTestId("share-panel-regenerate-confirm"));

    expect(await screen.findByText(/instantes/)).toBeInTheDocument();
    expect(urlInput().value).toBe(`${ORIGIN}/p/abcdefgh`);
    expect(onRegenerated).not.toHaveBeenCalled();
  });
});
