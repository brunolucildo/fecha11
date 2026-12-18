import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, fireEvent, render, screen } from "@testing-library/react";
import { OrganizerReservationsPanel } from "@/components/organizer-reservations-panel";

/**
 * Spec 0036 (fatias 2 e 3, R1/R2/R6): botão "Mensagem" em variante outline (borda visível) e
 * indício de mais abas à direita na faixa rolável de abas do painel do organizador
 * (`data-more-end`), com foco por teclado levando a aba para a área visível (`scrollIntoView`).
 * Padrão de mocks de `organizer-payment.test.tsx` (que não é editado aqui).
 */

const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCC_ID = "aaaaaaaa-0000-0000-0000-000000000001";
const RES_A = "aaaa0001-0000-0000-0000-000000000001";
const LIST = `/api/v1/matches/${MATCH_ID}/occurrences/${OCC_ID}/reservations`;

const { apiFetch, router } = vi.hoisted(() => ({
  apiFetch: vi.fn(),
  router: { push: vi.fn(), replace: vi.fn() },
}));
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetch(...args),
}));
vi.mock("next/navigation", () => ({ useRouter: () => router }));

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

const SUMMARY = {
  applicable: false,
  pricePerParticipant: 0,
  paidCount: 0,
  pendingCount: 0,
  amountPaid: 0,
  amountPending: 0,
};

function route(items: object[]) {
  apiFetch.mockImplementation((path: string) => {
    if (path === `${LIST}/payment-summary`) {
      return Promise.resolve(json(200, SUMMARY));
    }
    if (path.startsWith(`${LIST}?`) || path === LIST) {
      return Promise.resolve(
        json(200, { items, page: 1, pageSize: 20, hasNextPage: false }),
      );
    }
    return Promise.resolve(json(404, {}));
  });
}

function renderPanel() {
  return render(
    <OrganizerReservationsPanel
      matchId={MATCH_ID}
      occurrenceId={OCC_ID}
      closed={false}
      availableSlots={3}
      reloadToken={0}
      onChanged={() => undefined}
    />,
  );
}

const CONFIRMED_ITEM = {
  reservationId: RES_A,
  displayName: "Rafa M.",
  status: "Confirmed",
  createdAt: "2026-12-07T10:00:00+00:00",
  isOrganizer: false,
  paymentStatus: null,
};

/** Simula contêiner com overflow horizontal (jsdom não faz layout). */
function setOverflow(
  el: HTMLElement,
  metrics: { scrollWidth: number; clientWidth: number; scrollLeft: number },
) {
  for (const [key, value] of Object.entries(metrics)) {
    Object.defineProperty(el, key, {
      configurable: true,
      get: () => value,
    });
  }
}

beforeEach(() => {
  apiFetch.mockReset();
  router.push.mockReset();
  router.replace.mockReset();
});

const originalScrollIntoView = Object.getOwnPropertyDescriptor(
  Element.prototype,
  "scrollIntoView",
);

afterEach(() => {
  vi.restoreAllMocks();
  if (originalScrollIntoView) {
    Object.defineProperty(
      Element.prototype,
      "scrollIntoView",
      originalScrollIntoView,
    );
  } else {
    delete (Element.prototype as { scrollIntoView?: unknown }).scrollIntoView;
  }
});

describe("organizer-tabs — botão Mensagem (spec 0036 R1)", () => {
  it("usa a variante outline (borda visível) e mantém aria-label e data-testid", async () => {
    route([CONFIRMED_ITEM]);
    renderPanel();
    fireEvent.click(await screen.findByTestId("organizer-tab-confirmed"));

    const button = await screen.findByTestId(`reservation-message-${RES_A}`);
    expect(button.getAttribute("aria-label")).toBe(
      "Enviar mensagem para Rafa M.",
    );
    expect(button.textContent).toBe("Mensagem");
    // Variante outline: o `Button` emite `data-variant` com o valor da variante.
    expect(button.getAttribute("data-variant")).toBe("outline");
  });
});

