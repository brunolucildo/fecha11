import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, render, screen } from "@testing-library/react";
import { SubscriptionView } from "@/app/assinatura/subscription-view";

/**
 * Spec 0039 (fatia 4, R12): volta do checkout do Stripe em `/assinatura?checkout=...`.
 * Reconsulta `GET /api/v1/me/subscription` a cada 3 s, no máximo 10 vezes (30 s), com relógio falso.
 * Mocks de `next/navigation`, `@/lib/session` e `@/lib/auth-context` no mesmo padrão de `subscription.test.tsx`.
 */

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

const SEM_ASSINATURA = {
  enabled: true,
  status: "none",
  entitled: false,
  cancelAtPeriodEnd: false,
  currentPeriodEnd: null,
  freeMatchLimit: 3,
  planPriceLabel: "R$ 0,00/mês",
};

const ATIVA = {
  ...SEM_ASSINATURA,
  status: "active",
  entitled: true,
  currentPeriodEnd: "2027-01-10T12:00:00Z",
};

/**
 * Respostas do GET por ordem de chamada (1-based). Chamada além da lista repete a última.
 * Um item pode ser uma Response pronta ou uma função (para contar sem depender da ordem).
 */
function sequence(...responses: Array<() => Response>) {
  apiFetch.mockImplementation((path: string, options?: RequestInit) => {
    const method = options?.method ?? "GET";
    if (path !== "/api/v1/me/subscription" || method !== "GET") {
      return Promise.resolve(json(404, {}));
    }
    const index = Math.min(apiFetch.mock.calls.length, responses.length) - 1;
    return Promise.resolve(responses[index]());
  });
}

const getCalls = () =>
  apiFetch.mock.calls.filter(
    ([path, options]) =>
      path === "/api/v1/me/subscription" &&
      ((options as RequestInit | undefined)?.method ?? "GET") === "GET",
  ).length;

/** Deixa promessas (fetch mockado) e efeitos do React assentarem, sem avançar o relógio falso. */
async function settle() {
  for (let i = 0; i < 4; i++) {
    await act(async () => {
      await vi.advanceTimersByTimeAsync(0);
    });
  }
}

/** Avança o relógio falso (com as promessas entre os timers) e assenta o React. */
async function advance(ms: number) {
  await act(async () => {
    await vi.advanceTimersByTimeAsync(ms);
  });
  await settle();
}

const sem = () => json(200, SEM_ASSINATURA);
const ativa = () => json(200, ATIVA);
const falha = () => json(500, {});
const naoAutorizado = () => json(401, {});

beforeEach(() => {
  vi.useFakeTimers();
  apiFetch.mockReset();
  replaceMock.mockReset();
});

afterEach(() => {
  vi.useRealTimers();
});

