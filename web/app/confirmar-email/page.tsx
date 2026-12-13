"use client";

import { Suspense, useEffect, useRef, useState } from "react";
import { useSearchParams } from "next/navigation";
import Link from "next/link";
import { getApiUrl } from "@/lib/api";
import { readPostAuthRedirect } from "@/lib/post-auth-redirect";
import { CheckCheck, LinkIcon, Loader2 } from "lucide-react";
import { Button } from "@/components/ui/button";
import { AuthPage, StateBadge } from "@/components/auth-kit";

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

async function requestConfirmation(
  userId: string,
  token: string,
): Promise<ConfirmState> {
  try {
    const response = await fetch(`${getApiUrl()}/api/v1/auth/confirm-email`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ userId, token }),
    });

    if (response.ok) {
      return { kind: "success", redirectTo: readPostAuthRedirect() };
    }

    if (response.status === 429) {
      return {
        kind: "error",
        message: RATE_LIMITED_MESSAGE,
        showResendLink: false,
      };
    }

    return {
      kind: "error",
      message: INVALID_LINK_MESSAGE,
      showResendLink: true,
    };
  } catch {
    return {
      kind: "error",
      message: NETWORK_ERROR_MESSAGE,
      showResendLink: false,
    };
  }
}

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

  // O token é de uso único: em dev o React Strict Mode monta o efeito duas vezes,
  // e duas requisições fariam a segunda falhar com "link inválido". Uma única
  // requisição por (userId, token); o efeito só decide se ainda vale aplicar o resultado.
  const requestRef = useRef<{
    key: string;
    promise: Promise<ConfirmState>;
  } | null>(null);

  useEffect(() => {
    let active = true;
    const key = `${userId}:${token}`;

    if (requestRef.current?.key !== key) {
      requestRef.current = { key, promise: requestConfirmation(userId, token) };
    }

    void requestRef.current.promise.then((next) => {
      if (active) {
        setState(next);
      }
    });

    return () => {
      active = false;
    };
  }, [userId, token]);

  return (
    <AuthPage
      title="Confirmação de e-mail"
      description="Estamos conferindo o link que você recebeu."
    >
      <div
        role="status"
        aria-live="polite"
        data-testid="confirmar-email-status"
        className="flex flex-col gap-6"
      >
        {state.kind === "loading" && (
          <>
            <span
              aria-hidden="true"
              className="flex size-20 items-center justify-center rounded-full bg-muted text-muted-foreground"
            >
              <Loader2 className="size-9 motion-safe:animate-spin" />
            </span>
            <p className="text-muted-foreground">Confirmando sua conta…</p>
          </>
        )}

        {state.kind === "success" && (
          <>
            <StateBadge icon={CheckCheck} tone="success" />
            <p className="text-lg font-semibold text-success">
              Conta verificada! Você já pode entrar no Fecha11.
            </p>

            {/* Spec 0009 R4: o login apaga a chave; aqui só se lê. */}
            <Button asChild size="lg" className="w-full">
              <Link href={loginHref} data-testid="confirmar-email-login-link">
                Entrar
              </Link>
            </Button>
          </>
        )}

        {state.kind === "error" && (
          <>
            <StateBadge icon={LinkIcon} tone="danger" />
            <p className="text-lg font-semibold text-danger">{state.message}</p>

            {state.showResendLink && (
              <Button asChild variant="outline" size="lg" className="w-full">
                <Link href="/verifique-seu-email" data-testid="resend-link">
                  Solicitar novo link de verificação
                </Link>
              </Button>
            )}
          </>
        )}
      </div>
    </AuthPage>
  );
}

export default function ConfirmarEmailPage() {
  return (
    <Suspense>
      <ConfirmarEmailContent />
    </Suspense>
  );
}
