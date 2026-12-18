import { afterEach, describe, expect, it, vi, beforeEach } from "vitest";
import {
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import {
  AppBottomNav,
  AppHeader,
  AppHeaderSkeleton,
} from "@/components/app-nav";
import { isMatchDetailsRoute } from "@/lib/nav-items";
import type { SubscriptionLoad } from "@/lib/subscription";

/**
 * Spec 0030 (Fatia 1, `.plans/0030-global-navigation-home-plan.md`): navegação
 * global do layout raiz. `AppHeader` (cabeçalho fino no celular / barra
 * superior no desktop) e `AppBottomNav` (barra inferior do celular) são
 * renderizados juntos, como no `layout.tsx`.
 *
 * jsdom não aplica o CSS do Tailwind, então "só celular"/"só desktop" não é
 * verificável aqui (isso fica no E2E `global-navigation.spec.ts`). Os testes
 * checam o conteúdo de cada barra pelo `data-testid`.
 *
 * `next/navigation`, `@/lib/auth-context`, `@/lib/subscription` e o sino são
 * mockados; o sino é um stub com o mesmo testid, porque o componente real já
 * tem testes próprios (`notification-bell.test.tsx`).
 */

type AuthValue =
  | { status: "loading"; user: null; login: () => void; logout: () => void }
  | { status: "anonymous"; user: null; login: () => void; logout: () => void }
  | {
      status: "authenticated";
      user: { id: string; email: string };
      login: () => void;
      logout: () => void;
    };

let currentAuth: AuthValue;
let currentPath = "/";
const pushMock = vi.fn();
const replaceMock = vi.fn();
const logoutMock = vi.fn();
const fetchSubscriptionMock = vi.fn<() => Promise<SubscriptionLoad>>();

vi.mock("next/navigation", () => ({
  usePathname: () => currentPath,
  useRouter: () => ({ push: pushMock, replace: replaceMock }),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => currentAuth,
}));

vi.mock("@/lib/subscription", () => ({
  fetchSubscription: () => fetchSubscriptionMock(),
}));

vi.mock("@/components/notification-bell", () => ({
  NotificationBell: ({ variant }: { variant?: string }) => (
    <button
      type="button"
      data-testid="notification-bell"
      data-variant={variant ?? "default"}
    />
  ),
}));

const ANONYMOUS: AuthValue = {
  status: "anonymous",
  user: null,
  login: vi.fn(),
  logout: logoutMock,
};

const AUTHENTICATED: AuthValue = {
  status: "authenticated",
  user: { id: "u-1", email: "maria@example.com" },
  login: vi.fn(),
  logout: logoutMock,
};

const LOADING: AuthValue = {
  status: "loading",
  user: null,
  login: vi.fn(),
  logout: logoutMock,
};

function subscriptionOk(enabled: boolean): SubscriptionLoad {
  return {
    kind: "ok",
    value: {
      enabled,
      status: "none",
      entitled: false,
      cancelAtPeriodEnd: false,
      currentPeriodEnd: null,
      freeMatchLimit: 3,
      planPriceLabel: null,
    },
  };
}

function renderNav(path: string, auth: AuthValue) {
  currentPath = path;
  currentAuth = auth;
  return render(
    <>
      <AppHeader />
      <AppBottomNav />
    </>,
  );
}

function topNav() {
  return screen.getByTestId("nav-top");
}

function bottomNav() {
  return screen.getByTestId("nav-bottom");
}

const ORIGINAL_LOCATION = window.location;
let assignMock: ReturnType<typeof vi.fn>;

beforeEach(() => {
  pushMock.mockReset();
  replaceMock.mockReset();
  logoutMock.mockReset();
  fetchSubscriptionMock.mockReset();
  fetchSubscriptionMock.mockResolvedValue({ kind: "failed" });

  // Sair usa navegação completa (spec 0030, R7): mock restaurável de window.location.
  assignMock = vi.fn();
  Object.defineProperty(window, "location", {
    configurable: true,
    value: {
      ...ORIGINAL_LOCATION,
      origin: "http://localhost:3000",
      href: "http://localhost:3000/explorar",
      assign: assignMock,
    },
  });
});

afterEach(() => {
  Object.defineProperty(window, "location", {
    configurable: true,
    value: ORIGINAL_LOCATION,
  });
});

describe("navegação anônima", () => {
  it("mostra Explorar, Entrar e Criar conta (spec 0031 R14), sem itens de logado", () => {
    renderNav("/", ANONYMOUS);

    for (const nav of [topNav(), bottomNav()]) {
      expect(
        within(nav).getByTestId(/nav-(top|bottom)-item-explorar$/),
      ).toBeInTheDocument();
      expect(
        within(nav).getByTestId(/nav-(top|bottom)-item-entrar/),
      ).toBeInTheDocument();
      expect(
        within(nav).getByTestId(/nav-(top|bottom)-item-criar-conta/),
      ).toBeInTheDocument();
      expect(within(nav).queryByTestId(/-item-minhas-partidas$/)).toBeNull();
      expect(within(nav).queryByTestId(/-item-criar-partida$/)).toBeNull();
      expect(within(nav).queryByTestId(/-item-mensagens$/)).toBeNull();
      expect(within(nav).queryByTestId(/-item-perfil$/)).toBeNull();
    }
  });

  it("aponta Entrar para /login e Criar conta para /cadastro", () => {
    renderNav("/", ANONYMOUS);

    expect(screen.getByTestId("nav-top-item-entrar")).toHaveAttribute(
      "href",
      "/login",
    );
    expect(screen.getByTestId("nav-top-item-criar-conta")).toHaveAttribute(
      "href",
      "/cadastro",
    );
    expect(screen.getByTestId("nav-bottom-item-entrar")).toHaveAttribute(
      "href",
      "/login",
    );
    expect(screen.getByTestId("nav-bottom-item-criar-conta")).toHaveAttribute(
      "href",
      "/cadastro",
    );
  });

  it("não tem Sair na barra superior nem chama a cobrança", () => {
    renderNav("/", ANONYMOUS);

    expect(screen.queryByTestId("nav-top-logout")).toBeNull();
    expect(fetchSubscriptionMock).not.toHaveBeenCalled();
  });

  it("barra inferior com 3 colunas (Explorar, Entrar, Criar conta) e na ordem certa", () => {
    renderNav("/", ANONYMOUS);

    expect(bottomNav().className).toContain("grid-cols-3");
    expect(bottomNav().className).not.toContain("grid-cols-5");
    const order = Array.from(
      bottomNav().querySelectorAll("a[data-testid^='nav-bottom-item-']"),
    ).map((link) => link.getAttribute("data-testid"));
    expect(order).toEqual([
      "nav-bottom-item-explorar",
      "nav-bottom-item-entrar",
      "nav-bottom-item-criar-conta",
    ]);
  });

  it("barra superior na ordem Explorar, Entrar, Criar conta", () => {
    renderNav("/", ANONYMOUS);

    const order = Array.from(
      topNav().querySelectorAll("a[data-testid^='nav-top-item-']"),
    ).map((link) => link.getAttribute("data-testid"));
    expect(order).toEqual([
      "nav-top-item-explorar",
      "nav-top-item-entrar",
      "nav-top-item-criar-conta",
    ]);
  });

  it("anônimo em /explorar vê Explorar marcado como ativo", () => {
    renderNav("/explorar", ANONYMOUS);

    expect(screen.getByTestId("nav-top-item-explorar")).toHaveAttribute(
      "aria-current",
      "page",
    );
    expect(screen.getByTestId("nav-bottom-item-explorar")).toHaveAttribute(
      "aria-current",
      "page",
    );
  });
});

describe("navegação logada", () => {
  it("mostra Explorar, Minhas partidas, Criar partida, Mensagens e Perfil, sem Entrar nem Criar conta", () => {
    renderNav("/explorar", AUTHENTICATED);

    for (const id of [
      "explorar",
      "minhas-partidas",
      "criar-partida",
      "mensagens",
      "perfil",
    ]) {
      expect(screen.getByTestId(`nav-bottom-item-${id}`)).toBeInTheDocument();
      expect(screen.getByTestId(`nav-top-item-${id}`)).toBeInTheDocument();
    }
    expect(screen.queryByTestId("nav-top-item-entrar")).toBeNull();
    expect(screen.queryByTestId("nav-top-item-criar-conta")).toBeNull();
    expect(screen.queryByTestId("nav-bottom-item-entrar")).toBeNull();
    expect(screen.queryByTestId("nav-bottom-item-criar-conta")).toBeNull();
  });

  it("barra inferior tem os 5 itens; Grupos fica só na barra superior", () => {
    renderNav("/explorar", AUTHENTICATED);

    expect(bottomNav().className).toContain("grid-cols-5");
    expect(screen.queryByTestId("nav-bottom-item-grupos")).toBeNull();
    expect(screen.getByTestId("nav-top-item-grupos")).toHaveAttribute(
      "href",
      "/grupos",
    );
  });

  it("aponta cada item para a rota certa, com Criar partida como botão central", () => {
    renderNav("/explorar", AUTHENTICATED);

    expect(screen.getByTestId("nav-bottom-item-explorar")).toHaveAttribute(
      "href",
      "/explorar",
    );
    expect(
      screen.getByTestId("nav-bottom-item-minhas-partidas"),
    ).toHaveAttribute("href", "/minhas-partidas");
    const criar = screen.getByTestId("nav-bottom-item-criar-partida");
    expect(criar).toHaveAttribute("href", "/partidas/criar");
    expect(criar).toHaveAttribute("aria-label", "Criar partida");
    expect(criar.className).toContain("-mt-7");
    expect(screen.getByTestId("nav-bottom-item-mensagens")).toHaveAttribute(
      "href",
      "/mensagens",
    );
    expect(screen.getByTestId("nav-bottom-item-perfil")).toHaveAttribute(
      "href",
      "/perfil",
    );
  });

  it("barra superior tem Sair; clicar encerra a sessão e leva a / por recarga completa", async () => {
    renderNav("/explorar", AUTHENTICATED);

    const sair = screen.getByTestId("nav-top-logout");
    expect(sair).toHaveTextContent("Sair");
    fireEvent.click(sair);

    await waitFor(() => expect(logoutMock).toHaveBeenCalledTimes(1));
    await waitFor(() => expect(assignMock).toHaveBeenCalledTimes(1));
    const target = assignMock.mock.calls[0][0] as URL;
    expect(target.href).toBe("http://localhost:3000/");
    expect(pushMock).not.toHaveBeenCalled();
  });

  it("Sair não empurra /login?redirect= pelo router (corrida com as telas protegidas)", async () => {
    renderNav("/minhas-partidas", AUTHENTICATED);

    fireEvent.click(screen.getByTestId("nav-top-logout"));

    await waitFor(() => expect(assignMock).toHaveBeenCalledTimes(1));
    expect(pushMock).not.toHaveBeenCalledWith(
      expect.stringMatching(/^\/login/),
    );
    expect(replaceMock).not.toHaveBeenCalled();
  });

  it("tem exatamente um sino na barra superior", () => {
    renderNav("/explorar", AUTHENTICATED);

    expect(screen.getAllByTestId("notification-bell")).toHaveLength(1);
    expect(
      within(screen.getByTestId("app-header")).getByTestId("notification-bell"),
    ).toBeInTheDocument();
  });

  it("itens de navegação têm alvo de toque de 44 px (min-h-11)", () => {
    renderNav("/explorar", AUTHENTICATED);

    expect(
      screen.getByTestId("nav-bottom-item-minhas-partidas").className,
    ).toContain("min-h-11");
    expect(screen.getByTestId("nav-top-item-grupos").className).toContain(
      "min-h-11",
    );
  });

  it("logo leva a /", () => {
    renderNav("/explorar", AUTHENTICATED);

    expect(screen.getByTestId("nav-logo")).toHaveAttribute("href", "/");
  });
});

describe("Assinatura conforme a cobrança do organizador", () => {
  it("não aparece quando a cobrança está desligada", async () => {
    fetchSubscriptionMock.mockResolvedValue(subscriptionOk(false));
    renderNav("/perfil", AUTHENTICATED);

    await waitFor(() => expect(fetchSubscriptionMock).toHaveBeenCalled());
    expect(screen.queryByTestId("nav-top-item-assinatura")).toBeNull();
    expect(screen.queryByTestId("nav-bottom-item-assinatura")).toBeNull();
  });

  it("não aparece quando a consulta da cobrança falha", async () => {
    fetchSubscriptionMock.mockResolvedValue({ kind: "failed" });
    renderNav("/perfil", AUTHENTICATED);

    await waitFor(() => expect(fetchSubscriptionMock).toHaveBeenCalled());
    expect(screen.queryByTestId("nav-top-item-assinatura")).toBeNull();
  });

  it("aparece na barra superior com cobrança ligada, e não na inferior", async () => {
    fetchSubscriptionMock.mockResolvedValue(subscriptionOk(true));
    renderNav("/perfil", AUTHENTICATED);

    const assinatura = await screen.findByTestId("nav-top-item-assinatura");
    expect(assinatura).toHaveAttribute("href", "/assinatura");
    expect(screen.queryByTestId("nav-bottom-item-assinatura")).toBeNull();
  });

  it("não consulta a cobrança para o anônimo", async () => {
    renderNav("/", ANONYMOUS);

    expect(fetchSubscriptionMock).not.toHaveBeenCalled();
  });
});

describe("estado loading", () => {
  it("mostra só o esqueleto neutro, sem itens de nenhum estado", () => {
    renderNav("/explorar", LOADING);

    expect(screen.getByTestId("app-header")).toBeInTheDocument();
    expect(screen.getByTestId("nav-logo")).toBeInTheDocument();
    expect(screen.getByTestId("nav-bottom-skeleton")).toBeInTheDocument();

    expect(screen.queryByTestId("nav-top")).toBeNull();
    expect(screen.queryByTestId("nav-bottom")).toBeNull();
    expect(
      document.querySelectorAll("[data-testid^='nav-top-item-']"),
    ).toHaveLength(0);
    expect(
      document.querySelectorAll("[data-testid^='nav-bottom-item-']"),
    ).toHaveLength(0);
    expect(screen.queryByTestId("nav-top-logout")).toBeNull();
    expect(screen.queryByTestId("notification-bell")).toBeNull();
  });

  it("não mostra texto de Entrar, Criar conta nem dos itens de logado", () => {
    const { container } = renderNav("/", LOADING);

    expect(container).not.toHaveTextContent("Entrar");
    expect(container).not.toHaveTextContent("Criar conta");
    expect(container).not.toHaveTextContent("Explorar");
    expect(container).not.toHaveTextContent("Minhas partidas");
    expect(container).not.toHaveTextContent("Mensagens");
  });

  it("não consulta a cobrança enquanto a sessão está em loading", () => {
    renderNav("/", LOADING);

    expect(fetchSubscriptionMock).not.toHaveBeenCalled();
  });
});

describe("item ativo e aria-current", () => {
  it("/grupos marca Grupos na barra superior e Perfil na barra inferior", () => {
    renderNav("/grupos", AUTHENTICATED);

    expect(screen.getByTestId("nav-top-item-grupos")).toHaveAttribute(
      "aria-current",
      "page",
    );
    expect(screen.getByTestId("nav-bottom-item-perfil")).toHaveAttribute(
      "aria-current",
      "page",
    );
    expect(screen.getByTestId("nav-bottom-item-explorar")).not.toHaveAttribute(
      "aria-current",
    );
    expect(screen.getByTestId("nav-top-item-perfil")).not.toHaveAttribute(
      "aria-current",
    );
  });

  it("/mensagens/x marca Mensagens", () => {
    renderNav("/mensagens/x", AUTHENTICATED);

    expect(screen.getByTestId("nav-bottom-item-mensagens")).toHaveAttribute(
      "aria-current",
      "page",
    );
    expect(screen.getByTestId("nav-top-item-mensagens")).toHaveAttribute(
      "aria-current",
      "page",
    );
    expect(screen.getByTestId("nav-bottom-item-perfil")).not.toHaveAttribute(
      "aria-current",
    );
  });

  it("/matches/abc marca Explorar (detalhe da partida pertence à busca)", () => {
    renderNav("/matches/abc", AUTHENTICATED);

    expect(screen.getByTestId("nav-bottom-item-explorar")).toHaveAttribute(
      "aria-current",
      "page",
    );
    expect(screen.getByTestId("nav-top-item-explorar")).toHaveAttribute(
      "aria-current",
      "page",
    );
  });

  it("/perfil marca Perfil, sem Grupos ativo na barra inferior", () => {
    renderNav("/perfil", AUTHENTICATED);

    expect(screen.getByTestId("nav-bottom-item-perfil")).toHaveAttribute(
      "aria-current",
      "page",
    );
    expect(screen.getByTestId("nav-top-item-grupos")).not.toHaveAttribute(
      "aria-current",
    );
  });

  it("nenhum item ativo quando a rota não corresponde a nenhum", () => {
    renderNav("/health", AUTHENTICATED);

    expect(document.querySelectorAll("[aria-current='page']")).toHaveLength(0);
  });
});

describe("telas de autenticação (R8)", () => {
  it("/login não mostra a barra inferior, e o cabeçalho fino continua com logo para /", () => {
    renderNav("/login", ANONYMOUS);

    expect(screen.queryByTestId("nav-bottom")).toBeNull();
    expect(screen.queryByTestId("nav-bottom-skeleton")).toBeNull();
    expect(screen.getByTestId("app-header")).toBeInTheDocument();
    expect(screen.getByTestId("nav-logo")).toHaveAttribute("href", "/");
  });

  it.each([
    "/cadastro",
    "/verifique-seu-email",
    "/confirmar-email",
    "/esqueci-minha-senha",
    "/redefinir-senha",
  ])("%s também não mostra a barra inferior", (path) => {
    renderNav(path, ANONYMOUS);

    expect(screen.queryByTestId("nav-bottom")).toBeNull();
  });

  it("/login marca Entrar na barra superior como ativo", () => {
    renderNav("/login", ANONYMOUS);

    expect(screen.getByTestId("nav-top-item-entrar")).toHaveAttribute(
      "aria-current",
      "page",
    );
  });
});

describe("detalhe da partida (R15)", () => {
  it("/matches/[id] não tem sino no cabeçalho global", () => {
    renderNav("/matches/abc", AUTHENTICATED);

    expect(screen.queryByTestId("notification-bell")).toBeNull();
  });

  it("/matches/[id] mantém a barra inferior global e esconde o cabeçalho fino no celular", () => {
    renderNav("/matches/abc", AUTHENTICATED);

    expect(screen.getByTestId("nav-bottom")).toBeInTheDocument();
    expect(screen.getByTestId("app-header").className).toContain("hidden");
    expect(screen.getByTestId("app-header").className).toContain("md:flex");
  });

  it("fora do detalhe, o cabeçalho aparece no celular", () => {
    renderNav("/explorar", AUTHENTICATED);

    expect(screen.getByTestId("app-header").className).not.toContain("hidden");
  });

  it("isMatchDetailsRoute aceita só /matches/[id], não a edição", () => {
    expect(isMatchDetailsRoute("/matches/abc")).toBe(true);
    expect(isMatchDetailsRoute("/matches/abc/")).toBe(true);
    expect(isMatchDetailsRoute("/matches/abc/editar")).toBe(false);
    expect(isMatchDetailsRoute("/matches")).toBe(false);
    expect(isMatchDetailsRoute("/explorar")).toBe(false);
  });
});

describe("uma única navegação e um único sino por tela", () => {
  it.each(["/explorar", "/minhas-partidas", "/partidas/criar", "/perfil"])(
    "%s tem exatamente um sino quando logado",
    (path) => {
      renderNav(path, AUTHENTICATED);

      expect(screen.getAllByTestId("notification-bell")).toHaveLength(1);
    },
  );

  it("a barra superior e a inferior são uma única instância cada", () => {
    renderNav("/explorar", AUTHENTICATED);

    expect(screen.getAllByTestId("nav-top")).toHaveLength(1);
    expect(screen.getAllByTestId("nav-bottom")).toHaveLength(1);
    expect(screen.getAllByTestId("app-header")).toHaveLength(1);
  });
});

describe("esqueleto e estado de carregamento (ajuste pós-revisão)", () => {
  it("esqueleto do cabeçalho no detalhe da partida fica escondido no celular e aparece no md", () => {
    render(<AppHeaderSkeleton onMatchDetails />);

    const header = screen.getByTestId("app-header");
    expect(header.classList.contains("hidden")).toBe(true);
    expect(header.classList.contains("md:flex")).toBe(true);
    expect(header.classList.contains("flex")).toBe(false);
  });

  it("esqueleto do cabeçalho fora do detalhe é flex e não fica escondido", () => {
    render(<AppHeaderSkeleton />);

    const header = screen.getByTestId("app-header");
    expect(header.classList.contains("flex")).toBe(true);
    expect(header.classList.contains("hidden")).toBe(false);
  });

  it("AppHeader em loading num detalhe da partida usa o esqueleto escondido no celular", () => {
    renderNav("/matches/abc", LOADING);

    const header = screen.getByTestId("app-header");
    expect(header.classList.contains("hidden")).toBe(true);
    expect(header.classList.contains("md:flex")).toBe(true);
    expect(screen.queryByTestId("nav-top")).toBeNull();
  });

  it.each([
    "/login",
    "/cadastro",
    "/verifique-seu-email",
    "/confirmar-email",
    "/esqueci-minha-senha",
    "/redefinir-senha",
  ])(
    "AppBottomNav em %s com sessão loading não renderiza nem esqueleto nem barra",
    (path) => {
      currentPath = path;
      currentAuth = LOADING;
      const { container } = render(<AppBottomNav />);

      expect(screen.queryByTestId("nav-bottom-skeleton")).toBeNull();
      expect(screen.queryByTestId("nav-bottom")).toBeNull();
      expect(container).toBeEmptyDOMElement();
    },
  );
});

describe("Sair desabilita o botão durante o logout", () => {
  it("nav-top-logout fica desabilitado enquanto o logout roda; segundo clique não chama logout de novo", async () => {
    logoutMock.mockImplementation(() => new Promise<void>(() => {}));
    renderNav("/explorar", AUTHENTICATED);

    const sair = screen.getByTestId("nav-top-logout");
    fireEvent.click(sair);

    await waitFor(() =>
      expect(screen.getByTestId("nav-top-logout")).toBeDisabled(),
    );
    fireEvent.click(screen.getByTestId("nav-top-logout"));

    expect(logoutMock).toHaveBeenCalledTimes(1);
    expect(assignMock).not.toHaveBeenCalled();
  });
});

describe("acessibilidade da navegação (R11)", () => {
  it("as duas navs têm aria-label 'Principal'", () => {
    renderNav("/explorar", AUTHENTICATED);

    expect(screen.getByTestId("nav-top")).toHaveAttribute(
      "aria-label",
      "Principal",
    );
    expect(screen.getByTestId("nav-bottom")).toHaveAttribute(
      "aria-label",
      "Principal",
    );
  });

  it("ícones decorativos ficam fora da árvore de acessibilidade", () => {
    renderNav("/explorar", AUTHENTICATED);

    const link = screen.getByTestId("nav-bottom-item-explorar");
    const icon = link.querySelector("svg");
    expect(icon).not.toBeNull();
    expect(icon).toHaveAttribute("aria-hidden", "true");
  });
});

/**
 * Spec 0037 (Fatia 5, R11): as subtelas do perfil continuam marcando o item
 * "Perfil" da navegação global como ativo (`lib/nav-items.ts` não muda; o
 * prefixo `/perfil` já cobre `/perfil/*`).
 */
describe("subtelas do perfil marcam Perfil (spec 0037, R11)", () => {
  it.each(["/perfil/foto", "/perfil/dados", "/perfil/preferencias"])(
    "%s marca Perfil como aria-current na barra superior e na inferior",
    (path) => {
      renderNav(path, AUTHENTICATED);

      expect(screen.getByTestId("nav-top-item-perfil")).toHaveAttribute(
        "aria-current",
        "page",
      );
      expect(screen.getByTestId("nav-bottom-item-perfil")).toHaveAttribute(
        "aria-current",
        "page",
      );
    },
  );

  it.each(["/perfil/foto", "/perfil/dados", "/perfil/preferencias"])(
    "%s não marca Explorar nem Minhas partidas como ativos",
    (path) => {
      renderNav(path, AUTHENTICATED);

      expect(screen.getByTestId("nav-top-item-explorar")).not.toHaveAttribute(
        "aria-current",
      );
      expect(
        screen.getByTestId("nav-top-item-minhas-partidas"),
      ).not.toHaveAttribute("aria-current");
    },
  );
});
