import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import CadastroPage from "@/app/cadastro/page";
import ConfirmarEmailPage from "@/app/confirmar-email/page";

/**
 * Tester, Fatia 4 da `.plans/0002-user-registration-email-verification-plan.md`
 * (R8, lado do front): o front não pode escrever senha nem token de
 * confirmação em nenhum console durante o fluxo. Espiona todos os métodos de
 * `console` e confere os argumentos. Não faz asserção de "console vazio"
 * porque o React pode emitir avisos próprios em teste; a asserção é só sobre
 * o conteúdo sensível.
 */

const PASSWORD = "Senha@123";
const TOKEN = "tok_SECRETO_9f8e7d";
const USER_ID = "22222222-2222-2222-2222-222222222222";

let currentSearch = "";
const pushMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: pushMock }),
  useSearchParams: () => new URLSearchParams(currentSearch),
}));

const METHODS = ["log", "info", "warn", "error", "debug"] as const;

function allConsoleArgs(
  spies: Record<string, { mock: { calls: unknown[][] } }>,
) {
  return Object.values(spies).flatMap((spy) =>
    spy.mock.calls.map((args) => args.map((arg) => String(arg)).join(" ")),
  );
}

describe("front não loga segredos (R8)", () => {
  let spies: Record<string, ReturnType<typeof vi.spyOn>>;

  beforeEach(() => {
    pushMock.mockClear();
    spies = Object.fromEntries(
      METHODS.map((method) => [
        method,
        vi.spyOn(console, method).mockImplementation(() => {}),
      ]),
    );
    vi.stubGlobal("fetch", vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it("cadastro com sucesso não expõe a senha em nenhum console", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(
        JSON.stringify({ id: USER_ID, email: "maria@example.com" }),
        {
          status: 201,
        },
      ),
    );

    render(<CadastroPage />);
    fireEvent.change(screen.getByLabelText("Nome completo"), {
      target: { value: "Maria" },
    });
    fireEvent.change(screen.getByLabelText("E-mail"), {
      target: { value: "maria@example.com" },
    });
    fireEvent.change(screen.getByLabelText("Senha"), {
      target: { value: PASSWORD },
    });
    fireEvent.change(screen.getByLabelText("Confirmar senha"), {
      target: { value: PASSWORD },
    });
    fireEvent.click(screen.getByRole("button", { name: "Criar conta" }));

    await waitFor(() => expect(pushMock).toHaveBeenCalled());
    expect(allConsoleArgs(spies).join("\n")).not.toContain(PASSWORD);
  });

  it("cadastro com erro 400 não expõe a senha em nenhum console", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(
        JSON.stringify({
          errors: { PasswordTooShort: ["mínimo 8 caracteres"] },
        }),
        { status: 400 },
      ),
    );

    render(<CadastroPage />);
    fireEvent.change(screen.getByLabelText("Nome completo"), {
      target: { value: "Maria" },
    });
    fireEvent.change(screen.getByLabelText("E-mail"), {
      target: { value: "maria@example.com" },
    });
    fireEvent.change(screen.getByLabelText("Senha"), {
      target: { value: PASSWORD },
    });
    fireEvent.change(screen.getByLabelText("Confirmar senha"), {
      target: { value: PASSWORD },
    });
    fireEvent.click(screen.getByRole("button", { name: "Criar conta" }));

    await screen.findByTestId("cadastro-error");
    expect(allConsoleArgs(spies).join("\n")).not.toContain(PASSWORD);
  });

  it("confirmação de e-mail não expõe o token em nenhum console", async () => {
    currentSearch = `userId=${USER_ID}&token=${TOKEN}`;
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(JSON.stringify({ alreadyVerified: false }), { status: 200 }),
    );

    render(<ConfirmarEmailPage />);
    await screen.findByTestId("confirmar-email-status");
    expect(allConsoleArgs(spies).join("\n")).not.toContain(TOKEN);
  });
});
