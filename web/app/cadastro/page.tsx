"use client";

import { Suspense, useEffect, useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { getApiUrl } from "@/lib/api";
import {
  parseSafeRedirectTarget,
  rememberPostAuthRedirect,
} from "@/lib/post-auth-redirect";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";

/**
 * Página de cadastro (Fatia 4, `.plans/0002-user-registration-email-verification-plan.md`,
 * R1). Consome `POST /api/v1/auth/register` (contrato exato em "Contratos
 * HTTP" do plano): `201` redireciona para `/verifique-seu-email?email=...`;
 * `409` mostra mensagem genérica de e-mail já cadastrado (R2 — nunca revela
 * mais que isso); `400` (`ValidationProblemDetails`) mostra as mensagens em
 * PT-BR já geradas pelo back (política de senha, confirmação divergente).
 */

type FormFields = {
  fullName: string;
  email: string;
  password: string;
  passwordConfirmation: string;
};

type SubmitState =
  | { kind: "idle" }
  | { kind: "loading" }
  | { kind: "validation-error"; messages: string[] }
  | { kind: "conflict-error"; message: string }
  | { kind: "network-error" };

type ProblemDetails = {
  title?: string;
};

type ValidationProblemDetails = {
  errors?: Record<string, string[]>;
};

const initialFields: FormFields = {
  fullName: "",
  email: "",
  password: "",
  passwordConfirmation: "",
};

function CadastroForm() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const [fields, setFields] = useState<FormFields>(initialFields);
  const [state, setState] = useState<SubmitState>({ kind: "idle" });

  // Spec 0009 R4: `?redirect=` seguro é guardado (24 h) e atravessa
  // verifique-seu-email/confirmar-email pela chave, não pela query.
  const redirectParam = searchParams.get("redirect") ?? "";
  const safeRedirect = parseSafeRedirectTarget(redirectParam);
  const loginHref = safeRedirect
    ? `/login?redirect=${encodeURIComponent(safeRedirect)}`
    : null;

  useEffect(() => {
    if (safeRedirect) {
      rememberPostAuthRedirect(safeRedirect);
    }
  }, [safeRedirect]);

  function updateField<K extends keyof FormFields>(key: K, value: string) {
    setFields((previous) => ({ ...previous, [key]: value }));
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setState({ kind: "loading" });

    try {
      const response = await fetch(`${getApiUrl()}/api/v1/auth/register`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(fields),
      });

      if (response.status === 201) {
        router.push(
          `/verifique-seu-email?email=${encodeURIComponent(fields.email)}`,
        );
        return;
      }

      if (response.status === 409) {
        const problem = (await response
          .json()
          .catch(() => null)) as ProblemDetails | null;
        setState({
          kind: "conflict-error",
          message: problem?.title ?? "Este e-mail já está cadastrado.",
        });
        return;
      }

      if (response.status === 400) {
        const problem = (await response
          .json()
          .catch(() => null)) as ValidationProblemDetails | null;
        const messages = Object.values(problem?.errors ?? {}).flat();
        setState({
          kind: "validation-error",
          messages:
            messages.length > 0
              ? messages
              : [
                  "Não foi possível concluir o cadastro. Confira os dados informados.",
                ],
        });
        return;
      }

      setState({ kind: "network-error" });
    } catch {
      setState({ kind: "network-error" });
    }
  }

  const isLoading = state.kind === "loading";

  return (
    <main className="flex flex-1 flex-col items-center justify-center gap-6 bg-background px-6 py-16 text-foreground">
      <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
        Criar conta
      </h1>

      <form
        onSubmit={handleSubmit}
        data-testid="cadastro-form"
        className="flex w-full max-w-sm flex-col gap-4 rounded-lg border border-border bg-card p-6 text-card-foreground"
      >
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="fullName">Nome completo</Label>
          <Input
            id="fullName"
            name="fullName"
            type="text"
            autoComplete="name"
            required
            value={fields.fullName}
            onChange={(event) => updateField("fullName", event.target.value)}
          />
        </div>

        <div className="flex flex-col gap-1.5">
          <Label htmlFor="email">E-mail</Label>
          <Input
            id="email"
            name="email"
            type="email"
            autoComplete="email"
            required
            value={fields.email}
            onChange={(event) => updateField("email", event.target.value)}
          />
        </div>

        <div className="flex flex-col gap-1.5">
          <Label htmlFor="password">Senha</Label>
          <Input
            id="password"
            name="password"
            type="password"
            autoComplete="new-password"
            required
            value={fields.password}
            onChange={(event) => updateField("password", event.target.value)}
          />
        </div>

        <div className="flex flex-col gap-1.5">
          <Label htmlFor="passwordConfirmation">Confirmar senha</Label>
          <Input
            id="passwordConfirmation"
            name="passwordConfirmation"
            type="password"
            autoComplete="new-password"
            required
            value={fields.passwordConfirmation}
            onChange={(event) =>
              updateField("passwordConfirmation", event.target.value)
            }
          />
        </div>

        {state.kind === "validation-error" && (
          <ul
            role="alert"
            data-testid="cadastro-error"
            className="list-disc space-y-1 rounded-md bg-[var(--color-danger-bg)] px-4 py-3 pl-8 text-sm font-medium text-[var(--color-danger)]"
          >
            {state.messages.map((message) => (
              <li key={message}>{message}</li>
            ))}
          </ul>
        )}

        {state.kind === "conflict-error" && (
          <p
            role="alert"
            data-testid="cadastro-error"
            className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
          >
            {state.message}
          </p>
        )}

        {state.kind === "network-error" && (
          <p
            role="alert"
            data-testid="cadastro-error"
            className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
          >
            Não foi possível falar com o servidor agora. Verifique sua conexão
            ou tente novamente em instantes.
          </p>
        )}

        <Button
          type="submit"
          disabled={isLoading}
          data-testid="cadastro-submit"
        >
          {isLoading ? "Cadastrando…" : "Criar conta"}
        </Button>
      </form>

      {loginHref && (
        <Link
          href={loginHref}
          data-testid="cadastro-login-link"
          className="text-sm font-medium text-foreground underline underline-offset-4"
        >
          Já tenho conta
        </Link>
      )}
    </main>
  );
}

export default function CadastroPage() {
  return (
    <Suspense>
      <CadastroForm />
    </Suspense>
  );
}
