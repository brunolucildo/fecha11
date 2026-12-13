"use client";

import { Suspense, useEffect, useState, type FormEvent } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { getApiUrl } from "@/lib/api";
import {
  parseSafeRedirectTarget,
  rememberPostAuthRedirect,
} from "@/lib/post-auth-redirect";
import { Button } from "@/components/ui/button";
import {
  AuthLinkButton,
  AuthPage,
  FormAlert,
  FormField,
  MessageList,
} from "@/components/auth-kit";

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
    <AuthPage
      title="Criar conta"
      description="Leva um minuto. Depois é só achar um racha com vaga perto de você."
    >
      <form
        onSubmit={handleSubmit}
        data-testid="cadastro-form"
        className="flex flex-col gap-5"
      >
        <FormField
          id="fullName"
          label="Nome completo"
          name="fullName"
          type="text"
          autoComplete="name"
          required
          value={fields.fullName}
          onChange={(event) => updateField("fullName", event.target.value)}
        />

        <FormField
          id="email"
          label="E-mail"
          name="email"
          type="email"
          autoComplete="email"
          required
          value={fields.email}
          onChange={(event) => updateField("email", event.target.value)}
        />

        <FormField
          id="password"
          label="Senha"
          name="password"
          type="password"
          autoComplete="new-password"
          required
          value={fields.password}
          onChange={(event) => updateField("password", event.target.value)}
        />

        <FormField
          id="passwordConfirmation"
          label="Confirmar senha"
          name="passwordConfirmation"
          type="password"
          autoComplete="new-password"
          required
          value={fields.passwordConfirmation}
          onChange={(event) =>
            updateField("passwordConfirmation", event.target.value)
          }
        />

        {state.kind === "validation-error" && (
          <FormAlert data-testid="cadastro-error">
            <MessageList messages={state.messages} />
          </FormAlert>
        )}

        {state.kind === "conflict-error" && (
          <FormAlert data-testid="cadastro-error">{state.message}</FormAlert>
        )}

        {state.kind === "network-error" && (
          <FormAlert data-testid="cadastro-error">
            Não foi possível falar com o servidor agora. Verifique sua conexão
            ou tente novamente em instantes.
          </FormAlert>
        )}

        <Button
          type="submit"
          size="lg"
          disabled={isLoading}
          data-testid="cadastro-submit"
          className="w-full"
        >
          {isLoading ? "Cadastrando…" : "Criar conta"}
        </Button>
      </form>

      {loginHref && (
        <div className="flex flex-col items-center gap-1">
          <p className="text-sm text-muted-foreground">Já joga com a gente?</p>
          <AuthLinkButton href={loginHref} data-testid="cadastro-login-link">
            Já tenho conta
          </AuthLinkButton>
        </div>
      )}
    </AuthPage>
  );
}

export default function CadastroPage() {
  return (
    <Suspense>
      <CadastroForm />
    </Suspense>
  );
}
