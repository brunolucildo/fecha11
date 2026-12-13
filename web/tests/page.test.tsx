import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";
import Home from "@/app/page";

/**
 * Spec 0030 (R1, R14): home conforme a sessão. `useAuth` é mockado para
 * cobrir anônimo, logado e `loading`. O tema e a navegação ficam na barra
 * global (`app-nav`), então a home não tem `ThemeToggle`.
 */

type AuthStatus = "loading" | "anonymous" | "authenticated";

let currentStatus: AuthStatus = "anonymous";

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => ({
    status: currentStatus,
    user:
      currentStatus === "authenticated"
        ? { id: "u-1", email: "maria@example.com" }
        : null,
    login: vi.fn(),
    logout: vi.fn(),
  }),
}));

beforeEach(() => {
  currentStatus = "anonymous";
});

describe("Home (/)", () => {
  it("renders the Fecha11 placeholder", () => {
    render(<Home />);

    expect(
      screen.getByRole("heading", { level: 1, name: /Fecha11/ }),
    ).toBeInTheDocument();
    expect(
      screen.getByText("Faltou jogador? A gente fecha o time."),
    ).toBeInTheDocument();
  });

  it("anônimo: mostra Entrar e Criar conta, apontando para /login e /cadastro", () => {
    currentStatus = "anonymous";
    render(<Home />);

    expect(screen.getByTestId("home-cta-entrar")).toHaveAttribute(
      "href",
      "/login",
    );
    expect(screen.getByTestId("home-cta-entrar")).toHaveTextContent("Entrar");
    expect(screen.getByTestId("home-cta-cadastro")).toHaveAttribute(
      "href",
      "/cadastro",
    );
    expect(screen.getByTestId("home-cta-cadastro")).toHaveTextContent(
      "Criar conta",
    );
  });

  it("anônimo: não mostra as chamadas de logado", () => {
    currentStatus = "anonymous";
    render(<Home />);

    expect(screen.queryByTestId("home-cta-explorar")).toBeNull();
    expect(screen.queryByTestId("home-cta-minhas-partidas")).toBeNull();
  });

  it("logado: mostra Explorar partidas e Minhas partidas, apontando para /explorar e /minhas-partidas", () => {
    currentStatus = "authenticated";
    render(<Home />);

    expect(screen.getByTestId("home-cta-explorar")).toHaveAttribute(
      "href",
      "/explorar",
    );
    expect(screen.getByTestId("home-cta-explorar")).toHaveTextContent(
      "Explorar partidas",
    );
    expect(screen.getByTestId("home-cta-minhas-partidas")).toHaveAttribute(
      "href",
      "/minhas-partidas",
    );
    expect(screen.getByTestId("home-cta-minhas-partidas")).toHaveTextContent(
      "Minhas partidas",
    );
  });

  it("logado: não mostra Entrar nem Criar conta", () => {
    currentStatus = "authenticated";
    render(<Home />);

    expect(screen.queryByTestId("home-cta-entrar")).toBeNull();
    expect(screen.queryByTestId("home-cta-cadastro")).toBeNull();
  });

  it("loading: nenhum botão de sessão aparece (R10)", () => {
    currentStatus = "loading";
    render(<Home />);

    expect(screen.queryByTestId("home-cta-entrar")).toBeNull();
    expect(screen.queryByTestId("home-cta-cadastro")).toBeNull();
    expect(screen.queryByTestId("home-cta-explorar")).toBeNull();
    expect(screen.queryByTestId("home-cta-minhas-partidas")).toBeNull();
    expect(screen.queryByRole("link", { name: "Entrar" })).toBeNull();
    expect(screen.queryByRole("link", { name: "Criar conta" })).toBeNull();
  });

  it("link 'Status do sistema' aponta para /health em qualquer sessão (R14)", () => {
    for (const status of ["anonymous", "authenticated", "loading"] as const) {
      currentStatus = status;
      const { unmount } = render(<Home />);

      expect(screen.getByTestId("home-health-link")).toHaveAttribute(
        "href",
        "/health",
      );
      expect(screen.getByTestId("home-health-link")).toHaveTextContent(
        "Status do sistema",
      );
      unmount();
    }
  });

  it("não renderiza ThemeToggle nem um segundo logo textual na home", () => {
    currentStatus = "anonymous";
    render(<Home />);

    // O logo aparece em duas variantes (claro/escuro), ambas com alt "Fecha11".
    // O único h1 é o título (a seção "Como funciona" usa h2); o alternador de tema é da barra global.
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    expect(
      screen.queryByRole("button", { name: /alternar entre tema/i }),
    ).toBeNull();
    expect(screen.queryByTestId("theme-toggle")).toBeNull();
  });
});
