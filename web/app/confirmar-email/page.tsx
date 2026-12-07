"use client";

import { Suspense, useEffect, useState } from "react";
import { useSearchParams } from "next/navigation";
import Link from "next/link";
import { getApiUrl } from "@/lib/api";
import { readPostAuthRedirect } from "@/lib/post-auth-redirect";

/**
 * Página de confirmação de e-mail (Fatia 4,
 * `.plans/0002-user-registration-email-verification-plan.md`, R5/R9). Lê
 * `userId` e `token` da query string (link montado por
 * `SendVerificationEmailJob`) e chama `POST /api/v1/auth/confirm-email`
 * automaticamente ao carregar. Sucesso (`200`) mostra "conta verificada"
 * tanto para `alreadyVerified: false` quanto `true` (R9 — clique duplicado é
 * idempotente, não é tratado como erro nem distinguido visualmente). Erro
 * (`400`) mostra a mensagem única "link inválido ou expirado" vinda do back,
 * com link real para `/verifique-seu-email` (critério de aceite da spec —
 * antes só orientava "peça um novo link na tela de cadastro", que não oferece
 * reenvio nenhum). `429` (rate limit) ganha mensagem própria, para não ser
 * confundido com link inválido/erro de rede.
 */

type ConfirmState =
  | { kind: "loading" }
  | { kind: "success"; redirectTo: string | null }
  | { kind: "error"; message: string; showResendLink: boolean };

const INVALID_LINK_MESSAGE = "O link de verificação é inválido ou expirou.";
const RATE_LIMITED_MESSAGE =
  "Muitas tentativas. Aguarde um instante e tente de novo.";
const NETWORK_ERROR_MESSAGE =
  "Não foi possível falar com o servidor agora. Verifique sua conexão ou tente novamente em instantes.";

function ConfirmarEmailContent() {
  const searchParams = useSearchParams();
  const userId = searchParams.get("userId") ?? "";
  const token = searchParams.get("token") ?? "";
  const [state, setState] = useState<ConfirmState>({ kind: "loading" });

  // `redirectTo` é lido no handler de sucesso (efeito colateral fora do
  // render). Spec 0009 R4.
  const loginHref =
    state.kind === "success" && state.redirectTo
      ? `/login?redirect=${encodeURIComponent(state.redirectTo)}`
      : "/login";

  useEffect(() => {
    const controller = new AbortController();

    async function confirm() {
      try {
        const response = await fetch(
          `${getApiUrl()}/api/v1/auth/confirm-email`,
          {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ userId, token }),
            signal: controller.signal,
          },
        );

        if (response.ok) {
          setState({ kind: "success", redirectTo: readPostAuthRedirect() });
          return;
        }

        if (response.status === 429) {
          setState({
            kind: "error",
            message: RATE_LIMITED_MESSAGE,
            showResendLink: false,
          });
          return;
        }

        setState({
          kind: "error",
          message: INVALID_LINK_MESSAGE,
          showResendLink: true,
        });
      } catch {
        if (controller.signal.aborted) {
          return;
        }

        setState({
          kind: "error",
          message: NETWORK_ERROR_MESSAGE,
          showResendLink: false,
        });
      }
    }

    confirm();

    return () => controller.abort();
  }, [userId, token]);

  return (
    <main className="flex flex-1 flex-col items-center justify-center gap-6 bg-background px-6 py-16 text-foreground">
      <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
        Confirmação de e-mail
      </h1>

      <div
        role="status"
        aria-live="polite"
        data-testid="confirmar-email-status"
        className="flex w-full max-w-sm flex-col items-center gap-4 rounded-lg border border-border bg-card p-6 text-center text-card-foreground"
      >
        {state.kind === "loading" && (
          <p className="text-sm text-muted-foreground">
            Confirmando sua conta…
          </p>
        )}

        {state.kind === "success" && (
          <>
            <p className="text-sm font-medium text-[var(--color-success)]">
              Conta verificada! Você já pode entrar no Fecha11.
            </p>

            {/* Spec 0009 R4: o login apaga a chave; aqui só se lê. */}
            <Link
              href={loginHref}
              data-testid="confirmar-email-login-link"
              className="text-sm font-medium text-foreground underline underline-offset-4"
            >
              Entrar
            </Link>
          </>
        )}

        {state.kind === "error" && (
          <>
            <p className="text-sm font-medium text-[var(--color-danger)]">
              {state.message}
            </p>

            {state.showResendLink && (
              <Link
                href="/verifique-seu-email"
                data-testid="resend-link"
                className="text-sm font-medium text-foreground underline underline-offset-4"
              >
                Solicitar novo link de verificação
              </Link>
            )}
          </>
        )}
      </div>
    </main>
  );
}

export default function ConfirmarEmailPage() {
  return (
    <Suspense>
      <ConfirmarEmailContent />
    </Suspense>
  );
}
