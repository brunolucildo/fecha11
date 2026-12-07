"use client";

import { Suspense, useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { useAuth } from "@/lib/auth-context";
import {
  clearPostAuthRedirect,
  parseSafeRedirectTarget,
  readPostAuthRedirect,
  rememberPostAuthRedirect,
} from "@/lib/post-auth-redirect";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";

/**
 * Página de login (Fatia 3, `.plans/0003-login-session-protected-routes-plan.md`,
 * R1/R2/R3/R6; ADR 0009). Chama `AuthProvider.login` (`lib/auth-context.tsx`),
 * que consome `POST /api/v1/auth/login` por caminho relativo (rewrite do
 * Next.js) — nunca `getApiUrl()`/`NEXT_PUBLIC_API_URL`, diferente de
 * `cadastro`/`confirmar-email`/`verifique-seu-email`.
 *
 * Sucesso redireciona para `?redirect=` (validado contra open redirect
 * resolvendo a URL contra a origem atual, não só por prefixo de string — ver
 * `resolveSafeRedirectTarget`) ou `/perfil` por padrão. `401` mostra mensagem
 * genérica de credenciais inválidas; `403` (email-not-verified) mostra
 * mensagem específica com link para `/verifique-seu-email?email=...`
 * (reaproveita o fluxo de reenvio da spec 0002); `429` mostra mensagem de
 * limite de tentativas; erro de rede usa a mesma mensagem genérica de
 * `cadastro/page.tsx`.
 */

type SubmitState =
  | { kind: "idle" }
  | { kind: "loading" }
  | { kind: "invalid-credentials" }
  | { kind: "email-not-verified" }
  | { kind: "rate-limited" }
  | { kind: "network-error" };

/*
 * A validação contra open redirect (`resolveSafeRedirectTarget`) vive em
 * `lib/post-auth-redirect.ts` (spec 0009 R4), junto da persistência do
 * destino. Precedência no sucesso: `?redirect=` válido > destino guardado >
 * `/perfil`.
 */

function LoginForm() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const auth = useAuth();

  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [state, setState] = useState<SubmitState>({ kind: "idle" });

  const redirectParam = searchParams.get("redirect") ?? "";
  const validRedirect = parseSafeRedirectTarget(redirectParam);
  const signupHref = redirectParam
    ? `/cadastro?redirect=${encodeURIComponent(redirectParam)}`
    : "/cadastro";

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setState({ kind: "loading" });

    const result = await auth.login(email, password);

    switch (result.outcome) {
      case "success": {
        const target = validRedirect ?? readPostAuthRedirect() ?? "/perfil";
        clearPostAuthRedirect();
        router.push(target);
        return;
      }

      case "invalid-credentials":
        setState({ kind: "invalid-credentials" });
        return;

      case "email-not-verified":
        setState({ kind: "email-not-verified" });
        return;

      case "rate-limited":
        setState({ kind: "rate-limited" });
        return;

      case "network-error":
        setState({ kind: "network-error" });
        return;
    }
  }

  const isLoading = state.kind === "loading";

  return (
    <main className="flex flex-1 flex-col items-center justify-center gap-6 bg-background px-6 py-16 text-foreground">
      <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
        Entrar
      </h1>

      <form
        onSubmit={handleSubmit}
        data-testid="login-form"
        className="flex w-full max-w-sm flex-col gap-4 rounded-lg border border-border bg-card p-6 text-card-foreground"
      >
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="email">E-mail</Label>
          <Input
            id="email"
            name="email"
            type="email"
            autoComplete="email"
            required
            value={email}
            onChange={(event) => setEmail(event.target.value)}
            data-testid="login-email-input"
          />
        </div>

        <div className="flex flex-col gap-1.5">
          <Label htmlFor="password">Senha</Label>
          <Input
            id="password"
            name="password"
            type="password"
            autoComplete="current-password"
            required
            value={password}
            onChange={(event) => setPassword(event.target.value)}
            data-testid="login-password-input"
          />
        </div>

        {state.kind === "invalid-credentials" && (
          <p
            role="alert"
            data-testid="login-error"
            className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
          >
            E-mail ou senha incorretos.
          </p>
        )}

        {state.kind === "email-not-verified" && (
          <p
            role="alert"
            data-testid="login-error"
            className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
          >
            Confirme seu e-mail para entrar.{" "}
            <Link
              href={`/verifique-seu-email?email=${encodeURIComponent(email)}`}
              data-testid="login-resend-link"
              onClick={() => {
                // Spec 0009 R4: o destino atravessa o reenvio/confirmação.
                if (validRedirect) {
                  rememberPostAuthRedirect(validRedirect);
                }
              }}
              className="underline underline-offset-4"
            >
              Reenviar e-mail de verificação
            </Link>
          </p>
        )}

        {state.kind === "rate-limited" && (
          <p
            role="alert"
            data-testid="login-error"
            className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
          >
            Muitas tentativas. Tente novamente em instantes.
          </p>
        )}

        {state.kind === "network-error" && (
          <p
            role="alert"
            data-testid="login-error"
            className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
          >
            Não foi possível falar com o servidor agora. Verifique sua conexão
            ou tente novamente em instantes.
          </p>
        )}

        <Button type="submit" disabled={isLoading} data-testid="login-submit">
          {isLoading ? "Entrando…" : "Entrar"}
        </Button>
      </form>

      <Link
        href={signupHref}
        data-testid="login-signup-link"
        className="text-sm font-medium text-foreground underline underline-offset-4"
      >
        Criar conta
      </Link>
    </main>
  );
}

export default function LoginPage() {
  return (
    <Suspense>
      <LoginForm />
    </Suspense>
  );
}
