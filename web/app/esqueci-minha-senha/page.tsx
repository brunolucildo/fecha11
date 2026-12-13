"use client";

import { useState, type FormEvent } from "react";
import { getApiUrl } from "@/lib/api";
import { Button } from "@/components/ui/button";
import {
  AuthLinkButton,
  AuthPage,
  FormField,
  FormNotice,
} from "@/components/auth-kit";

/**
 * Página "esqueci minha senha" (Fatia 1,
 * `.plans/0004-password-recovery-change-plan.md`, R1/R2). Consome
 * `POST /api/v1/auth/forgot-password` direto via `getApiUrl()`/
 * `NEXT_PUBLIC_API_URL` (não pelo rewrite de sessão — não depende do cookie
 * `fecha11_refresh`, mesma convenção de `cadastro`/`verifique-seu-email`).
 *
 * O back sempre responde `202 Accepted` sem corpo, independente de a conta
 * existir (R2) — por isso a tela sempre mostra a mesma mensagem de sucesso,
 * mesmo em caso de falha de rede (mesmo padrão de `verifique-seu-email`).
 */

type SubmitState = "idle" | "loading" | "sent";

export default function EsqueciMinhaSenhaPage() {
  const [email, setEmail] = useState("");
  const [state, setState] = useState<SubmitState>("idle");

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();

    if (email.trim() === "") {
      return;
    }

    setState("loading");

    try {
      await fetch(`${getApiUrl()}/api/v1/auth/forgot-password`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ email }),
      });
    } catch {
      // Ignorado de propósito: o back sempre responde 202 e nunca revela se
      // a conta existe (R2) — nem mesmo uma falha de rede local deve mudar a
      // mensagem exibida ao usuário.
    } finally {
      setState("sent");
    }
  }

  const isLoading = state === "loading";

  return (
    <AuthPage
      title="Esqueci minha senha"
      description="Passa o e-mail da sua conta que a gente manda o caminho de volta."
    >
      <form
        onSubmit={handleSubmit}
        data-testid="esqueci-senha-form"
        className="flex flex-col gap-5"
      >
        <p className="leading-relaxed text-muted-foreground">
          Informe o e-mail da sua conta. Se ele existir em nossa base, você vai
          receber um link para redefinir sua senha.
        </p>

        <FormField
          id="email"
          label="E-mail"
          name="email"
          type="email"
          autoComplete="email"
          required
          value={email}
          onChange={(event) => setEmail(event.target.value)}
          data-testid="esqueci-senha-email-input"
        />

        <Button
          type="submit"
          size="lg"
          disabled={isLoading || email.trim() === ""}
          data-testid="esqueci-senha-submit"
          className="w-full"
        >
          {isLoading ? "Enviando…" : "Enviar link de redefinição"}
        </Button>

        {state === "sent" && (
          <FormNotice data-testid="esqueci-senha-feedback">
            Se o e-mail existir em nossa base, enviamos um link para redefinir
            sua senha.
          </FormNotice>
        )}
      </form>

      <div className="flex justify-center">
        <AuthLinkButton href="/login">Voltar para o login</AuthLinkButton>
      </div>
    </AuthPage>
  );
}
