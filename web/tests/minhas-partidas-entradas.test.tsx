import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";
import PerfilPage from "@/app/perfil/page";
import ExplorarPage from "@/app/explorar/page";

/**
 * Tester, Fatia 3 da spec 0012 (`.plans/0012-my-matches-plan.md`, I9): links de
 * entrada para "Minhas partidas" em `/perfil` e no cabeçalho de `/explorar`.
 * Só checa a presença e o destino dos links; o restante de cada tela é
 * coberto pelos testes próprios (`perfil.test.tsx`, `explorar.test.tsx`).
 */

const EMAIL = "maria@example.com";
const USER_ID = "11111111-2222-3333-4444-555555555555";

const replaceMock = vi.fn();
const pushMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: pushMock }),
  useSearchParams: () => new URLSearchParams(),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => ({
    status: "authenticated",
    user: { id: USER_ID, email: EMAIL },
    logout: vi.fn(),
  }),
}));

beforeEach(() => {
  replaceMock.mockReset();
  pushMock.mockReset();
  // Respostas vazias: as telas podem mostrar erro/carregando, mas os links de
  // navegação são estáticos e precisam aparecer de qualquer forma.
  vi.stubGlobal(
    "fetch",
    vi.fn(() => new Promise<Response>(() => {})),
  );
});

describe("entrada para Minhas partidas", () => {
  it("/perfil tem o link 'Minhas partidas' apontando para /minhas-partidas", () => {
    render(<PerfilPage />);

    const link = screen.getByTestId("minhas-partidas-link");
    expect(link).toHaveTextContent("Minhas partidas");
    expect(link).toHaveAttribute("href", "/minhas-partidas");
  });

  it("/explorar tem o link 'Minhas partidas' no cabeçalho", () => {
    render(<ExplorarPage />);

    const link = screen.getByTestId("explorar-minhas-partidas-link");
    expect(link).toHaveTextContent("Minhas partidas");
    expect(link).toHaveAttribute("href", "/minhas-partidas");
  });
});
