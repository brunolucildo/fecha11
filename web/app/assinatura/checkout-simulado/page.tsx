"use client";

import { useState } from "react";
import { useRouter } from "next/navigation";
import { Button } from "@/components/ui/button";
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
    <main className="mx-auto flex w-full max-w-xl flex-1 flex-col gap-4 bg-background px-6 py-10 text-foreground">
      <h1 className="font-display text-3xl font-bold uppercase">
        Pagamento simulado
      </h1>
      <p className="text-sm text-muted-foreground">
        Ambiente de desenvolvimento: nenhuma cobrança real é feita.
      </p>
      <Button
        disabled={busy}
        onClick={complete}
        data-testid="checkout-simulado-concluir"
      >
        Concluir pagamento simulado
      </Button>
      {failed && (
        <p
          role="alert"
          className="text-sm text-destructive"
          data-testid="checkout-simulado-erro"
        >
          O pagamento simulado não está disponível.
        </p>
      )}
    </main>
  );
}
