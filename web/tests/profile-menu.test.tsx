import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import { ProfileMenu } from "@/components/profile-menu";
import type { SubscriptionLoad } from "@/lib/subscription";

/**
 * Spec 0037 (Fatia 4, `.plans/0037-profile-menu-sections-plan.md`, R1, R2, R3,
 * R6, R10): menu do perfil isolado. Um único `<nav aria-label="Menu do perfil">`
 * com dois blocos — "Minha conta" (foto, dados, preferências, senha e, só com
 * a cobrança ligada, assinatura) e "Atalhos" (partidas, criar, grupos,
 * mensagens, explorar).
 *
 * `fetchSubscription` é mockado: a assinatura é o único item que depende de
 * leitura; o restante do menu aparece sem esperar nenhum fetch.
 */

const { fetchSubscriptionMock } = vi.hoisted(() => ({
  fetchSubscriptionMock: vi.fn<() => Promise<SubscriptionLoad>>(),
}));

vi.mock("@/lib/subscription", () => ({
  fetchSubscription: () => fetchSubscriptionMock(),
}));

const CONTA_LINKS = [
  { testId: "perfil-foto-link", href: "/perfil/foto" },
  { testId: "perfil-dados-link", href: "/perfil/dados" },
  { testId: "perfil-preferencias-link", href: "/perfil/preferencias" },
  { testId: "trocar-senha-link", href: "/perfil/senha" },
];

const ATALHOS_LINKS = [
  { testId: "minhas-partidas-link", href: "/minhas-partidas" },
  { testId: "criar-partida-link", href: "/partidas/criar" },
  { testId: "grupos-link", href: "/grupos" },
  { testId: "mensagens-link", href: "/mensagens" },
  { testId: "explorar-link", href: "/explorar" },
];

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

/** Deixa a leitura de assinatura resolver e o React aplicar o estado. */
async function flushSubscription() {
  await waitFor(() => expect(fetchSubscriptionMock).toHaveBeenCalled());
  await new Promise((resolve) => setTimeout(resolve, 20));
}

beforeEach(() => {
  fetchSubscriptionMock.mockReset();
  fetchSubscriptionMock.mockResolvedValue({ kind: "failed" });
});

