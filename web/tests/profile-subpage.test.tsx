import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { render, screen } from "@testing-library/react";
import { ProfileSubpage } from "@/components/profile-subpage";

/**
 * Tester, Fatia 1 da `.plans/0037-profile-menu-sections-plan.md`: casca
 * `ProfileSubpage` usada por `/perfil/dados` (e pelas demais subtelas do
 * perfil). Casos do plano ("Testes → Vitest"): anônimo redireciona para
 * `/login?redirect=<rota>` sem renderizar filhos nem fazer fetch; estado de
 * carregamento mostra "Carregando…" sem filhos; autenticado mostra o link
 * Voltar para `/perfil` antes do `<h1>` na ordem do DOM, o título e os filhos.
 *
 * `next/navigation` e `@/lib/auth-context` são mockados; o estado de auth
 * vem de um objeto mutável (`vi.hoisted`) para cada teste escolher o status.
 */

const { replaceMock, authState } = vi.hoisted(() => ({
  replaceMock: vi.fn(),
  authState: {
    status: "authenticated" as "loading" | "authenticated" | "anonymous",
  },
}));

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: vi.fn() }),
  useSearchParams: () => new URLSearchParams(),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => ({
    status: authState.status,
    user:
      authState.status === "authenticated"
        ? { id: "u-1", email: "maria@example.com" }
        : null,
    logout: vi.fn(),
  }),
}));

function renderSubpage(
  props: { titleId?: string; route?: string; title?: string } = {},
) {
  return render(
    <ProfileSubpage
      title={props.title ?? "Dados pessoais"}
      route={props.route ?? "/perfil/dados"}
      {...(props.titleId ? { titleId: props.titleId } : {})}
    >
      <p data-testid="filho-conteudo">Conteúdo da subtela</p>
    </ProfileSubpage>,
  );
}

describe("ProfileSubpage", () => {
  let fetchMock: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    replaceMock.mockReset();
    authState.status = "authenticated";
    fetchMock = vi.fn(async () => new Response("{}", { status: 200 }));
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it("anônimo: redireciona para /login?redirect=/perfil/dados (sem codificar), sem filhos e sem fetch", () => {
    authState.status = "anonymous";

    renderSubpage();

    expect(replaceMock).toHaveBeenCalledTimes(1);
    expect(replaceMock).toHaveBeenCalledWith("/login?redirect=/perfil/dados");
    expect(screen.queryByTestId("filho-conteudo")).not.toBeInTheDocument();
    expect(screen.queryByRole("heading", { level: 1 })).not.toBeInTheDocument();
    expect(screen.queryByTestId("perfil-voltar-link")).not.toBeInTheDocument();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("carregando (status loading): mostra 'Carregando…' sem filhos e sem redirecionar", () => {
    authState.status = "loading";

    renderSubpage();

    expect(screen.getByText("Carregando…")).toBeInTheDocument();
    expect(screen.queryByTestId("filho-conteudo")).not.toBeInTheDocument();
    expect(screen.queryByTestId("perfil-voltar-link")).not.toBeInTheDocument();
    expect(replaceMock).not.toHaveBeenCalled();
  });

  it("autenticado: mostra o link Voltar com href /perfil, o h1 com o título e os filhos", () => {
    renderSubpage();

    const back = screen.getByTestId("perfil-voltar-link");
    expect(back).toHaveAttribute("href", "/perfil");
    expect(back).toHaveTextContent("Voltar para o perfil");

    const heading = screen.getByRole("heading", {
      level: 1,
      name: "Dados pessoais",
    });
    expect(heading).toHaveAttribute("id", "perfil-subpage-title");

    expect(screen.getByTestId("filho-conteudo")).toBeInTheDocument();
    expect(replaceMock).not.toHaveBeenCalled();
  });

  it("autenticado: o link Voltar vem antes do h1 na ordem do DOM", () => {
    renderSubpage();

    const back = screen.getByTestId("perfil-voltar-link");
    const heading = screen.getByRole("heading", { level: 1 });

    expect(
      back.compareDocumentPosition(heading) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
  });

  it("titleId customizado vai para o id do h1", () => {
    renderSubpage({ titleId: "minha-secao-titulo", title: "Outra seção" });

    const heading = screen.getByRole("heading", {
      level: 1,
      name: "Outra seção",
    });
    expect(heading).toHaveAttribute("id", "minha-secao-titulo");
    expect(heading.ownerDocument.getElementById("perfil-subpage-title")).toBe(
      null,
    );
  });

  it("o redirecionamento usa a rota recebida (não fixa /perfil/dados)", () => {
    authState.status = "anonymous";

    renderSubpage({ route: "/perfil/foto" });

    expect(replaceMock).toHaveBeenCalledWith("/login?redirect=/perfil/foto");
  });
});
