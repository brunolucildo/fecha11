"use client";

import { useCallback, useEffect, useState } from "react";
import {
  disablePush,
  enablePush,
  getPushState,
  syncPushSubscription,
  type PushState,
} from "@/lib/push";

/**
 * Liga/desliga o aviso por push neste aparelho (spec 0020), na página
 * `/notificacoes`. A permissão só é pedida no clique (nunca ao abrir a tela).
 */
export function PushToggle() {
  const [state, setState] = useState<PushState | "loading">("loading");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let active = true;
    void (async () => {
      const current = await getPushState();
      if (!active) {
        return;
      }
      setState(current);
      if (current === "enabled") {
        try {
          await syncPushSubscription();
        } catch {
          // Renovação é melhor esforço; o aviso continua valendo.
        }
      }
    })();
    return () => {
      active = false;
    };
  }, []);

  const handleEnable = useCallback(async () => {
    setBusy(true);
    setError(null);
    const outcome = await enablePush();
    setBusy(false);
    if (outcome === "enabled") {
      setState("enabled");
    } else if (outcome === "denied") {
      setState("denied");
    } else if (outcome === "unsupported") {
      setState("unsupported");
    } else {
      setError("Não deu para ativar os avisos. Tente de novo.");
    }
  }, []);

  const handleDisable = useCallback(async () => {
    setBusy(true);
    setError(null);
    try {
      await disablePush();
      setState("disabled");
    } catch {
      setError("Não deu para desativar os avisos. Tente de novo.");
    } finally {
      setBusy(false);
    }
  }, []);

  if (state === "loading") {
    return null;
  }

  return (
    <section
      aria-labelledby="push-toggle-title"
      className="w-full max-w-2xl rounded-lg border border-border bg-card p-4"
    >
      <h2 id="push-toggle-title" className="text-sm font-semibold">
        Avisos no aparelho
      </h2>

      {state === "unsupported" && (
        <p className="mt-1 text-sm text-muted-foreground">
          Este navegador não suporta avisos no aparelho. No iPhone, adicione o
          Fecha11 à tela inicial para receber.
        </p>
      )}

      {state === "denied" && (
        <p className="mt-1 text-sm text-muted-foreground">
          Os avisos estão bloqueados neste navegador. Libere nas configurações
          do navegador para o Fecha11 e volte aqui.
        </p>
      )}

      {state === "disabled" && (
        <>
          <p className="mt-1 text-sm text-muted-foreground">
            Receba um aviso quando alguém responder seu pedido de vaga ou uma
            partida sua mudar, mesmo com o Fecha11 fechado.
          </p>
          <button
            type="button"
            onClick={() => void handleEnable()}
            disabled={busy}
            className="mt-3 rounded-md bg-primary px-4 py-2 text-sm font-semibold text-primary-foreground disabled:opacity-60"
          >
            Ativar avisos neste aparelho
          </button>
        </>
      )}

      {state === "enabled" && (
        <>
          <p className="mt-1 text-sm text-muted-foreground">
            Os avisos estão ativos neste aparelho.
          </p>
          <button
            type="button"
            onClick={() => void handleDisable()}
            disabled={busy}
            className="mt-3 rounded-md border border-border px-4 py-2 text-sm font-semibold disabled:opacity-60"
          >
            Desativar avisos neste aparelho
          </button>
        </>
      )}

      {error && (
        <p role="alert" className="mt-2 text-sm text-destructive">
          {error}
        </p>
      )}
    </section>
  );
}
