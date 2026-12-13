import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/react";
import { SubscriptionView } from "@/app/assinatura/subscription-view";
import { SubscriptionLink } from "@/components/subscription-link";

/** Spec 0029 (fatia 1b): tela de assinatura e link do perfil. Fetch roteado por método + caminho. */

const { apiFetch, replaceMock, router } = vi.hoisted(() => {
  const replace = vi.fn();
  return {
    apiFetch: vi.fn(),
    replaceMock: replace,
    router: { replace, push: vi.fn() },
  };
});

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetch(...args),
}));
vi.mock("next/navigation", () => ({ useRouter: () => router }));
vi.mock("@/lib/auth-context", () => ({
  useAuth: () => ({ status: "authenticated" }),
}));

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

const base = {
  enabled: true,
  status: "none",
  entitled: false,
  cancelAtPeriodEnd: false,
  currentPeriodEnd: null,
  freeMatchLimit: 3,
  planPriceLabel: "R$ 0,00/mês",
};

type Route = () => Response | Promise<Response>;
function route(routes: Record<string, Route>) {
  apiFetch.mockImplementation((path: string, options?: RequestInit) => {
    const key = `${options?.method ?? "GET"} ${path}`;
    const handler = routes[key];
    return Promise.resolve(handler ? handler() : json(404, {}));
  });
}

beforeEach(() => {
  apiFetch.mockReset();
  replaceMock.mockReset();
});

describe("SubscriptionView", () => {
  it("cobrança desligada mostra indisponível, sem botão de assinar", async () => {
    route({
      "GET /api/v1/me/subscription": () =>
        json(200, { ...base, enabled: false }),
    });
    render(<SubscriptionView />);
    expect(await screen.findByTestId("subscription-unavailable")).toBeTruthy();
    expect(screen.queryByTestId("subscription-subscribe")).toBeNull();
  });

  it("sem assinatura mostra benefícios, limite e preço", async () => {
    route({ "GET /api/v1/me/subscription": () => json(200, base) });
    render(<SubscriptionView />);
    expect(await screen.findByTestId("subscription-subscribe")).toBeTruthy();
    expect(screen.getByTestId("subscription-benefits").textContent).toContain(
      "até 3",
    );
    expect(screen.getByTestId("subscription-price").textContent).toContain(
      "R$ 0,00/mês",
    );
  });

  it("assinante vê período e cancela com confirmação", async () => {
    let cancelled = false;
    route({
      "GET /api/v1/me/subscription": () =>
        json(200, {
          ...base,
          status: "active",
          entitled: true,
          currentPeriodEnd: "2027-01-10T12:00:00Z",
          cancelAtPeriodEnd: cancelled,
        }),
      "POST /api/v1/me/subscription/cancel": () => {
        cancelled = true;
        return new Response(null, { status: 204 });
      },
    });
    render(<SubscriptionView />);
    fireEvent.click(await screen.findByTestId("subscription-cancel"));
    fireEvent.click(await screen.findByTestId("subscription-cancel-confirm"));
    const period = await screen.findByText(/Cancelamento agendado/);
    expect(period.textContent).toContain("10/01/2027");
    expect(screen.queryByTestId("subscription-cancel")).toBeNull();
  });

  it("pagamento pendente avisa o assinante", async () => {
    route({
      "GET /api/v1/me/subscription": () =>
        json(200, {
          ...base,
          status: "pastdue",
          entitled: true,
          currentPeriodEnd: "2027-01-10T12:00:00Z",
        }),
    });
    render(<SubscriptionView />);
    expect(await screen.findByTestId("subscription-pastdue")).toBeTruthy();
  });

  it("falha ao carregar permite tentar de novo", async () => {
    route({ "GET /api/v1/me/subscription": () => json(500, {}) });
    render(<SubscriptionView />);
    expect(await screen.findByTestId("subscription-error")).toBeTruthy();
    expect(screen.getByTestId("subscription-retry")).toBeTruthy();
  });
});

describe("SubscriptionLink", () => {
  it("só aparece com a cobrança ligada", async () => {
    route({ "GET /api/v1/me/subscription": () => json(200, base) });
    const { unmount } = render(<SubscriptionLink />);
    expect(await screen.findByTestId("assinatura-link")).toBeTruthy();
    unmount();

    route({
      "GET /api/v1/me/subscription": () =>
        json(200, { ...base, enabled: false }),
    });
    render(<SubscriptionLink />);
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(screen.queryByTestId("assinatura-link")).toBeNull();
  });
});
