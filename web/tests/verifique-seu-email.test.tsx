import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import VerifiqueSeuEmailPage from "@/app/verifique-seu-email/page";

/**
 * Teste de componente da tela "verifique seu e-mail" (Tester, Fatia 4 da
 * `.plans/0002-user-registration-email-verification-plan.md`, R6). Cobre o
 * botão de reenvio sem depender do back: a regra de R2 (sempre mostrar a
 * mesma mensagem genérica, mesmo se a requisição falhar) é de UI e não é
 * coberta pelo E2E, que já consome o limite de 5 req/min por IP do rate
 * limiter (ver `web/e2e/register.spec.ts`). Também cobre o campo de e-mail
 * editável quando a página é acessada sem `email` pronto na query string
 * (critério de aceite da spec — "link expirado → oferece reenviar de
 * verdade", chegada pelo link de `/confirmar-email`, não pelo redirect de
 * `/cadastro`).
 */

let currentSearch = "email=maria%40example.com";

vi.mock("next/navigation", () => ({
  useSearchParams: () => new URLSearchParams(currentSearch),
}));

const GENERIC_RESEND_MESSAGE =
  "Se o e-mail existir em nossa base, um novo link foi enviado.";

describe("VerifiqueSeuEmailPage", () => {
  beforeEach(() => {
    currentSearch = "email=maria%40example.com";
    vi.stubGlobal("fetch", vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("mostra o e-mail recebido pela query string", () => {
    render(<VerifiqueSeuEmailPage />);

    expect(screen.getByTestId("verifique-seu-email-card")).toHaveTextContent(
      "maria@example.com",
    );
    expect(screen.queryByTestId("resend-feedback")).not.toBeInTheDocument();
  });

  it("reenvia o e-mail via POST em resend-verification com o e-mail da tela", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(new Response(null, { status: 202 }));

    render(<VerifiqueSeuEmailPage />);
    fireEvent.click(screen.getByTestId("resend-button"));

    await waitFor(() => expect(fetch).toHaveBeenCalledTimes(1));
    const [url, init] = vi.mocked(fetch).mock.calls[0];
    expect(String(url)).toMatch(/\/api\/v1\/auth\/resend-verification$/);
    expect(init?.method).toBe("POST");
    expect(JSON.parse(String(init?.body))).toEqual({
      email: "maria@example.com",
    });
  });

  it("mostra a mensagem genérica de sucesso depois do reenvio (202)", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(new Response(null, { status: 202 }));

    render(<VerifiqueSeuEmailPage />);
    fireEvent.click(screen.getByTestId("resend-button"));

    expect(await screen.findByTestId("resend-feedback")).toHaveTextContent(
      GENERIC_RESEND_MESSAGE,
    );
  });

  it("mostra a mesma mensagem genérica mesmo se a requisição de reenvio falhar (R2)", async () => {
    vi.mocked(fetch).mockRejectedValueOnce(new TypeError("Failed to fetch"));

    render(<VerifiqueSeuEmailPage />);
    fireEvent.click(screen.getByTestId("resend-button"));

    expect(await screen.findByTestId("resend-feedback")).toHaveTextContent(
      GENERIC_RESEND_MESSAGE,
    );
  });

  it("desabilita o botão enquanto o reenvio está em andamento", async () => {
    let resolveFetch: (value: Response) => void = () => {};
    vi.mocked(fetch).mockReturnValueOnce(
      new Promise<Response>((resolve) => {
        resolveFetch = resolve;
      }),
    );

    render(<VerifiqueSeuEmailPage />);
    fireEvent.click(screen.getByTestId("resend-button"));

    const button = screen.getByTestId("resend-button");
    expect(button).toBeDisabled();
    expect(button).toHaveTextContent("Reenviando");

    resolveFetch(new Response(null, { status: 202 }));
    expect(await screen.findByTestId("resend-feedback")).toBeInTheDocument();
    expect(screen.getByTestId("resend-button")).not.toBeDisabled();
  });

  describe("sem e-mail pronto na query string", () => {
    beforeEach(() => {
      currentSearch = "";
      vi.stubGlobal("fetch", vi.fn());
    });

    it("mostra um campo de e-mail editável em vez do e-mail fixo", () => {
      render(<VerifiqueSeuEmailPage />);

      expect(screen.getByTestId("resend-email-input")).toBeInTheDocument();
      expect(screen.queryByText("maria@example.com")).not.toBeInTheDocument();
    });

    it("mantém o botão de reenvio desabilitado até o e-mail ser preenchido", () => {
      render(<VerifiqueSeuEmailPage />);

      expect(screen.getByTestId("resend-button")).toBeDisabled();

      fireEvent.change(screen.getByTestId("resend-email-input"), {
        target: { value: "joao@example.com" },
      });

      expect(screen.getByTestId("resend-button")).not.toBeDisabled();
    });

    it("reenvia para o e-mail digitado no campo, nunca para uma string vazia", async () => {
      vi.mocked(fetch).mockResolvedValueOnce(
        new Response(null, { status: 202 }),
      );

      render(<VerifiqueSeuEmailPage />);
      fireEvent.change(screen.getByTestId("resend-email-input"), {
        target: { value: "joao@example.com" },
      });
      fireEvent.click(screen.getByTestId("resend-button"));

      await waitFor(() => expect(fetch).toHaveBeenCalledTimes(1));
      const [, init] = vi.mocked(fetch).mock.calls[0];
      expect(JSON.parse(String(init?.body))).toEqual({
        email: "joao@example.com",
      });

      expect(await screen.findByTestId("resend-feedback")).toHaveTextContent(
        GENERIC_RESEND_MESSAGE,
      );
    });
  });
});
