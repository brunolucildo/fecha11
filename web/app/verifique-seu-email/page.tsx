"use client";

import { Suspense, useState } from "react";
import { useSearchParams } from "next/navigation";
import { getApiUrl } from "@/lib/api";
import { Button } from "@/components/ui/button";
import { Mail } from "lucide-react";
import {
  AuthPage,
  FormField,
  FormNotice,
  StateBadge,
} from "@/components/auth-kit";

/**
 * Página "verifique seu e-mail" (Fatia 4,
 * `.plans/0002-user-registration-email-verification-plan.md`, R4/R6). Lê
 * `email` da query string (vindo do redirect de `/cadastro`) e oferece
 * reenvio via `POST /api/v1/auth/resend-verification`, que o back **sempre**
 * responde `202` (R2 — nunca revela se a conta existe), por isso a tela
 * também mostra sempre a mesma mensagem genérica de sucesso, mesmo em caso
 * de falha de rede.
 *
 * Quando `email` não vem pronto na query string (ex.: usuário chegou aqui
 * pelo link "solicitar novo link" de `/confirmar-email`, não por um redirect
 * de `/cadastro`), mostra um campo editável em vez de reenviar para uma
 * string vazia (critério de aceite da spec — "link expirado → oferece
 * reenviar de verdade").
 */

type ResendState = "idle" | "loading" | "sent";

function VerifiqueSeuEmailContent() {
  const searchParams = useSearchParams();
  const emailFromQuery = searchParams.get("email") ?? "";
  const hasEmailFromQuery = emailFromQuery.trim() !== "";
  const [email, setEmail] = useState(emailFromQuery);
  const [resendState, setResendState] = useState<ResendState>("idle");

  async function handleResend() {
    if (email.trim() === "") {
      return;
    }

    setResendState("loading");

    try {
      await fetch(`${getApiUrl()}/api/v1/auth/resend-verification`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ email }),
      });
    } catch {
      // Ignorado de propósito: o back sempre responde 202 e nunca revela se
      // a conta existe ou está verificada (R2) — nem mesmo uma falha de rede
      // local deve mudar a mensagem exibida ao usuário.
    } finally {
      setResendState("sent");
    }
  }

  return (
    <AuthPage
      title="Verifique seu e-mail"
      description="Falta só confirmar o e-mail para entrar em campo."
    >
      <div
        data-testid="verifique-seu-email-card"
        className="flex flex-col gap-6"
      >
        <StateBadge icon={Mail} tone="brand" />

        {hasEmailFromQuery ? (
          <p className="leading-relaxed text-muted-foreground">
            Enviamos um link de confirmação para{" "}
            <strong className="font-semibold text-foreground">
              {emailFromQuery}
            </strong>
            . Abra seu e-mail e clique no link para ativar sua conta.
          </p>
        ) : (
          <>
            <p className="leading-relaxed text-muted-foreground">
              Informe o e-mail da sua conta para receber um novo link de
              confirmação.
            </p>

            <FormField
              id="resend-email"
              label="E-mail"
              name="email"
              type="email"
              autoComplete="email"
              required
              value={email}
              onChange={(event) => setEmail(event.target.value)}
              data-testid="resend-email-input"
            />
          </>
        )}

        <Button
          type="button"
          variant="outline"
          size="lg"
          onClick={handleResend}
          disabled={resendState === "loading" || email.trim() === ""}
          data-testid="resend-button"
          className="w-full"
        >
          {resendState === "loading" ? "Reenviando…" : "Reenviar e-mail"}
        </Button>

        {resendState === "sent" && (
          <FormNotice data-testid="resend-feedback">
            Se o e-mail existir em nossa base, um novo link foi enviado.
          </FormNotice>
        )}
      </div>
    </AuthPage>
  );
}

export default function VerifiqueSeuEmailPage() {
  return (
    <Suspense>
      <VerifiqueSeuEmailContent />
    </Suspense>
  );
}