describe("ProfileMenu: estrutura", () => {
  it("há um único nav com nome acessível 'Menu do perfil'", () => {
    render(<ProfileMenu />);

    const navs = screen.getAllByRole("navigation");
    expect(navs).toHaveLength(1);
    expect(
      screen.getByRole("navigation", { name: "Menu do perfil" }),
    ).toBeInTheDocument();
  });

  it("tem dois h2: 'Minha conta' e 'Atalhos', nessa ordem", () => {
    render(<ProfileMenu />);

    const headings = screen.getAllByRole("heading", { level: 2 });
    expect(headings.map((h) => h.textContent)).toEqual([
      "Minha conta",
      "Atalhos",
    ]);
    expect(
      screen.getByRole("heading", { level: 2, name: "Minha conta" }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("heading", { level: 2, name: "Atalhos" }),
    ).toBeInTheDocument();
  });

  it("cada bloco tem o seu h2 e a sua lista, e os atalhos estão no bloco certo", () => {
    render(<ProfileMenu />);

    const conta = screen.getByTestId("perfil-menu-conta");
    const atalhos = screen.getByTestId("perfil-menu-atalhos");

    expect(
      within(conta).getByRole("heading", { level: 2, name: "Minha conta" }),
    ).toBeInTheDocument();
    expect(within(conta).getByRole("list")).toBeInTheDocument();
    expect(
      within(atalhos).getByRole("heading", { level: 2, name: "Atalhos" }),
    ).toBeInTheDocument();
    expect(within(atalhos).getByRole("list")).toBeInTheDocument();

    for (const { testId } of CONTA_LINKS) {
      expect(within(conta).getByTestId(testId)).toBeInTheDocument();
    }
    for (const { testId } of ATALHOS_LINKS) {
      expect(within(atalhos).getByTestId(testId)).toBeInTheDocument();
    }
  });
});

describe("ProfileMenu: itens e destinos", () => {
  it.each([...CONTA_LINKS, ...ATALHOS_LINKS])(
    "$testId existe e aponta para $href",
    ({ testId, href }) => {
      render(<ProfileMenu />);

      const link = screen.getByTestId(testId);
      expect(link.tagName).toBe("A");
      expect(link).toHaveAttribute("href", href);
    },
  );

  it("textos visíveis dos itens de Minha conta", () => {
    render(<ProfileMenu />);

    const conta = screen.getByTestId("perfil-menu-conta");
    expect(within(conta).getByTestId("perfil-foto-link")).toHaveTextContent(
      "Foto de perfil",
    );
    expect(within(conta).getByTestId("perfil-dados-link")).toHaveTextContent(
      "Dados pessoais",
    );
    expect(
      within(conta).getByTestId("perfil-preferencias-link"),
    ).toHaveTextContent("Preferências esportivas");
    expect(within(conta).getByTestId("trocar-senha-link")).toHaveTextContent(
      "Trocar senha",
    );
  });

  it("cada item tem alvo de toque de 56 px (min-h-14), acima dos 44 px", () => {
    render(<ProfileMenu />);

    const nav = screen.getByRole("navigation", { name: "Menu do perfil" });
    const links = within(nav).getAllByRole("link");
    expect(links.length).toBeGreaterThan(0);
    for (const link of links) {
      expect(link).toHaveClass("min-h-14");
    }
  });

  it("nenhum atalho duplicado: cada href aparece uma vez no menu", async () => {
    fetchSubscriptionMock.mockResolvedValue(subscriptionOk(true));
    render(<ProfileMenu />);
    await screen.findByTestId("assinatura-link");

    const nav = screen.getByRole("navigation", { name: "Menu do perfil" });
    const hrefs = within(nav)
      .getAllByRole("link")
      .map((link) => link.getAttribute("href"));
    expect(new Set(hrefs).size).toBe(hrefs.length);
  });

  it("não há links de Sair, Detalhes ou formulários dentro do menu", () => {
    render(<ProfileMenu />);

    const nav = screen.getByRole("navigation", { name: "Menu do perfil" });
    expect(within(nav).queryByRole("button")).not.toBeInTheDocument();
    expect(within(nav).queryByRole("form")).not.toBeInTheDocument();
    expect(within(nav).queryByText("Sair")).not.toBeInTheDocument();
  });
});

describe("ProfileMenu: Assinatura conforme a cobrança", () => {
  it("com cobrança ligada aparece em Minha conta, com href /assinatura", async () => {
    fetchSubscriptionMock.mockResolvedValue(subscriptionOk(true));
    render(<ProfileMenu />);

    const link = await screen.findByTestId("assinatura-link");
    expect(link).toHaveAttribute("href", "/assinatura");
    expect(link).toHaveTextContent("Assinatura de organizador");
    expect(
      within(screen.getByTestId("perfil-menu-conta")).getByTestId(
        "assinatura-link",
      ),
    ).toBe(link);
    expect(
      within(screen.getByTestId("perfil-menu-atalhos")).queryByTestId(
        "assinatura-link",
      ),
    ).not.toBeInTheDocument();
  });

  it("com cobrança desligada não aparece", async () => {
    fetchSubscriptionMock.mockResolvedValue(subscriptionOk(false));
    render(<ProfileMenu />);

    await flushSubscription();
    expect(screen.queryByTestId("assinatura-link")).not.toBeInTheDocument();
    expect(screen.queryByText("Assinatura de organizador")).toBeNull();
    // SubscriptionShortcut devolve null: não sobra <li> vazio na lista de Minha conta.
    const conta = screen.getByTestId("perfil-menu-conta");
    const items = within(conta).getAllByRole("listitem");
    expect(items).toHaveLength(CONTA_LINKS.length);
    for (const item of items) {
      expect(within(item).getByRole("link")).toBeInTheDocument();
    }
  });

  it("com a consulta falhando não aparece e o resto do menu segue", async () => {
    fetchSubscriptionMock.mockResolvedValue({ kind: "failed" });
    render(<ProfileMenu />);

    await flushSubscription();
    expect(screen.queryByTestId("assinatura-link")).not.toBeInTheDocument();
    expect(screen.getByTestId("perfil-foto-link")).toBeInTheDocument();
  });

  it("com sessão expirada (unauthorized) não aparece", async () => {
    fetchSubscriptionMock.mockResolvedValue({ kind: "unauthorized" });
    render(<ProfileMenu />);

    await flushSubscription();
    expect(screen.queryByTestId("assinatura-link")).not.toBeInTheDocument();
  });
});

describe("ProfileMenu: não espera nenhuma leitura", () => {
  it("mostra o menu inteiro com a assinatura ainda pendente para sempre", () => {
    fetchSubscriptionMock.mockReturnValue(
      new Promise<SubscriptionLoad>(() => {}),
    );
    render(<ProfileMenu />);

    expect(
      screen.getByRole("navigation", { name: "Menu do perfil" }),
    ).toBeInTheDocument();
    for (const { testId } of [...CONTA_LINKS, ...ATALHOS_LINKS]) {
      expect(screen.getByTestId(testId)).toBeInTheDocument();
    }
    expect(screen.queryByTestId("assinatura-link")).not.toBeInTheDocument();
  });

  it("a consulta de assinatura é feita uma vez ao montar", async () => {
    fetchSubscriptionMock.mockResolvedValue(subscriptionOk(false));
    render(<ProfileMenu />);

    await flushSubscription();
    expect(fetchSubscriptionMock).toHaveBeenCalledTimes(1);
  });
});
