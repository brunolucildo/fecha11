"use client";

import { useState } from "react";
import { useRouter } from "next/navigation";
import { Button } from "@/components/ui/button";
import { PageShell, PageTitle } from "@/components/ui/page";
import { completeSimulatedCheckout } from "@/lib/subscription";

/**
 * Checkout simulado (spec 0029, A5): destino do gateway `Fake`, só para desenvolvimento e E2E. O
 * endpoint do back só existe em Development com `Billing:Provider=Fake`; fora dele responde 404 e
 * esta página mostra que o pagamento simulado não está disponível.
 */
export default function CheckoutSimuladoPage() {
  const router = useRouter();
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);

  async function complete() {
    setBusy(true);
    setFailed(false);
    const result = await completeSimulatedCheckout();
    if (result.kind === "ok") {
      router.replace("/assinatura");
      return;
    }
    setBusy(false);
    setFailed(true);
  }

  return (
    <PageShell>
      <PageTitle
        title="Pagamento simulado"
        description="Ambiente de desenvolvimento: nenhuma cobrança real é feita."
      />
      <Button
        size="lg"
        disabled={busy}
        onClick={complete}
        data-testid="checkout-simulado-concluir"
        className="w-full sm:w-fit"
      >
        Concluir pagamento simulado
      </Button>
      {failed && (
        <p
          role="alert"
          className="rounded-xl bg-danger-bg px-4 py-3 text-sm font-medium text-danger"
          data-testid="checkout-simulado-erro"
        >
          O pagamento simulado não está disponível.
        </p>
      )}
    </PageShell>
  );
}