describe("SubscriptionView — volta do checkout (spec 0039, fatia 4)", () => {
  it("(a) checkout=sucesso e consulta sem assinatura: mostra confirmando e esconde o botão assinar", async () => {
    sequence(sem);
    render(<SubscriptionView checkout="sucesso" />);
    await settle();

    expect(screen.getByTestId("assinatura-confirmando")).toBeTruthy();
    expect(
      screen.getByTestId("assinatura-confirmando").getAttribute("role"),
    ).toBe("status");
    expect(screen.getByText("Confirmando seu pagamento…")).toBeTruthy();
    expect(screen.queryByTestId("subscription-subscribe")).toBeNull();
    expect(screen.queryByTestId("assinatura-confirmando-timeout")).toBeNull();
  });

  it("(b) a 2ª consulta (3 s) devolve ativa: some o confirmando, aparece a assinatura e não sobra timer", async () => {
    sequence(sem, ativa);
    render(<SubscriptionView checkout="sucesso" />);
    await settle();
    expect(screen.getByTestId("assinatura-confirmando")).toBeTruthy();
    expect(getCalls()).toBe(1);

    await advance(3000);

    expect(getCalls()).toBe(2);
    expect(screen.queryByTestId("assinatura-confirmando")).toBeNull();
    expect(screen.getByTestId("subscription-active")).toBeTruthy();
    expect(screen.queryByTestId("subscription-subscribe")).toBeNull();

    // Ciclo encerrado ao vir `entitled`: nenhum timer de polling pendente.
    await advance(60_000);
    expect(getCalls()).toBe(2);
    expect(vi.getTimerCount()).toBe(0);
  });

  it("(c) todas as consultas sem assinatura: após 30 s aparece o timeout com texto e botão Atualizar (1 inicial + 10 reconsultas)", async () => {
    sequence(sem);
    render(<SubscriptionView checkout="sucesso" />);
    await settle();

    await advance(29_000);
    expect(screen.queryByTestId("assinatura-confirmando-timeout")).toBeNull();

    await advance(1_000);
    expect(screen.getByTestId("assinatura-confirmando-timeout")).toBeTruthy();
    expect(
      screen.getByText(
        "Se o pagamento foi feito, a assinatura aparece em instantes.",
      ),
    ).toBeTruthy();
    expect(screen.getByTestId("assinatura-atualizar").textContent).toBe(
      "Atualizar",
    );
    expect(screen.queryByTestId("assinatura-confirmando")).toBeNull();
    expect(screen.queryByTestId("subscription-subscribe")).toBeNull();

    expect(getCalls()).toBe(11);

    // Esgotado: não há mais polling.
    await advance(60_000);
    expect(getCalls()).toBe(11);
    expect(vi.getTimerCount()).toBe(0);
  });

  it("(d) Atualizar reconsulta uma vez e mantém a mensagem; se vier ativa, mostra a assinatura", async () => {
    // 11 sem (inicial + 10 reconsultas), 12ª sem (Atualizar), 13ª ativa (Atualizar de novo).
    sequence(...Array.from({ length: 12 }, () => sem), ativa);
    render(<SubscriptionView checkout="sucesso" />);
    await settle();
    await advance(30_000);
    expect(getCalls()).toBe(11);
    expect(screen.getByTestId("assinatura-confirmando-timeout")).toBeTruthy();

    // 12ª chamada: ainda sem assinatura → mensagem permanece, sem nova reconsulta automática.
    await act(async () => {
      screen.getByTestId("assinatura-atualizar").click();
    });
    await settle();
    expect(getCalls()).toBe(12);
    expect(screen.getByTestId("assinatura-confirmando-timeout")).toBeTruthy();
    expect(screen.getByTestId("assinatura-atualizar")).toBeTruthy();

    await advance(60_000);
    expect(getCalls()).toBe(12);
    expect(vi.getTimerCount()).toBe(0);

    // 13ª chamada: agora ativa → mostra a assinatura e some a mensagem de timeout.
    await act(async () => {
      screen.getByTestId("assinatura-atualizar").click();
    });
    await settle();
    expect(getCalls()).toBe(13);
    expect(screen.getByTestId("subscription-active")).toBeTruthy();
    expect(screen.queryByTestId("assinatura-confirmando-timeout")).toBeNull();
  });

  it("(e) uma consulta intermediária com 500 não interrompe o ciclo; a seguinte ativa funciona", async () => {
    sequence(sem, falha, ativa);
    render(<SubscriptionView checkout="sucesso" />);
    await settle();

    await advance(3000);
    expect(getCalls()).toBe(2);
    // Falha de consulta não encerra a espera: continua confirmando e agenda a próxima.
    expect(screen.getByTestId("assinatura-confirmando")).toBeTruthy();
    expect(screen.queryByTestId("assinatura-confirmando-timeout")).toBeNull();

    await advance(3000);
    expect(getCalls()).toBe(3);
    expect(screen.getByTestId("subscription-active")).toBeTruthy();
    expect(screen.queryByTestId("assinatura-confirmando")).toBeNull();
    expect(vi.getTimerCount()).toBe(0);
  });

  it("(e2) consulta inicial com 500 e checkout=sucesso: mostra confirmando (não o erro) e continua tentando", async () => {
    sequence(falha, ativa);
    render(<SubscriptionView checkout="sucesso" />);
    await settle();

    expect(screen.getByTestId("assinatura-confirmando")).toBeTruthy();
    expect(screen.queryByTestId("subscription-error")).toBeNull();

    await advance(3000);
    expect(getCalls()).toBe(2);
    expect(screen.getByTestId("subscription-active")).toBeTruthy();
  });

  it("(f) já entitled ao carregar com sucesso: mostra direto a assinatura, sem confirmando e sem reconsulta", async () => {
    sequence(ativa);
    render(<SubscriptionView checkout="sucesso" />);
    await settle();

    expect(screen.getByTestId("subscription-active")).toBeTruthy();
    expect(screen.queryByTestId("assinatura-confirmando")).toBeNull();
    expect(screen.queryByTestId("assinatura-confirmando-timeout")).toBeNull();

    await advance(30_000);
    expect(getCalls()).toBe(1);
    expect(vi.getTimerCount()).toBe(0);
  });

  it("(g) checkout=cancelado: mensagem neutra, botão assinar mantido e sem polling", async () => {
    sequence(sem);
    render(<SubscriptionView checkout="cancelado" />);
    await settle();

    const aviso = screen.getByTestId("assinatura-checkout-cancelado");
    expect(aviso.textContent).toBe("Pagamento não concluído");
    expect(screen.getByTestId("subscription-subscribe")).toBeTruthy();
    expect(screen.queryByTestId("assinatura-confirmando")).toBeNull();
    expect(screen.queryByTestId("assinatura-confirmando-timeout")).toBeNull();

    await advance(30_000);
    expect(getCalls()).toBe(1);
    expect(vi.getTimerCount()).toBe(0);
    expect(screen.getByTestId("subscription-subscribe")).toBeTruthy();
  });

  it("(h) sem parâmetro e com valor desconhecido: comportamento antigo, sem confirmando nem polling", async () => {
    for (const checkout of [undefined, "xyz"]) {
      apiFetch.mockReset();
      sequence(sem);
      const { unmount } = render(<SubscriptionView checkout={checkout} />);
      await settle();

      expect(screen.getByTestId("subscription-subscribe")).toBeTruthy();
      expect(screen.queryByTestId("assinatura-confirmando")).toBeNull();
      expect(screen.queryByTestId("assinatura-confirmando-timeout")).toBeNull();
      expect(screen.queryByTestId("assinatura-checkout-cancelado")).toBeNull();

      await advance(30_000);
      expect(getCalls()).toBe(1);
      expect(screen.getByTestId("subscription-subscribe")).toBeTruthy();
      unmount();
    }
  });

  it("(i) desmontar durante o ciclo limpa o timer: nenhuma consulta depois", async () => {
    sequence(sem);
    const { unmount } = render(<SubscriptionView checkout="sucesso" />);
    await settle();
    expect(getCalls()).toBe(1);

    unmount();
    expect(vi.getTimerCount()).toBe(0);

    await advance(30_000);
    expect(getCalls()).toBe(1);
  });

  it("(j) assinatura encerrada (ended, entitled:false) com sucesso entra em confirmando", async () => {
    sequence(() =>
      json(200, { ...SEM_ASSINATURA, status: "ended", entitled: false }),
    );
    render(<SubscriptionView checkout="sucesso" />);
    await settle();

    expect(screen.getByTestId("assinatura-confirmando")).toBeTruthy();
    expect(screen.queryByTestId("subscription-subscribe")).toBeNull();
    expect(screen.queryByTestId("subscription-ended")).toBeNull();
  });

  it("(k) 401 durante a reconsulta redireciona ao login e para de consultar", async () => {
    sequence(sem, naoAutorizado);
    render(<SubscriptionView checkout="sucesso" />);
    await settle();

    await advance(3000);
    expect(getCalls()).toBe(2);
    expect(replaceMock).toHaveBeenCalledWith("/login?redirect=%2Fassinatura");

    await advance(30_000);
    expect(getCalls()).toBe(2);
    expect(vi.getTimerCount()).toBe(0);
  });
});
