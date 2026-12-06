import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import RedefinirSenhaPage from "@/app/redefinir-senha/page";

/**
 * Teste de componente da tela "redefinir senha" (Tester, Fatia 2 da
 * `.plans/0004-password-recovery-change-plan.md`, R3/R4 e achados I5/M10).
 * Cobre: estado de erro "link inválido ou expirado" com link para
 * `/esqueci-minha-senha` (I5), limpeza da query string via `router.replace`
 * (M10), envio de `userId`/`token` lidos da URL, e o estado de sucesso.
 *
 * `next/navigation` é mockado: `useSearchParams` devolve os valores da
 * query string do teste e `useRouter().replace` é um spy.
 */

const replaceMock = vi.fn();
let currentParams = new URLSearchParams();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: vi.fn() }),
  useSearchParams: () => currentParams,
}));

const INVALID_LINK_TYPE =
  "https://fecha11.app/errors/invalid-or-expired-reset-link";
const USER_ID = "3f2c8a1e-7b4d-4e9a-9c1f-2a6b5d8e0f11";
const TOKEN = "dG9rZW4tZGUtdGVzdGU_AAA-BBB";

function fillAndSubmit(password: string, confirmation: string) {
  fireEvent.change(screen.getByTestId("redefinir-senha-new-password-input"), {
    target: { value: password },
  });
  fireEvent.change(screen.getByTestId("redefinir-senha-confirmation-input"), {
    target: { value: confirmation },
  });
  fireEvent.click(screen.getByTestId("redefinir-senha-submit"));
}

describe("RedefinirSenhaPage", () => {
  beforeEach(() => {
    currentParams = new URLSearchParams({ userId: USER_ID, token: TOKEN });
    replaceMock.mockReset();
    vi.stubGlobal("fetch", vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("limpa a query string via router.replace ao montar (M10), sem expor o token na URL", async () => {
    render(<RedefinirSenhaPage />);

    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith("/redefinir-senha", {
        scroll: false,
      }),
    );
    expect(replaceMock).toHaveBeenCalledTimes(1);
  });

  it("envia userId e token (lidos da URL antes da limpeza) junto com a nova senha", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(new Response(null, { status: 200 }));

    render(<RedefinirSenhaPage />);
    fillAndSubmit("Nova-Senha#2027-B2", "Nova-Senha#2027-B2");

    await waitFor(() =>
      expect(screen.getByTestId("redefinir-senha-status")).toHaveTextContent(
        "Senha redefinida com sucesso",
      ),
    );

    expect(fetch).toHaveBeenCalledTimes(1);
    const [url, init] = vi.mocked(fetch).mock.calls[0];
    expect(String(url)).toMatch(/\/api\/v1\/auth\/reset-password$/);
    expect(init?.method).toBe("POST");
    expect(JSON.parse(String(init?.body))).toEqual({
      userId: USER_ID,
      token: TOKEN,
      newPassword: "Nova-Senha#2027-B2",
      newPasswordConfirmation: "Nova-Senha#2027-B2",
    });
  });

  it("no estado de sucesso oferece link para /login", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(new Response(null, { status: 200 }));

    render(<RedefinirSenhaPage />);
    fillAndSubmit("Nova-Senha#2027-B2", "Nova-Senha#2027-B2");

    const loginLink = await screen.findByTestId("redefinir-senha-login-link");
    expect(loginLink).toHaveAttribute("href", "/login");
  });

  it("link inválido/expirado (400 invalid-or-expired-reset-link) mostra link para /esqueci-minha-senha (I5)", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(
        JSON.stringify({
          type: INVALID_LINK_TYPE,
          title: "Link inválido ou expirado",
        }),
        {
          status: 400,
          headers: { "Content-Type": "application/problem+json" },
        },
      ),
    );

    render(<RedefinirSenhaPage />);
    fillAndSubmit("Nova-Senha#2027-B2", "Nova-Senha#2027-B2");

    const resendLink = await screen.findByTestId("redefinir-senha-resend-link");
    expect(resendLink).toHaveAttribute("href", "/esqueci-minha-senha");
    expect(screen.getByTestId("redefinir-senha-status")).toHaveTextContent(
      "O link de redefinição de senha é inválido ou expirou.",
    );
    // O formulário some nesse estado: não há o que reenviar com este link.
    expect(
      screen.queryByTestId("redefinir-senha-form"),
    ).not.toBeInTheDocument();
  });

  it("senha fraca (400 ValidationProblemDetails) mostra as mensagens e mantém o formulário", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(
        JSON.stringify({
          type: "https://tools.ietf.org/html/rfc9110#section-15.5.1",
          errors: {
            PasswordTooShort: ["A senha deve ter pelo menos 8 caracteres."],
          },
        }),
        {
          status: 400,
          headers: { "Content-Type": "application/problem+json" },
        },
      ),
    );

    render(<RedefinirSenhaPage />);
    fillAndSubmit("fraca", "fraca");

    const error = await screen.findByTestId("redefinir-senha-error");
    expect(error).toHaveTextContent(
      "A senha deve ter pelo menos 8 caracteres.",
    );
    expect(screen.getByTestId("redefinir-senha-form")).toBeInTheDocument();
    expect(
      screen.queryByTestId("redefinir-senha-resend-link"),
    ).not.toBeInTheDocument();
  });

  it("confirmação diferente da senha é recusada no front, sem chamar a API", () => {
    render(<RedefinirSenhaPage />);
    fillAndSubmit("Nova-Senha#2027-B2", "outra-coisa");

    expect(fetch).not.toHaveBeenCalled();
    expect(screen.getByTestId("redefinir-senha-error")).toHaveTextContent(
      "A confirmação de senha não corresponde à senha informada.",
    );
  });
});
