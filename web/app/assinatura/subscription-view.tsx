"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { Button } from "@/components/ui/button";
import { useAuth } from "@/lib/auth-context";
import {
  cancelSubscription,
  fetchSubscription,
  formatPeriodEnd,
  startCheckout,
  type SubscriptionState,
} from "@/lib/subscription";

type State =
  | { kind: "loading" }
  | { kind: "error" }
  | { kind: "ready"; subscription: SubscriptionState };

/**
 * Página `/assinatura` (spec 0029): benefícios, assinar, estado atual e cancelar. Só faz sentido com
 * a cobrança ligada (`enabled`); desligada, mostra que a assinatura não está disponível.
 */
export function SubscriptionView() {
  const router = useRouter();
  const auth = useAuth();
  const authenticated = auth.status === "authenticated";
  const [state, setState] = useState<State>({ kind: "loading" });
  const [attempt, setAttempt] = useState(0);
  const [busy, setBusy] = useState(false);
  const [confirmingCancel, setConfirmingCancel] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const reload = useCallback(() => {
    setState({ kind: "loading" });
    setAttempt((value) => value + 1);
  }, []);

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace("/login?redirect=%2Fassinatura");
    }
  }, [auth.status, router]);

  useEffect(() => {
    if (!authenticated) {
      return;
    }
    let active = true;
    void (async () => {
      const result = await fetchSubscription();
      if (!active) {
        return;
      }
      if (result.kind === "unauthorized") {
        router.replace("/login?redirect=%2Fassinatura");
        return;
      }
      setState(
        result.kind === "ok"
          ? { kind: "ready", subscription: result.value }
          : { kind: "error" },
      );
    })();
    return () => {
      active = false;
    };
  }, [authenticated, router, attempt]);

  async function subscribe() {
    setBusy(true);
    setMessage(null);
    const result = await startCheckout();
    if (result.kind === "ok") {
      window.location.assign(result.value);
      return;
    }
    setBusy(false);
    if (result.kind === "unauthorized") {
      router.replace("/login?redirect=%2Fassinatura");
    } else if (
      result.kind === "failed" &&
      result.code === "already-subscribed"
    ) {
      reload();
    } else {
      setMessage("Não deu para iniciar a assinatura agora. Tente de novo.");
    }
  }

  async function cancel() {
    setBusy(true);
    setMessage(null);
    const result = await cancelSubscription();
    setBusy(false);
    setConfirmingCancel(false);
    if (result.kind === "ok") {
      reload();
    } else if (result.kind === "unauthorized") {
      router.replace("/login?redirect=%2Fassinatura");
    } else if (
      result.kind === "failed" &&
      result.code === "no-active-subscription"
    ) {
      reload();
    } else {
      setMessage("Não deu para cancelar agora. Tente de novo.");
    }
  }

  if (!authenticated) {
    return (
      <main className="flex flex-1 flex-col items-center justify-center bg-background px-6 py-16 text-foreground">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </main>
    );
  }

  return (
    <main className="mx-auto flex w-full max-w-xl flex-1 flex-col gap-4 bg-background px-6 py-10 text-foreground">
      <Link
        href="/perfil"
        className="text-sm font-medium underline underline-offset-4"
      >
        Meu perfil
      </Link>
      <h1 className="font-display text-3xl font-bold uppercase">
        Assinatura de organizador
      </h1>

      {state.kind === "loading" && (
        <p
          className="text-sm text-muted-foreground"
          data-testid="subscription-loading"
        >
          Carregando…
        </p>
      )}

      {state.kind === "error" && (
        <div className="flex flex-col gap-2" role="status">
          <p className="text-sm" data-testid="subscription-error">
            Não deu para carregar sua assinatura agora.
          </p>
          <Button
            variant="outline"
            size="sm"
            onClick={reload}
            data-testid="subscription-retry"
          >
            Tentar de novo
          </Button>
        </div>
      )}

      {state.kind === "ready" && !state.subscription.enabled && (
        <p
          className="text-sm text-muted-foreground"
          data-testid="subscription-unavailable"
        >
          A assinatura de organizador não está disponível no momento.
        </p>
      )}

      {state.kind === "ready" && state.subscription.enabled && (
        <div className="flex flex-col gap-4">
          <ul
            className="flex list-disc flex-col gap-1 pl-5 text-sm"
            data-testid="subscription-benefits"
          >
            <li>
              Partidas simultâneas ilimitadas (sem assinatura, até{" "}
              {state.subscription.freeMatchLimit}).
            </li>
            <li>
              Suas partidas aparecem em destaque na busca, com o selo
              &quot;Destaque&quot;.
            </li>
          </ul>

          {state.subscription.entitled ? (
            <div
              className="flex flex-col gap-2 rounded-lg border border-border bg-card p-4 text-sm"
              data-testid="subscription-active"
            >
              <p className="font-semibold">
                {state.subscription.status === "pastdue"
                  ? "Pagamento pendente"
                  : "Assinatura ativa"}
              </p>
              {state.subscription.status === "pastdue" && (
                <p data-testid="subscription-pastdue">
                  Não conseguimos cobrar sua assinatura. Vamos tentar de novo;
                  se não der certo, ela será encerrada.
                </p>
              )}
              {state.subscription.currentPeriodEnd && (
                <p data-testid="subscription-period">
                  {state.subscription.cancelAtPeriodEnd
                    ? `Cancelamento agendado: você mantém os benefícios até ${formatPeriodEnd(state.subscription.currentPeriodEnd)}.`
                    : `Período atual até ${formatPeriodEnd(state.subscription.currentPeriodEnd)}.`}
                </p>
              )}
              {!state.subscription.cancelAtPeriodEnd &&
                (confirmingCancel ? (
                  <div className="flex flex-col gap-2">
                    <p>
                      Cancelar a assinatura? Você mantém os benefícios até o fim
                      do período pago.
                    </p>
                    <div className="flex gap-2">
                      <Button
                        size="sm"
                        variant="destructive"
                        disabled={busy}
                        onClick={cancel}
                        data-testid="subscription-cancel-confirm"
                      >
                        Confirmar cancelamento
                      </Button>
                      <Button
                        size="sm"
                        variant="outline"
                        disabled={busy}
                        onClick={() => setConfirmingCancel(false)}
                      >
                        Voltar
                      </Button>
                    </div>
                  </div>
                ) : (
                  <Button
                    size="sm"
                    variant="outline"
                    onClick={() => setConfirmingCancel(true)}
                    data-testid="subscription-cancel"
                  >
                    Cancelar assinatura
                  </Button>
                ))}
            </div>
          ) : (
            <div className="flex flex-col gap-2 rounded-lg border border-border bg-card p-4 text-sm">
              {state.subscription.planPriceLabel && (
                <p className="font-semibold" data-testid="subscription-price">
                  {state.subscription.planPriceLabel}
                </p>
              )}
              {state.subscription.status === "ended" && (
                <p data-testid="subscription-ended">
                  Sua assinatura anterior foi encerrada.
                </p>
              )}
              <Button
                disabled={busy}
                onClick={subscribe}
                data-testid="subscription-subscribe"
              >
                Assinar
              </Button>
            </div>
          )}

          {message && (
            <p
              role="alert"
              className="text-sm text-destructive"
              data-testid="subscription-message"
            >
              {message}
            </p>
          )}
        </div>
      )}
    </main>
  );
}
