import { readErrorCode } from "@/lib/api-error";
import { apiFetch } from "@/lib/session";

/**
 * Assinatura do organizador (spec 0029, ADR 0033). Contrato do back: `/api/v1/me/subscription`.
 * Nenhuma resposta traz ids do gateway. Com `enabled: false` (provedor de cobrança desligado,
 * o estado de produção até existir um meio real de pagar) não há assinatura, limite nem destaque.
 */

export type SubscriptionStatus = "none" | "active" | "pastdue" | "ended";

export type SubscriptionState = {
  enabled: boolean;
  status: SubscriptionStatus;
  entitled: boolean;
  cancelAtPeriodEnd: boolean;
  currentPeriodEnd: string | null;
  freeMatchLimit: number;
  planPriceLabel: string | null;
};

export type SubscriptionLoad =
  | { kind: "ok"; value: SubscriptionState }
  | { kind: "unauthorized" }
  | { kind: "failed" };

export type SubscriptionAction<T = undefined> =
  | { kind: "ok"; value: T }
  | { kind: "unauthorized" }
  | { kind: "failed"; code: string | null };

const BASE = "/api/v1/me/subscription";

export async function fetchSubscription(): Promise<SubscriptionLoad> {
  try {
    const response = await apiFetch(BASE);
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (!response.ok) {
      return { kind: "failed" };
    }
    return { kind: "ok", value: (await response.json()) as SubscriptionState };
  } catch {
    return { kind: "failed" };
  }
}

async function post<T>(
  path: string,
  parse: (response: Response) => Promise<T>,
): Promise<SubscriptionAction<T>> {
  try {
    const response = await apiFetch(path, { method: "POST" });
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (response.ok) {
      return { kind: "ok", value: await parse(response) };
    }
    return { kind: "failed", code: await readErrorCode(response) };
  } catch {
    return { kind: "failed", code: null };
  }
}

export function startCheckout(): Promise<SubscriptionAction<string>> {
  return post(
    `${BASE}/checkout`,
    async (response) =>
      ((await response.json()) as { checkoutUrl: string }).checkoutUrl,
  );
}

export function cancelSubscription(): Promise<SubscriptionAction> {
  return post(`${BASE}/cancel`, async () => undefined);
}

/** Só existe no back em Development com o gateway simulado (spec 0029, A5). */
export function completeSimulatedCheckout(): Promise<SubscriptionAction> {
  return post("/api/v1/dev/billing/complete-checkout", async () => undefined);
}

export function formatPeriodEnd(iso: string): string {
  return new Intl.DateTimeFormat("pt-BR", {
    day: "2-digit",
    month: "2-digit",
    year: "numeric",
    timeZone: "America/Sao_Paulo",
  }).format(new Date(iso));
}
