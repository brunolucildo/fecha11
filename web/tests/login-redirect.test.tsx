import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import LoginPage from "@/app/login/page";
import { AuthProvider } from "@/lib/auth-context";

/**
 * Tester, Spec 0009 R4 (`.plans/0009-match-details-plan.md`, D3): casos de
 * retorno pós-login. Precedência `?redirect=` > chave guardada em
 * `localStorage` > `/perfil`; a chave é apagada no sucesso; o link "Criar
 * conta" leva o `?redirect=` adiante; o link de reenvio (403) guarda o destino.
 * Mesmo padrão de mock de `tests/login.test.tsx` (fetch por URL, `AuthProvider`
 * real, `next/navigation` mockado).
 */

const pushMock = vi.fn();
let currentSearch = "";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: pushMock }),
  useSearchParams: () => new URLSearchParams(currentSearch),
}));

const EMAIL = "maria@example.com";
const PASSWORD = "Senha@123";
const STORAGE_KEY = "fecha11_post_auth_redirect";

function mockFetch(loginStatus: number) {
  vi.mocked(fetch).mockImplementation(async (input) => {
    const url = typeof input === "string" ? input : (input as Request).url;

    if (url.endsWith("/api/v1/auth/refresh")) {
      return new Response(null, { status: 401 });
    }

    if (url.endsWith("/api/v1/auth/login")) {
      if (loginStatus === 200) {
        return new Response(
          JSON.stringify({
            accessToken: "access-token-fake",
            accessTokenExpiresAt: "2099-01-01T00:00:00Z",
            user: { id: "11111111-1111-1111-1111-111111111111", email: EMAIL },
          }),
          { status: 200 },
        );
      }
      return new Response(null, { status: loginStatus });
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

function fillAndSubmit() {
  fireEvent.change(screen.getByTestId("login-email-input"), {
    target: { value: EMAIL },
  });
  fireEvent.change(screen.getByTestId("login-password-input"), {
    target: { value: PASSWORD },
  });
  fireEvent.click(screen.getByTestId("login-submit"));
}

function rememberForTest(path: string) {
  window.localStorage.setItem(
    STORAGE_KEY,
    JSON.stringify({ path, savedAt: Date.now() }),
  );
}

describe("LoginPage — retorno pós-autenticação (spec 0009 R4)", () => {
  beforeEach(() => {
    pushMock.mockClear();
    currentSearch = "";
    window.localStorage.clear();
    vi.stubGlobal("fetch", vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    window.localStorage.clear();
  });

  it("com ?redirect= seguro, redireciona para ele após o login", async () => {
    currentSearch = "redirect=%2Fmatches%2Fabc-123";
    mockFetch(200);
    renderLogin();

    fillAndSubmit();

    await waitFor(() =>
      expect(pushMock).toHaveBeenCalledWith("/matches/abc-123"),
    );
  });

  it("sem ?redirect=, usa o destino guardado na chave após o login", async () => {
    rememberForTest("/matches/guardado");
    mockFetch(200);
    renderLogin();

    fillAndSubmit();

    await waitFor(() =>
      expect(pushMock).toHaveBeenCalledWith("/matches/guardado"),
    );
  });

  it("?redirect= tem precedência sobre o destino guardado", async () => {
    currentSearch = "redirect=%2Fmatches%2Fdaquery";
    rememberForTest("/matches/guardado");
    mockFetch(200);
    renderLogin();

    fillAndSubmit();

    await waitFor(() =>
      expect(pushMock).toHaveBeenCalledWith("/matches/daquery"),
    );
    expect(pushMock).not.toHaveBeenCalledWith("/matches/guardado");
  });

  it("sem ?redirect= e sem chave, redireciona para /perfil", async () => {
    mockFetch(200);
    renderLogin();

    fillAndSubmit();

    await waitFor(() => expect(pushMock).toHaveBeenCalledWith("/perfil"));
  });

  it("?redirect=//evil.example.com sem chave cai em /perfil", async () => {
    currentSearch = "redirect=" + encodeURIComponent("//evil.example.com");
    mockFetch(200);
    renderLogin();

    fillAndSubmit();

    await waitFor(() => expect(pushMock).toHaveBeenCalledWith("/perfil"));
    expect(pushMock).not.toHaveBeenCalledWith("//evil.example.com");
  });

  it("login bem-sucedido apaga a chave guardada", async () => {
    rememberForTest("/matches/guardado");
    mockFetch(200);
    renderLogin();

    fillAndSubmit();

    await waitFor(() =>
      expect(pushMock).toHaveBeenCalledWith("/matches/guardado"),
    );
    expect(window.localStorage.getItem(STORAGE_KEY)).toBeNull();
  });

  it("login com 401 mantém a chave guardada (não consome o destino)", async () => {
    rememberForTest("/matches/guardado");
    mockFetch(401);
    renderLogin();

    fillAndSubmit();

    expect(await screen.findByTestId("login-error")).toHaveTextContent(
      "E-mail ou senha incorretos.",
    );
    expect(window.localStorage.getItem(STORAGE_KEY)).not.toBeNull();
  });

  it("link 'Criar conta' não carrega ?redirect= quando não existe", () => {
    mockFetch(401);
    renderLogin();

    expect(screen.getByTestId("login-signup-link")).toHaveAttribute(
      "href",
      "/cadastro",
    );
  });

  it("link 'Criar conta' leva o ?redirect= quando ele existe", () => {
    currentSearch = "redirect=%2Fmatches%2Fabc-123";
    mockFetch(401);
    renderLogin();

    expect(screen.getByTestId("login-signup-link")).toHaveAttribute(
      "href",
      `/cadastro?redirect=${encodeURIComponent("/matches/abc-123")}`,
    );
  });

  it("link de reenvio (403) guarda o ?redirect= para atravessar a verificação", async () => {
    currentSearch = "redirect=%2Fmatches%2Fabc-123";
    mockFetch(403);
    renderLogin();

    fillAndSubmit();

    const resendLink = await screen.findByTestId("login-resend-link");
    // jsdom não implementa navegação: cancela só a navegação padrão do <a>
    // (o onClick do React, no root, já rodou antes deste listener do document).
    document.addEventListener("click", (event) => event.preventDefault(), {
      once: true,
    });
    fireEvent.click(resendLink);

    expect(
      JSON.parse(window.localStorage.getItem(STORAGE_KEY) ?? "{}").path,
    ).toBe("/matches/abc-123");
  });
});
