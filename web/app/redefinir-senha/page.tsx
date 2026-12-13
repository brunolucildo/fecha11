"use client";

import { Suspense, useEffect, useState, type FormEvent } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import Link from "next/link";
import { getApiUrl } from "@/lib/api";
import { Button } from "@/components/ui/button";
import { LinkIcon, ShieldCheck } from "lucide-react";
import {
  AuthPage,
  FormAlert,
  FormField,
  MessageList,
  StateBadge,
} from "@/components/auth-kit";

/**
 * Página "redefinir senha" (Fatia 2,
 * `.plans/0004-password-recovery-change-plan.md`, R3/R4/R7). Lê `userId` e
 * `token` da query string (link montado por `SendPasswordResetEmailJob`) e,
 * logo em seguida, chama `router.replace("/redefinir-senha", { scroll: false })`
 * para limpar a URL visível/histórico (achado M10 do plano) — os valores já
 * foram capturados em estado local antes disso.
 *
 * Consome `POST /api/v1/auth/reset-password` direto via
 * `getApiUrl()`/`NEXT_PUBLIC_API_URL` (não pelo rewrite de sessão — não
 * depende do cookie `fecha11_refresh`, mesma convenção de
 * `esqueci-minha-senha`). Sucesso (`200`): mensagem + link para `/login`, sem
 * auto-login (decisão do plano). Erro `invalid-or-expired-reset-link` (`400`
 * Problem Details): mensagem + link para `/esqueci-minha-senha` (achado I5,
 * mesmo padrão do link para `/verifique-seu-email` em `confirmar-email`).
 * Erro de validação (`400` `ValidationProblemDetails`): mensagens em PT-BR do
 * back (política de senha, ou confirmação não bate — checada também no
 * front, mesmo padrão de `cadastro`).
 */

type FormFields = {
  newPassword: string;
  newPasswordConfirmation: string;
};

type SubmitState =
  | { kind: "idle" }
  | { kind: "loading" }
  | { kind: "success" }
  | { kind: "validation-error"; messages: string[] }
  | { kind: "invalid-link-error" }
  | { kind: "network-error" };

type ProblemDetails = {
  type?: string;
  title?: string;
};

type ValidationProblemDetails = {
  errors?: Record<string, string[]>;
};

const initialFields: FormFields = {
  newPassword: "",
  newPasswordConfirmation: "",
};

const INVALID_LINK_MESSAGE =
  "O link de redefinição de senha é inválido ou expirou.";
const NETWORK_ERROR_MESSAGE =
  "Não foi possível falar com o servidor agora. Verifique sua conexão ou tente novamente em instantes.";
const PASSWORD_MISMATCH_MESSAGE =
  "A confirmação de senha não corresponde à senha informada.";

