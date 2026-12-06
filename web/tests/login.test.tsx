import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import LoginPage from "@/app/login/page";
import { AuthProvider } from "@/lib/auth-context";

/**
 * Tester, Fatia 3 da `.plans/0003-login-session-protected-routes-plan.md`:
 * testes de componente do formulário de login, renderizado dentro do
 * `AuthProvider` real (`lib/auth-context.tsx`). `fetch` é mockado por URL:
 * `/api/v1/auth/refresh` (renovação silenciosa ao montar) sempre responde
 * `401` (visitante sem sessão), e `/api/v1/auth/login` responde o cenário de
 * cada teste. Sem back-end real — isso é coberto pelo E2E
 * (`e2e/login.spec.ts`).
 */

const pushMock = vi.fn();
let currentSearch = "";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: pushMock }),
  useSearchParams: () => new URLSearchParams(currentSearch),
}));

const EMAIL = "maria@example.com";
const PASSWORD = "Senha@123";

type LoginMock =
  | { kind: "response"; status: number; body?: unknown }
  | { kind: "network-failure" };

function mockFetch(login: LoginMock) {
  vi.mocked(fetch).mockImplementation(async (input) => {
    const url = typeof input === "string" ? input : (input as Request).url;

    if (url.endsWith("/api/v1/auth/refresh")) {
      return new Response(null, { status: 401 });
    }

    if (url.endsWith("/api/v1/auth/login")) {
      if (login.kind === "network-failure") {
        throw new TypeError("Failed to fetch");
      }
      return new Response(
        login.body === undefined ? null : JSON.stringify(login.body),
        { status: login.status },
      );
    }

    throw new Error(`fetch inesperado em teste: ${url}`);
  });
}

function renderLogin() {
  return render(
    <AuthProvider>
      <LoginPage />
    </AuthProvider>,
  );
}

function fillAndSubmit(email = EMAIL, password = PASSWORD) {
  fireEvent.change(screen.getByTestId("login-email-input"), {
    target: { value: email },
  });
  fireEvent.change(screen.getByTestId("login-password-input"), {
    target: { value: password },
  });
  fireEvent.click(screen.getByTestId("login-submit"));
}

const METHODS = ["log", "info", "warn", "error", "debug"] as const;

describe("LoginPage", () => {
  beforeEach(() => {
    pushMock.mockClear();
    currentSearch = "";
    vi.stubGlobal("fetch", vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it("renderiza o formulário com e-mail, senha e botão de entrar", () => {
    mockFetch({ kind: "response", status: 401 });
    renderLogin();

    expect(screen.getByTestId("login-form")).toBeInTheDocument();
    expect(screen.getByTestId("login-email-input")).toBeInTheDocument();
    expect(screen.getByTestId("login-password-input")).toBeInTheDocument();
    expect(screen.getByTestId("login-submit")).toBeInTheDocument();
  });

  it("mostra mensagem genérica de credenciais inválidas ao receber 401", async () => {
    mockFetch({ kind: "response", status: 401 });
    renderLogin();

    fillAndSubmit();

    expect(await screen.findByTestId("login-error")).toHaveTextContent(
      "E-mail ou senha incorretos.",
    );
    expect(pushMock).not.toHaveBeenCalled();
  });

  it("mostra a mensagem de e-mail não verificado com link de reenvio ao receber 403", async () => {
    mockFetch({ kind: "response", status: 403 });
    renderLogin();

    fillAndSubmit();

    const error = await screen.findByTestId("login-error");
    expect(error).toHaveTextContent("Confirme seu e-mail para entrar.");

    const resendLink = screen.getByTestId("login-resend-link");
    expect(resendLink).toHaveAttribute(
      "href",
      `/verifique-seu-email?email=${encodeURIComponent(EMAIL)}`,
    );
    expect(pushMock).not.toHaveBeenCalled();
  });

  it("mostra a mensagem genérica de erro de rede quando o fetch rejeita", async () => {
    mockFetch({ kind: "network-failure" });
    renderLogin();

    fillAndSubmit();

    expect(await screen.findByTestId("login-error")).toHaveTextContent(
      "Não foi possível falar com o servidor agora.",
    );
    expect(pushMock).not.toHaveBeenCalled();
  });

  it("redireciona para /perfil ao receber 200 quando não há ?redirect=", async () => {
    mockFetch({
      kind: "response",
      status: 200,
      body: {
        accessToken: "access-token-fake",
        accessTokenExpiresAt: "2099-01-01T00:00:00Z",
        user: { id: "11111111-1111-1111-1111-111111111111", email: EMAIL },
      },
    });
    renderLogin();

    fillAndSubmit();

    await waitFor(() => expect(pushMock).toHaveBeenCalledWith("/perfil"));
  });

  it("redireciona para o ?redirect= seguro ao receber 200", async () => {
    currentSearch = "redirect=%2Fperfil";
    mockFetch({
      kind: "response",
      status: 200,
      body: {
        accessToken: "access-token-fake",
        accessTokenExpiresAt: "2099-01-01T00:00:00Z",
        user: { id: "11111111-1111-1111-1111-111111111111", email: EMAIL },
      },
    });
    renderLogin();

    fillAndSubmit();

    await waitFor(() => expect(pushMock).toHaveBeenCalledWith("/perfil"));
  });

  it("ignora ?redirect= de open redirect (URL externa) e cai em /perfil", async () => {
    currentSearch = "redirect=" + encodeURIComponent("//evil.example.com");
    mockFetch({
      kind: "response",
      status: 200,
      body: {
        accessToken: "access-token-fake",
        accessTokenExpiresAt: "2099-01-01T00:00:00Z",
        user: { id: "11111111-1111-1111-1111-111111111111", email: EMAIL },
      },
    });
    renderLogin();

    fillAndSubmit();

    await waitFor(() => expect(pushMock).toHaveBeenCalledWith("/perfil"));
    expect(pushMock).not.toHaveBeenCalledWith("//evil.example.com");
  });

  it("nenhuma senha aparece em console nem no HTML após um erro (R8, lado do front)", async () => {
    const spies = Object.fromEntries(
      METHODS.map((method) => [
        method,
        vi.spyOn(console, method).mockImplementation(() => {}),
      ]),
    );
    mockFetch({ kind: "response", status: 401 });
    const { container } = renderLogin();

    fillAndSubmit(EMAIL, PASSWORD);

    await screen.findByTestId("login-error");

    const consoleText = Object.values(spies)
      .flatMap((spy) =>
        spy.mock.calls.map((args) => args.map((arg) => String(arg)).join(" ")),
      )
      .join("\n");

    expect(consoleText).not.toContain(PASSWORD);
    // O `value` do próprio <input type="password"> aparece no innerHTML por
    // design (campo controlado), então a checagem é sobre o texto renderizado
    // (o que um leitor de tela/usuário enxerga) e a área de erro, não o HTML
    // bruto do formulário.
    expect(container.textContent ?? "").not.toContain(PASSWORD);
    expect(screen.getByTestId("login-error").outerHTML).not.toContain(PASSWORD);
  });
});
