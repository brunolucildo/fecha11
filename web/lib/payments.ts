import { readErrorCode } from "@/lib/api-error";
import { apiFetch } from "@/lib/session";

/**
 * Controle manual de pagamento (spec 0028): o Fecha11 nunca processa dinheiro; o organizador
 * só registra o que combinou fora do app. Nenhuma resposta traz `userId`.
 */

export type PaymentStatus = "Pending" | "Paid";

export const PAYMENT_NOTICE =
  "O pagamento acontece fora do app. O Fecha11 só registra o status informado pelo organizador.";

export const PAYMENT_LABELS: Record<PaymentStatus, string> = {
  Pending: "Pagamento pendente",
  Paid: "Pago",
};

export type PaymentSummary = {
  applicable: boolean;
  pricePerParticipant: number | null;
  paidCount: number;
  pendingCount: number;
  amountPaid: number;
  amountPending: number;
};

/** `null` quando falha: o card some e o resto do painel segue funcionando. */
export async function fetchPaymentSummary(
  matchId: string,
  occurrenceId: string,
): Promise<PaymentSummary | null> {
  try {
    const response = await apiFetch(
      `/api/v1/matches/${encodeURIComponent(matchId)}/occurrences/${encodeURIComponent(occurrenceId)}/reservations/payment-summary`,
    );
    if (!response.ok) {
      return null;
    }
    return (await response.json()) as PaymentSummary;
  } catch {
    return null;
  }
}

export function formatBrl(value: number): string {
  return new Intl.NumberFormat("pt-BR", {
    style: "currency",
    currency: "BRL",
  }).format(value);
}

export type PaymentAction =
  | { kind: "ok"; status: PaymentStatus }
  | { kind: "unauthorized" }
  | { kind: "failed"; code: string | null };

export async function setPaymentStatus(
  matchId: string,
  occurrenceId: string,
  reservationId: string,
  status: PaymentStatus,
): Promise<PaymentAction> {
  try {
    const response = await apiFetch(
      `/api/v1/matches/${encodeURIComponent(matchId)}/occurrences/${encodeURIComponent(occurrenceId)}/reservations/${encodeURIComponent(reservationId)}/payment-status`,
      {
        method: "PATCH",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ status }),
      },
    );
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (response.ok) {
      const body = (await response.json()) as { paymentStatus: PaymentStatus };
      return { kind: "ok", status: body.paymentStatus };
    }
    return { kind: "failed", code: await readErrorCode(response) };
  } catch {
    return { kind: "failed", code: null };
  }
}

const PAYMENT_ERRORS: Record<string, string> = {
  "payment-not-applicable":
    "Esta partida é gratuita ou a reserva é a do organizador: não há pagamento a registrar.",
  "reservation-not-confirmed":
    "Só dá para registrar pagamento de participante confirmado.",
  "occurrence-cancelled":
    "A partida foi cancelada, então o pagamento não pode mais ser alterado.",
  "not-organizer": "Só o organizador pode registrar o pagamento.",
  "reservation-not-found": "Essa reserva não existe mais.",
};

export function paymentErrorMessage(code: string | null): string {
  return (
    (code && PAYMENT_ERRORS[code]) ||
    "Não foi possível registrar o pagamento agora. Tente de novo."
  );
}
