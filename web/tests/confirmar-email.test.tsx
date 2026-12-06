import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import ConfirmarEmailPage from "@/app/confirmar-email/page";

/**
 * Teste de componente da tela de confirmação de e-mail (Tester, Fatia 4 da
 * `.plans/0002-user-registration-email-verification-plan.md`, R5 e R9). Cobre
 * na UI o que o back já prova: sucesso, clique duplicado (200
 * `alreadyVerified: true` tratado como sucesso, não erro), link inválido ou
 * expirado (400 → mensagem única, com link real de reenvio) e rate limit
 * (429 → mensagem própria, não confundida com link inválido/erro de rede).
 * Não usa rede real: o E2E (`web/e2e/register.spec.ts`) já consome o limite
 * de 5 req/min por IP.
 */

let currentSearch =
  "userId=11111111-1111-1111-1111-111111111111&token=abc_DEF-123";

vi.mock("next/navigation", () => ({
  useSearchParams: () => new URLSearchParams(currentSearch),
}));

const SUCCESS_TEXT = "Conta verificada! Você já pode entrar no Fecha11.";
const INVALID_LINK_TEXT = "O link de verificação é inválido ou expirou.";
const RATE_LIMITED_TEXT =
  "Muitas tentativas. Aguarde um instante e tente de novo.";
const NETWORK_TEXT =
  "Não foi possível falar com o servidor agora. Verifique sua conexão ou tente novamente em instantes.";

describe("ConfirmarEmailPage", () => {
  beforeEach(() => {
    currentSearch =
      "userId=11111111-1111-1111-1111-111111111111&token=abc_DEF-123";
    vi.stubGlobal("fetch", vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("envia userId e token da query string para confirm-email", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(JSON.stringify({ alreadyVerified: false }), { status: 200 }),
    );

    render(<ConfirmarEmailPage />);

    await waitFor(() => expect(fetch).toHaveBeenCalled());
    const [url, init] = vi.mocked(fetch).mock.calls[0];
    expect(String(url)).toMatch(/\/api\/v1\/auth\/confirm-email$/);
    expect(init?.method).toBe("POST");
    expect(JSON.parse(String(init?.body))).toEqual({
      userId: "11111111-1111-1111-1111-111111111111",
      token: "abc_DEF-123",
    });
  });

  it("mostra 'conta verificada' na primeira confirmação (200, alreadyVerified=false)", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(JSON.stringify({ alreadyVerified: false }), { status: 200 }),
    );

    render(<ConfirmarEmailPage />);

    expect(
      await screen.findByTestId("confirmar-email-status"),
    ).toHaveTextContent(SUCCESS_TEXT);
  });

  it("R9: clique duplicado (200, alreadyVerified=true) mostra o mesmo sucesso, nunca erro", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(JSON.stringify({ alreadyVerified: true }), { status: 200 }),
    );

    render(<ConfirmarEmailPage />);

    const status = await screen.findByTestId("confirmar-email-status");
    expect(status).toHaveTextContent(SUCCESS_TEXT);
    expect(status).not.toHaveTextContent(/inválido|expirou|erro/i);
  });

  it("R9: segundo clique no mesmo link, em nova carga da página, também mostra sucesso", async () => {
    vi.mocked(fetch)
      .mockResolvedValueOnce(
        new Response(JSON.stringify({ alreadyVerified: false }), {
          status: 200,
        }),
      )
      .mockResolvedValueOnce(
        new Response(JSON.stringify({ alreadyVerified: true }), {
          status: 200,
        }),
      );

    const first = render(<ConfirmarEmailPage />);
    expect(
      await screen.findByTestId("confirmar-email-status"),
    ).toHaveTextContent(SUCCESS_TEXT);
    first.unmount();

    render(<ConfirmarEmailPage />);
    expect(
      await screen.findByTestId("confirmar-email-status"),
    ).toHaveTextContent(SUCCESS_TEXT);
    expect(fetch).toHaveBeenCalledTimes(2);
  });

  it("link inválido ou expirado (400) mostra a mensagem de erro e um link real para reenvio", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(
        JSON.stringify({
          title: "Link inválido ou expirado",
          status: 400,
        }),
        { status: 400 },
      ),
    );

    render(<ConfirmarEmailPage />);

    const status = await screen.findByTestId("confirmar-email-status");
    expect(status).toHaveTextContent(INVALID_LINK_TEXT);
    expect(status).not.toHaveTextContent(SUCCESS_TEXT);

    const resendLink = screen.getByTestId("resend-link");
    expect(resendLink).toHaveAttribute("href", "/verifique-seu-email");
  });

  it("limite de requisições (429) mostra mensagem própria, sem link de reenvio e sem confundir com link inválido", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(
        JSON.stringify({
          title: "Muitas requisições",
          status: 429,
        }),
        { status: 429 },
      ),
    );

    render(<ConfirmarEmailPage />);

    const status = await screen.findByTestId("confirmar-email-status");
    expect(status).toHaveTextContent(RATE_LIMITED_TEXT);
    expect(status).not.toHaveTextContent(INVALID_LINK_TEXT);
    expect(screen.queryByTestId("resend-link")).not.toBeInTheDocument();
  });

  it("falha de rede mostra mensagem de erro de conexão, não de link inválido", async () => {
    vi.mocked(fetch).mockRejectedValueOnce(new TypeError("Failed to fetch"));

    render(<ConfirmarEmailPage />);

    const status = await screen.findByTestId("confirmar-email-status");
    expect(status).toHaveTextContent(NETWORK_TEXT);
    expect(status).not.toHaveTextContent(INVALID_LINK_TEXT);
    expect(screen.queryByTestId("resend-link")).not.toBeInTheDocument();
  });
});
