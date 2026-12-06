import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import EsqueciMinhaSenhaPage from "@/app/esqueci-minha-senha/page";

/**
 * Teste de componente da tela "esqueci minha senha" (Tester, Fatia 1 da
 * `.plans/0004-password-recovery-change-plan.md`, R1/R2). Cobre o campo de
 * e-mail, o POST para `forgot-password` e a mensagem de sucesso genérica,
 * que não revela se o e-mail existe — inclusive quando a requisição falha.
 */

const GENERIC_MESSAGE =
  "Se o e-mail existir em nossa base, enviamos um link para redefinir sua senha.";

describe("EsqueciMinhaSenhaPage", () => {
  beforeEach(() => {
    vi.stubGlobal("fetch", vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("renderiza o campo de e-mail e o botão de envio, sem mensagem de sucesso no início", () => {
    render(<EsqueciMinhaSenhaPage />);

    expect(screen.getByTestId("esqueci-senha-email-input")).toBeInTheDocument();
    expect(screen.getByTestId("esqueci-senha-submit")).toBeInTheDocument();
    expect(
      screen.queryByTestId("esqueci-senha-feedback"),
    ).not.toBeInTheDocument();
  });

  it("envia POST em forgot-password com o e-mail informado e mostra a mensagem genérica", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(new Response(null, { status: 202 }));

    render(<EsqueciMinhaSenhaPage />);
    fireEvent.change(screen.getByTestId("esqueci-senha-email-input"), {
      target: { value: "maria@example.com" },
    });
    fireEvent.click(screen.getByTestId("esqueci-senha-submit"));

    await waitFor(() =>
      expect(screen.getByTestId("esqueci-senha-feedback")).toHaveTextContent(
        GENERIC_MESSAGE,
      ),
    );

    expect(fetch).toHaveBeenCalledTimes(1);
    const [url, init] = vi.mocked(fetch).mock.calls[0];
    expect(String(url)).toMatch(/\/api\/v1\/auth\/forgot-password$/);
    expect(init?.method).toBe("POST");
    expect(JSON.parse(String(init?.body))).toEqual({
      email: "maria@example.com",
    });
  });

  it("mostra a mesma mensagem genérica mesmo se a requisição falhar (não revela existência)", async () => {
    vi.mocked(fetch).mockRejectedValueOnce(new TypeError("Failed to fetch"));

    render(<EsqueciMinhaSenhaPage />);
    fireEvent.change(screen.getByTestId("esqueci-senha-email-input"), {
      target: { value: "inexistente@example.com" },
    });
    fireEvent.click(screen.getByTestId("esqueci-senha-submit"));

    await waitFor(() =>
      expect(screen.getByTestId("esqueci-senha-feedback")).toHaveTextContent(
        GENERIC_MESSAGE,
      ),
    );
  });

  it("não envia nada quando o campo de e-mail está vazio (botão desabilitado)", () => {
    render(<EsqueciMinhaSenhaPage />);

    expect(screen.getByTestId("esqueci-senha-submit")).toBeDisabled();
    fireEvent.submit(screen.getByTestId("esqueci-senha-form"));

    expect(fetch).not.toHaveBeenCalled();
    expect(
      screen.queryByTestId("esqueci-senha-feedback"),
    ).not.toBeInTheDocument();
  });
});
