"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { AlertCircle, Check, Loader2 } from "lucide-react";
import { Button } from "@/components/ui/button";
import { PageShell, PageTitle, Surface } from "@/components/ui/page";
import { StatusPill } from "@/components/ui/status-pill";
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
export function SubscriptionView({ checkout }: { checkout?: string } = {}) {
  const router = useRouter();
  const auth = useAuth();
  const authenticated = auth.status === "authenticated";
  const [state, setState] = useState<State>({ kind: "loading" });
  const [attempt, setAttempt] = useState(0);
  const [busy, setBusy] = useState(false);
  const [confirmingCancel, setConfirmingCancel] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const [phase, setPhase] = useState<"waiting" | "timeout">("waiting");
  const [refreshing, setRefreshing] = useState(false);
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

  const awaitingPayment =
    checkout === "sucesso" &&
    (state.kind === "error" ||
      (state.kind === "ready" &&
        state.subscription.enabled &&
        !state.subscription.entitled));
  const polling = awaitingPayment && phase === "waiting";

  // Volta do Stripe: o webhook pode demorar; reconsulta a cada 3 s por até 30 s (um ciclo por vez).
  useEffect(() => {
    if (!polling) {
      return;
    }
    let active = true;
    let timer: ReturnType<typeof setTimeout> | undefined;
    let ticks = 0;
    const tick = async () => {
      const result = await fetchSubscription();
      if (!active) {
        return;
      }
      ticks += 1;
      if (result.kind === "unauthorized") {
        router.replace("/login?redirect=%2Fassinatura");
        return;
      }
      if (result.kind === "ok") {
        setState({ kind: "ready", subscription: result.value });
        if (result.value.entitled) {
          return;
        }
      }
      if (ticks >= 10) {
        setPhase("timeout");
        return;
      }
      timer = setTimeout(() => void tick(), 3000);
    };
    timer = setTimeout(() => void tick(), 3000);
    return () => {
      active = false;
      clearTimeout(timer);
    };
  }, [polling, router]);

  async function refreshOnce() {
    setRefreshing(true);
    const result = await fetchSubscription();
    setRefreshing(false);
    if (result.kind === "unauthorized") {
      router.replace("/login?redirect=%2Fassinatura");
    } else if (result.kind === "ok") {
      setState({ kind: "ready", subscription: result.value });
    }
  }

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
      <PageShell className="items-center justify-center">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </PageShell>
    );
  }

  return (
    <PageShell>
      <PageTitle
        title="Assinatura de organizador"
        description="Organize sem limite e apareça primeiro para quem procura jogo."
        actions={
          <Link
            href="/perfil"
            className="inline-flex min-h-11 shrink-0 items-center text-sm font-semibold text-primary underline-offset-4 hover:underline"
          >
            Meu perfil
          </Link>
        }
      />

      {state.kind === "loading" && (
        <p
          className="text-sm text-muted-foreground"
          data-testid="subscription-loading"
        >
          Carregando…
        </p>
      )}

      {awaitingPayment && (
        <Surface
          role="status"
          aria-live="polite"
          data-testid={
            phase === "waiting"
              ? "assinatura-confirmando"
              : "assinatura-confirmando-timeout"
          }
        >
          {phase === "waiting" ? (
            <p className="flex items-center gap-3 text-sm font-medium">
              <Loader2
                aria-hidden="true"
                className="size-5 shrink-0 text-primary motion-safe:animate-spin"
              />
              Confirmando seu pagamento…
            </p>
          ) : (
            <>
              <p className="text-sm">
                Se o pagamento foi feito, a assinatura aparece em instantes.
              </p>
              <Button
                variant="outline"
                size="lg"
                className="w-fit"
                disabled={refreshing}
                onClick={refreshOnce}
                data-testid="assinatura-atualizar"
              >
                Atualizar
              </Button>
            </>
          )}
        </Surface>
      )}

      {state.kind === "error" && !awaitingPayment && (
        <div
          className="flex flex-col items-start gap-3 rounded-xl bg-danger-bg px-5 py-4 text-danger"
          role="status"
        >
          <p
            className="flex items-center gap-2 text-sm font-medium"
            data-testid="subscription-error"
          >
            <AlertCircle aria-hidden="true" className="size-4 shrink-0" />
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
          className="rounded-xl border-2 border-dashed border-border px-5 py-6 text-sm text-muted-foreground"
          data-testid="subscription-unavailable"
        >
          A assinatura de organizador não está disponível no momento.
        </p>
      )}

      {state.kind === "ready" && state.subscription.enabled && (
        <div className="flex flex-col gap-5">
          <ul
            className="flex flex-col gap-3 rounded-xl bg-brand-band p-5 text-brand-on-band md:p-6"
            data-testid="subscription-benefits"
          >
            {[
              <>
                Partidas simultâneas ilimitadas (sem assinatura, até{" "}
                {state.subscription.freeMatchLimit}).
              </>,
              <>
                Suas partidas aparecem em destaque na busca, com o selo
                &quot;Destaque&quot;.
              </>,
            ].map((benefit, index) => (
              <li key={index} className="flex items-start gap-3 text-[15px]">
                <span
                  aria-hidden="true"
                  className="mt-0.5 inline-flex size-6 shrink-0 items-center justify-center rounded-full bg-brand-lime text-brand-on-lime"
                >
                  <Check className="size-3.5" strokeWidth={3} />
                </span>
                <span>{benefit}</span>
              </li>
            ))}
          </ul>

          {state.subscription.entitled ? (
            <Surface data-testid="subscription-active">
              <StatusPill
                tone={
                  state.subscription.status === "pastdue"
                    ? "warning"
                    : "success"
                }
                className="w-fit"
              >
                {state.subscription.status === "pastdue"
                  ? "Pagamento pendente"
                  : "Assinatura ativa"}
              </StatusPill>
              {state.subscription.status === "pastdue" && (
                <p data-testid="subscription-pastdue" className="text-sm">
                  Não conseguimos cobrar sua assinatura. Vamos tentar de novo;
                  se não der certo, ela será encerrada.
                </p>
              )}
              {state.subscription.currentPeriodEnd && (
                <p data-testid="subscription-period" className="text-sm">
                  {state.subscription.cancelAtPeriodEnd
                    ? `Cancelamento agendado: você mantém os benefícios até ${formatPeriodEnd(state.subscription.currentPeriodEnd)}.`
                    : `Período atual até ${formatPeriodEnd(state.subscription.currentPeriodEnd)}.`}
                </p>
              )}
              {!state.subscription.cancelAtPeriodEnd &&
                (confirmingCancel ? (
                  <div className="flex flex-col gap-3 text-sm">
                    <p>
                      Cancelar a assinatura? Você mantém os benefícios até o fim
                      do período pago.
                    </p>
                    <div className="flex flex-wrap gap-2">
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
                    className="w-fit"
                    onClick={() => setConfirmingCancel(true)}
                    data-testid="subscription-cancel"
                  >
                    Cancelar assinatura
                  </Button>
                ))}
            </Surface>
          ) : awaitingPayment ? null : (
            <Surface>
              {checkout === "cancelado" && (
                <p
                  className="rounded-xl bg-muted px-4 py-3 text-sm font-medium"
                  role="status"
                  data-testid="assinatura-checkout-cancelado"
                >
                  Pagamento não concluído
                </p>
              )}
              {state.subscription.planPriceLabel && (
                <p
                  className="score text-4xl text-primary"
                  data-testid="subscription-price"
                >
                  {state.subscription.planPriceLabel}
                </p>
              )}
              {state.subscription.status === "ended" && (
                <p data-testid="subscription-ended" className="text-sm">
                  Sua assinatura anterior foi encerrada.
                </p>
              )}
              <Button
                size="lg"
                disabled={busy}
                onClick={subscribe}
                data-testid="subscription-subscribe"
                className="w-full"
              >
                Assinar
              </Button>
            </Surface>
          )}

          {message && (
            <p
              role="alert"
              className="flex items-center gap-2 rounded-xl bg-danger-bg px-4 py-3 text-sm font-medium text-danger"
              data-testid="subscription-message"
            >
              <AlertCircle aria-hidden="true" className="size-4 shrink-0" />
              {message}
            </p>
          )}
        </div>
      )}
    </PageShell>
  );
}
