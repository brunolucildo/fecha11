"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { fetchSubscription } from "@/lib/subscription";

/**
 * Link "Assinatura de organizador" no perfil (spec 0029): só aparece com a cobrança ligada
 * (`enabled`), para não mostrar uma tela sem função em produção.
 */
export function SubscriptionLink() {
  const [enabled, setEnabled] = useState(false);

  useEffect(() => {
    let active = true;
    void (async () => {
      const result = await fetchSubscription();
      if (active && result.kind === "ok") {
        setEnabled(result.value.enabled);
      }
    })();
    return () => {
      active = false;
    };
  }, []);

  if (!enabled) {
    return null;
  }

  return (
    <Link
      href="/assinatura"
      data-testid="assinatura-link"
      className="inline-flex min-h-11 items-center text-[15px] font-semibold text-primary underline-offset-4 hover:underline"
    >
      Assinatura de organizador
    </Link>
  );
}
