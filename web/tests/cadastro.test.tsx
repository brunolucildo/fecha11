import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import CadastroPage from "@/app/cadastro/page";

/**
 * Teste de componente do formulário de cadastro (Fatia 4,
 * `.plans/0002-user-registration-email-verification-plan.md`, R1), seguindo
 * o único padrão de teste de componente já existente no projeto
 * (`tests/page.test.tsx`: Vitest + Testing Library). Cobre renderização dos
 * campos e os 2 estados de erro do contrato HTTP (`400`/`409`) sem precisar
 * de um back-end real — isso é coberto pelo E2E (`e2e/register.spec.ts`).
 */

const pushMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: pushMock }),
  useSearchParams: () => new URLSearchParams(),
}));

function fillForm() {
  fireEvent.change(screen.getByLabelText("Nome completo"), {
    target: { value: "Maria Silva" },
  });
  fireEvent.change(screen.getByLabelText("E-mail"), {
    target: { value: "maria@example.com" },
  });
  fireEvent.change(screen.getByLabelText("Senha"), {
    target: { value: "Senha@123" },
  });
  fireEvent.change(screen.getByLabelText("Confirmar senha"), {
    target: { value: "Senha@123" },
  });
}

describe("CadastroPage", () => {
  beforeEach(() => {
    pushMock.mockClear();
    vi.stubGlobal("fetch", vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("renderiza nome completo, e-mail, senha e confirmação de senha", () => {
    render(<CadastroPage />);

    expect(screen.getByLabelText("Nome completo")).toBeInTheDocument();
    expect(screen.getByLabelText("E-mail")).toBeInTheDocument();
    expect(screen.getByLabelText("Senha")).toBeInTheDocument();
    expect(screen.getByLabelText("Confirmar senha")).toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: "Criar conta" }),
    ).toBeInTheDocument();
  });

  it("redireciona para /verifique-seu-email ao receber 201", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(JSON.stringify({ id: "1", email: "maria@example.com" }), {
        status: 201,
      }),
    );

    render(<CadastroPage />);
    fillForm();
    fireEvent.click(screen.getByRole("button", { name: "Criar conta" }));

    await waitFor(() =>
      expect(pushMock).toHaveBeenCalledWith(
        "/verifique-seu-email?email=maria%40example.com",
      ),
    );
  });

  it("mostra a mensagem genérica de e-mail já cadastrado ao receber 409", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(JSON.stringify({ title: "E-mail já cadastrado" }), {
        status: 409,
      }),
    );

    render(<CadastroPage />);
    fillForm();
    fireEvent.click(screen.getByRole("button", { name: "Criar conta" }));

    expect(await screen.findByTestId("cadastro-error")).toHaveTextContent(
      "E-mail já cadastrado",
    );
  });

  it("mostra as mensagens de validação do back ao receber 400", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(
        JSON.stringify({
          errors: {
            PasswordTooShort: ["A senha precisa ter no mínimo 8 caracteres."],
          },
        }),
        { status: 400 },
      ),
    );

    render(<CadastroPage />);
    fillForm();
    fireEvent.click(screen.getByRole("button", { name: "Criar conta" }));

    expect(await screen.findByTestId("cadastro-error")).toHaveTextContent(
      "A senha precisa ter no mínimo 8 caracteres.",
    );
  });
});
