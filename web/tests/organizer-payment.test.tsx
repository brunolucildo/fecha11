import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { OrganizerReservationsPanel } from "@/components/organizer-reservations-panel";
import { paymentErrorMessage } from "@/lib/payments";

/**
 * Spec 0028 (fatia 1): painel do organizador mostra o selo de pagamento só em confirmado de partida
 * paga (o back manda `paymentStatus` nulo no organizador e em partida gratuita), marca/reverte com
 * `PATCH …/payment-status` e traduz os erros. O pagamento acontece fora do app.
 */

const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCC_ID = "aaaaaaaa-0000-0000-0000-000000000001";
const RES_A = "aaaa0001-0000-0000-0000-000000000001";
const RES_ORG = "cccc0003-0000-0000-0000-000000000003";
const LIST = `/api/v1/matches/${MATCH_ID}/occurrences/${OCC_ID}/reservations`;
const PATCH_A = `${LIST}/${RES_A}/payment-status`;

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
const problem = (status: number, code: string) =>
  json(status, { type: `https://fecha11.app/errors/${code}` });

function listItem(id: string, name: string, extra: object) {
  return {
    reservationId: id,
    displayName: name,
    status: "Confirmed",
    createdAt: "2026-12-07T10:00:00+00:00",
    isOrganizer: false,
    paymentStatus: null,
    ...extra,
  };
}

function route(
  items: object[],
  patch: (body: unknown) => Response = () =>
    json(200, { reservationId: RES_A, paymentStatus: "Paid" }),
) {
  apiFetch.mockImplementation((path: string, options?: RequestInit) => {
    if (options?.method === "PATCH" && path === PATCH_A) {
      return Promise.resolve(patch(JSON.parse(String(options.body))));
    }
    if (path.startsWith(`${LIST}?`) || path === LIST) {
      return Promise.resolve(
        json(200, { items, page: 1, pageSize: 20, hasNextPage: false }),
      );
    }
    return Promise.resolve(json(404, {}));
  });
}

async function renderConfirmed() {
  render(
    <OrganizerReservationsPanel
      matchId={MATCH_ID}
      occurrenceId={OCC_ID}
      closed={false}
      availableSlots={3}
      reloadToken={0}
      onChanged={() => undefined}
    />,
  );
  fireEvent.click(await screen.findByTestId("organizer-tab-confirmed"));
}

beforeEach(() => {
  apiFetch.mockReset();
  router.push.mockReset();
  router.replace.mockReset();
});

describe("OrganizerReservationsPanel — pagamento (spec 0028)", () => {
  it("mostra selo e botão só onde o back manda paymentStatus, com o aviso de pagamento fora do app", async () => {
    route([
      listItem(RES_ORG, "Eu (organizador)", { isOrganizer: true }),
      listItem(RES_A, "Rafa M.", { paymentStatus: "Pending" }),
    ]);
    await renderConfirmed();

    expect(
      (await screen.findByTestId(`payment-badge-${RES_A}`)).textContent,
    ).toBe("Pagamento pendente");
    expect(screen.queryByTestId(`payment-badge-${RES_ORG}`)).toBeNull();
    expect(screen.getByTestId("payment-notice").textContent).toContain(
      "fora do app",
    );
  });

  it("partida gratuita (paymentStatus nulo): sem selo, botão nem aviso", async () => {
    route([listItem(RES_A, "Rafa M.", {})]);
    await renderConfirmed();

    await screen.findByTestId(`reservation-item-${RES_A}`);
    expect(screen.queryByTestId(`payment-badge-${RES_A}`)).toBeNull();
    expect(screen.queryByTestId("payment-notice")).toBeNull();
  });

  it("marca como pago e reverte para pendente", async () => {
    let status = "Paid";
    route([listItem(RES_A, "Rafa M.", { paymentStatus: "Pending" })], () =>
      json(200, { reservationId: RES_A, paymentStatus: status }),
    );
    await renderConfirmed();

    fireEvent.click(await screen.findByTestId(`payment-toggle-${RES_A}`));
    await waitFor(() =>
      expect(screen.getByTestId(`payment-badge-${RES_A}`).textContent).toBe(
        "Pago",
      ),
    );
    const patchCall = apiFetch.mock.calls.find(
      ([, options]) => (options as RequestInit | undefined)?.method === "PATCH",
    );
    expect(JSON.parse(String((patchCall?.[1] as RequestInit).body))).toEqual({
      status: "Paid",
    });

    status = "Pending";
    fireEvent.click(screen.getByTestId(`payment-toggle-${RES_A}`));
    await waitFor(() =>
      expect(screen.getByTestId(`payment-badge-${RES_A}`).textContent).toBe(
        "Pagamento pendente",
      ),
    );
  });

  it("erro do back aparece como aviso e o selo não muda", async () => {
    route([listItem(RES_A, "Rafa M.", { paymentStatus: "Pending" })], () =>
      problem(409, "occurrence-cancelled"),
    );
    await renderConfirmed();

    fireEvent.click(await screen.findByTestId(`payment-toggle-${RES_A}`));
    expect(await screen.findByText(/A partida foi cancelada/)).toBeTruthy();
    expect(screen.getByTestId(`payment-badge-${RES_A}`).textContent).toBe(
      "Pagamento pendente",
    );
  });
});

describe("paymentErrorMessage", () => {
  it("traduz códigos conhecidos e cai no genérico", () => {
    expect(paymentErrorMessage("reservation-not-confirmed")).toContain(
      "confirmado",
    );
    expect(paymentErrorMessage(null)).toContain("Não foi possível");
    expect(paymentErrorMessage("x")).toContain("Não foi possível");
  });
});
