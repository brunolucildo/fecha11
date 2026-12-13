"use client";

import { useCallback, useEffect, useState } from "react";
import { Button } from "@/components/ui/button";
import { SectionTitle } from "@/components/ui/page";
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
      className="flex w-full max-w-2xl flex-col gap-3"
    >
      <SectionTitle id="push-toggle-title">Avisos no aparelho</SectionTitle>

      {state === "unsupported" && (
        <p className="max-w-prose text-sm leading-relaxed text-muted-foreground">
          Este navegador não suporta avisos no aparelho. No iPhone, adicione o
          Fecha11 à tela inicial para receber.
        </p>
      )}

      {state === "denied" && (
        <p className="max-w-prose text-sm leading-relaxed text-muted-foreground">
          Os avisos estão bloqueados neste navegador. Libere nas configurações
          do navegador para o Fecha11 e volte aqui.
        </p>
      )}

      {state === "disabled" && (
        <>
          <p className="max-w-prose text-sm leading-relaxed text-muted-foreground">
            Receba um aviso quando alguém responder seu pedido de vaga ou uma
            partida sua mudar, mesmo com o Fecha11 fechado.
          </p>
          <Button
            type="button"
            onClick={() => void handleEnable()}
            disabled={busy}
            className="self-start"
          >
            Ativar avisos neste aparelho
          </Button>
        </>
      )}

      {state === "enabled" && (
        <>
          <p className="max-w-prose text-sm leading-relaxed text-muted-foreground">
            Os avisos estão ativos neste aparelho.
          </p>
          <Button
            type="button"
            variant="outline"
            onClick={() => void handleDisable()}
            disabled={busy}
            className="self-start"
          >
            Desativar avisos neste aparelho
          </Button>
        </>
      )}

      {error && (
        <p role="alert" className="text-sm font-medium text-danger">
          {error}
        </p>
      )}
    </section>
  );
}
