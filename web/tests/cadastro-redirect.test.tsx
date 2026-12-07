import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import CadastroPage from "@/app/cadastro/page";

/**
 * Tester, Spec 0009 R4 (`.plans/0009-match-details-plan.md`, D3): o cadastro
 * lê `?redirect=`, grava o destino seguro em `localStorage` (chave
 * `fecha11_post_auth_redirect`, 24 h) e nunca grava um destino malicioso. O
 * push para `/verifique-seu-email?email=...` continua igual. Mesmo padrão de
 * mock de `tests/cadastro.test.tsx`.
 */

const pushMock = vi.fn();
let currentSearch = "";
const STORAGE_KEY = "fecha11_post_auth_redirect";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: pushMock }),
  useSearchParams: () => new URLSearchParams(currentSearch),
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

function storedPath(): string | undefined {
  const raw = window.localStorage.getItem(STORAGE_KEY);
  return raw === null ? undefined : JSON.parse(raw).path;
}

describe("CadastroPage — retorno pós-autenticação (spec 0009 R4)", () => {
  beforeEach(() => {
    pushMock.mockClear();
    currentSearch = "";
    window.localStorage.clear();
    vi.stubGlobal("fetch", vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    window.localStorage.clear();
  });

  it("com ?redirect= seguro, grava o destino na chave ao montar", async () => {
    currentSearch = "redirect=%2Fmatches%2Fabc-123";
    render(<CadastroPage />);

    await waitFor(() => expect(storedPath()).toBe("/matches/abc-123"));
  });

  it("com ?redirect= malicioso (//evil.com), não grava nada", async () => {
    currentSearch = "redirect=" + encodeURIComponent("//evil.com");
    render(<CadastroPage />);

    // Dá tempo ao efeito de montagem antes de afirmar a ausência.
    await waitFor(() => expect(storedPath()).toBeUndefined());
    expect(window.localStorage.getItem(STORAGE_KEY)).toBeNull();
  });

  it("com ?redirect= absoluto de outra origem, não grava nada", async () => {
    currentSearch = "redirect=" + encodeURIComponent("https://evil.example");
    render(<CadastroPage />);

    await waitFor(() => expect(storedPath()).toBeUndefined());
    expect(window.localStorage.getItem(STORAGE_KEY)).toBeNull();
  });

  it("com ?redirect= apontando para tela de autenticação, não grava nada", async () => {
    currentSearch = "redirect=%2Flogin";
    render(<CadastroPage />);

    await waitFor(() => expect(storedPath()).toBeUndefined());
    expect(window.localStorage.getItem(STORAGE_KEY)).toBeNull();
  });

  it("sem ?redirect=, não grava nada e não mostra o link de login com retorno", () => {
    render(<CadastroPage />);

    expect(window.localStorage.getItem(STORAGE_KEY)).toBeNull();
    expect(screen.queryByTestId("cadastro-login-link")).not.toBeInTheDocument();
  });

  it("com ?redirect= seguro, o link 'Já tenho conta' leva o retorno ao login", () => {
    currentSearch = "redirect=%2Fmatches%2Fabc-123";
    render(<CadastroPage />);

    expect(screen.getByTestId("cadastro-login-link")).toHaveAttribute(
      "href",
      `/login?redirect=${encodeURIComponent("/matches/abc-123")}`,
    );
  });

  it("201 mantém o push para /verifique-seu-email e preserva a chave gravada", async () => {
    currentSearch = "redirect=%2Fmatches%2Fabc-123";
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
    expect(storedPath()).toBe("/matches/abc-123");
  });
});