function RedefinirSenhaContent() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const [credentials] = useState(() => ({
    userId: searchParams.get("userId") ?? "",
    token: searchParams.get("token") ?? "",
  }));
  const [fields, setFields] = useState<FormFields>(initialFields);
  const [state, setState] = useState<SubmitState>({ kind: "idle" });

  useEffect(() => {
    // Limpa a URL (e o histórico) assim que os valores já foram capturados em
    // estado local — o token de uso único não deve continuar exposto em
    // `document.referrer`/histórico do navegador (achado M10 do plano).
    router.replace("/redefinir-senha", { scroll: false });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  function updateField<K extends keyof FormFields>(key: K, value: string) {
    setFields((previous) => ({ ...previous, [key]: value }));
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();

    if (fields.newPassword !== fields.newPasswordConfirmation) {
      setState({
        kind: "validation-error",
        messages: [PASSWORD_MISMATCH_MESSAGE],
      });
      return;
    }

    setState({ kind: "loading" });

    try {
      const response = await fetch(
        `${getApiUrl()}/api/v1/auth/reset-password`,
        {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            userId: credentials.userId,
            token: credentials.token,
            newPassword: fields.newPassword,
            newPasswordConfirmation: fields.newPasswordConfirmation,
          }),
        },
      );

      if (response.ok) {
        setState({ kind: "success" });
        return;
      }

      if (response.status === 400) {
        const problem = (await response.json().catch(() => null)) as
          (ProblemDetails & ValidationProblemDetails) | null;

        if (
          problem?.type ===
          "https://fecha11.app/errors/invalid-or-expired-reset-link"
        ) {
          setState({ kind: "invalid-link-error" });
          return;
        }

        const messages = Object.values(problem?.errors ?? {}).flat();
        setState({
          kind: "validation-error",
          messages:
            messages.length > 0
              ? messages
              : [
                  "Não foi possível redefinir a senha. Confira os dados informados.",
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

  if (state.kind === "success") {
    return (
      <AuthPage
        title="Redefinir senha"
        description="Senha nova no vestiário, jogo normal."
      >
        <div
          role="status"
          aria-live="polite"
          data-testid="redefinir-senha-status"
          className="flex flex-col gap-6"
        >
          <StateBadge icon={ShieldCheck} tone="success" />
          <p className="text-lg font-semibold text-success">
            Senha redefinida com sucesso! Você já pode entrar com a nova senha.
          </p>

          <Button asChild size="lg" className="w-full">
            <Link href="/login" data-testid="redefinir-senha-login-link">
              Ir para o login
            </Link>
          </Button>
        </div>
      </AuthPage>
    );
  }

  if (state.kind === "invalid-link-error") {
    return (
      <AuthPage
        title="Redefinir senha"
        description="Esse link não vale mais, mas dá para pedir outro."
      >
        <div
          role="status"
          aria-live="polite"
          data-testid="redefinir-senha-status"
          className="flex flex-col gap-6"
        >
          <StateBadge icon={LinkIcon} tone="danger" />
          <p className="text-lg font-semibold text-danger">
            {INVALID_LINK_MESSAGE}
          </p>

          <Button asChild variant="outline" size="lg" className="w-full">
            <Link
              href="/esqueci-minha-senha"
              data-testid="redefinir-senha-resend-link"
            >
              Solicitar novo link de redefinição
            </Link>
          </Button>
        </div>
      </AuthPage>
    );
  }

  return (
    <AuthPage
      title="Redefinir senha"
      description="Escolha uma senha nova para voltar a entrar em campo."
    >
      <form
        onSubmit={handleSubmit}
        data-testid="redefinir-senha-form"
        className="flex flex-col gap-5"
      >
        <p className="leading-relaxed text-muted-foreground">
          Defina uma nova senha para a sua conta.
        </p>

        <FormField
          id="newPassword"
          label="Nova senha"
          name="newPassword"
          type="password"
          autoComplete="new-password"
          required
          value={fields.newPassword}
          onChange={(event) => updateField("newPassword", event.target.value)}
          data-testid="redefinir-senha-new-password-input"
        />

        <FormField
          id="newPasswordConfirmation"
          label="Confirmar nova senha"
          name="newPasswordConfirmation"
          type="password"
          autoComplete="new-password"
          required
          value={fields.newPasswordConfirmation}
          onChange={(event) =>
            updateField("newPasswordConfirmation", event.target.value)
          }
          data-testid="redefinir-senha-confirmation-input"
        />

        {state.kind === "validation-error" && (
          <FormAlert data-testid="redefinir-senha-error">
            <MessageList messages={state.messages} />
          </FormAlert>
        )}

        {state.kind === "network-error" && (
          <FormAlert data-testid="redefinir-senha-error">
            {NETWORK_ERROR_MESSAGE}
          </FormAlert>
        )}

        <Button
          type="submit"
          size="lg"
          disabled={isLoading}
          data-testid="redefinir-senha-submit"
          className="w-full"
        >
          {isLoading ? "Redefinindo…" : "Redefinir senha"}
        </Button>
      </form>
    </AuthPage>
  );
}

export default function RedefinirSenhaPage() {
  return (
    <Suspense>
      <RedefinirSenhaContent />
    </Suspense>
  );
}