describe("organizer-tabs — indício de mais abas (spec 0036 R2)", () => {
  it("contêiner existe com scroll-fade-end e, sem overflow, não tem data-more-end", () => {
    renderPanel();
    const tabs = screen.getByTestId("organizer-tabs");
    expect(tabs.className).toContain("scroll-fade-end");
    expect(tabs.hasAttribute("data-more-end")).toBe(false);
  });

  it("com overflow mostra data-more-end=true e remove ao chegar ao fim", () => {
    renderPanel();
    const tabs = screen.getByTestId("organizer-tabs");

    act(() => {
      setOverflow(tabs, { scrollWidth: 600, clientWidth: 300, scrollLeft: 0 });
      fireEvent.scroll(tabs);
    });
    expect(tabs.getAttribute("data-more-end")).toBe("true");

    // Meio do caminho ainda tem mais à direita.
    act(() => {
      setOverflow(tabs, {
        scrollWidth: 600,
        clientWidth: 300,
        scrollLeft: 150,
      });
      fireEvent.scroll(tabs);
    });
    expect(tabs.getAttribute("data-more-end")).toBe("true");

    // Chegou ao fim: scrollLeft + clientWidth === scrollWidth.
    act(() => {
      setOverflow(tabs, {
        scrollWidth: 600,
        clientWidth: 300,
        scrollLeft: 300,
      });
      fireEvent.scroll(tabs);
    });
    expect(tabs.hasAttribute("data-more-end")).toBe(false);
  });

  it("tolerância de 1px no fim: scrollLeft + clientWidth = scrollWidth - 1 já conta como fim", () => {
    renderPanel();
    const tabs = screen.getByTestId("organizer-tabs");
    act(() => {
      setOverflow(tabs, {
        scrollWidth: 600,
        clientWidth: 300,
        scrollLeft: 299,
      });
      fireEvent.scroll(tabs);
    });
    expect(tabs.hasAttribute("data-more-end")).toBe(false);
  });
});

describe("organizer-tabs — foco por teclado (spec 0036 R6)", () => {
  it("focar uma aba chama scrollIntoView com inline/block nearest", () => {
    // jsdom não implementa scrollIntoView: define a função antes de espiá-la
    // (o valor original é restaurado em afterEach).
    Object.defineProperty(Element.prototype, "scrollIntoView", {
      configurable: true,
      writable: true,
      value: () => undefined,
    });
    const spy = vi.spyOn(Element.prototype, "scrollIntoView");
    renderPanel();
    const tab = screen.getByTestId("organizer-tab-waitlisted");

    act(() => {
      tab.focus();
    });

    expect(spy).toHaveBeenCalled();
    const target = spy.mock.contexts[0] as HTMLElement;
    expect(target).toBe(tab);
    expect(spy.mock.calls[0][0]).toEqual({
      inline: "nearest",
      block: "nearest",
    });
  });
});

describe("organizer-tabs — testids e roles das abas (spec 0036)", () => {
  it("as 3 abas mantêm testid e aria-pressed; a selecionada muda ao clicar", () => {
    renderPanel();
    const pending = screen.getByTestId("organizer-tab-pending");
    const confirmed = screen.getByTestId("organizer-tab-confirmed");
    const waitlisted = screen.getByTestId("organizer-tab-waitlisted");

    expect(pending.getAttribute("aria-pressed")).toBe("true");
    expect(confirmed.getAttribute("aria-pressed")).toBe("false");
    expect(waitlisted.getAttribute("aria-pressed")).toBe("false");
    expect(pending.textContent).toBe("Pedidos pendentes");
    expect(confirmed.textContent).toBe("Confirmados");
    expect(waitlisted.textContent).toBe("Lista de espera");

    fireEvent.click(waitlisted);
    expect(waitlisted.getAttribute("aria-pressed")).toBe("true");
    expect(pending.getAttribute("aria-pressed")).toBe("false");
  });
});
