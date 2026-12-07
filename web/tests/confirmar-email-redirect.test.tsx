import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { render, screen } from "@testing-library/react";
import ConfirmarEmailPage from "@/app/confirmar-email/page";

/**
 * Tester, Spec 0009 R4 (`.plans/0009-match-details-plan.md`, D3): no sucesso
 * da confirmação, o link "Entrar" leva o destino guardado na chave
 * `fecha11_post_auth_redirect` como `/login?redirect=...`; sem chave (ou com
 * chave inválida) aponta para `/login` puro. A página só lê a chave; quem a
 * apaga é o login.
 */

const STORAGE_KEY = "fecha11_post_auth_redirect";

vi.mock("next/navigation", () => ({
  useSearchParams: () =>
    new URLSearchParams(
      "userId=11111111-1111-1111-1111-111111111111&token=abc_DEF-123",
    ),
}));

function mockConfirmSuccess() {
  vi.mocked(fetch).mockResolvedValueOnce(
    new Response(JSON.stringify({ alreadyVerified: false }), { status: 200 }),
  );
}

describe("ConfirmarEmailPage — retorno pós-autenticação (spec 0009 R4)", () => {
  beforeEach(() => {
    window.localStorage.clear();
    vi.stubGlobal("fetch", vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    window.localStorage.clear();
  });

  it("sucesso com destino guardado mostra 'Entrar' com ?redirect= da chave", async () => {
    window.localStorage.setItem(
      STORAGE_KEY,
      JSON.stringify({ path: "/matches/abc-123", savedAt: Date.now() }),
    );
    mockConfirmSuccess();

    render(<ConfirmarEmailPage />);

    const link = await screen.findByTestId("confirmar-email-login-link");
    expect(link).toHaveAttribute(
      "href",
      `/login?redirect=${encodeURIComponent("/matches/abc-123")}`,
    );
    expect(link).toHaveTextContent("Entrar");
  });

  it("sucesso sem chave guardada aponta 'Entrar' para /login puro", async () => {
    mockConfirmSuccess();

    render(<ConfirmarEmailPage />);

    expect(
      await screen.findByTestId("confirmar-email-login-link"),
    ).toHaveAttribute("href", "/login");
  });

  it("sucesso com chave expirada aponta para /login puro e não usa o destino", async () => {
    window.localStorage.setItem(
      STORAGE_KEY,
      JSON.stringify({
        path: "/matches/antigo",
        savedAt: Date.now() - 25 * 60 * 60 * 1000,
      }),
    );
    mockConfirmSuccess();

    render(<ConfirmarEmailPage />);

    expect(
      await screen.findByTestId("confirmar-email-login-link"),
    ).toHaveAttribute("href", "/login");
  });

  it("sucesso com chave de destino malicioso aponta para /login puro", async () => {
    window.localStorage.setItem(
      STORAGE_KEY,
      JSON.stringify({ path: "//evil.example.com", savedAt: Date.now() }),
    );
    mockConfirmSuccess();

    render(<ConfirmarEmailPage />);

    const link = await screen.findByTestId("confirmar-email-login-link");
    expect(link).toHaveAttribute("href", "/login");
    expect(link.getAttribute("href")).not.toContain("evil");
  });

  it("a página não apaga a chave (quem apaga é o login)", async () => {
    window.localStorage.setItem(
      STORAGE_KEY,
      JSON.stringify({ path: "/matches/abc-123", savedAt: Date.now() }),
    );
    mockConfirmSuccess();

    render(<ConfirmarEmailPage />);

    await screen.findByTestId("confirmar-email-login-link");
    expect(window.localStorage.getItem(STORAGE_KEY)).not.toBeNull();
  });
});
