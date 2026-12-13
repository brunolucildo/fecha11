"use client";

import { useEffect, useState, type FormEvent } from "react";
import { useRouter } from "next/navigation";
import Link from "next/link";
import { useAuth } from "@/lib/auth-context";
import { apiFetch } from "@/lib/session";
import { Button } from "@/components/ui/button";
import { ShieldCheck } from "lucide-react";
import {
  AuthLinkButton,
  AuthPage,
  FormAlert,
  FormField,
  MessageList,
  StateBadge,
} from "@/components/auth-kit";

/**
 * Página "trocar senha" (autenticada — Fatia 3,
 * `.plans/0004-password-recovery-change-plan.md`, R5/R6/R7 caminho de troca).
 * Já protegida pela regra existente de `proxy.ts` (`/perfil` e subrotas) —
 * nenhuma mudança necessária lá. Camada 2 (ADR 0009, item 6, mesmo padrão de
 * `/perfil`): se a renovação silenciosa resolver `"anonymous"`, redireciona
 * para `/login` a partir do cliente.
 *
 * Consome `POST /api/v1/auth/change-password` via `apiFetch` (`lib/session.ts`,
 * caminho relativo) — anexa `Authorization: Bearer` automaticamente e passa
 * pelo rewrite de sessão existente (cookie `fecha11_refresh` enviado pelo
 * browser, sem ação explícita aqui). Sucesso: permanece logado (a troca de
 * senha nunca desloga a sessão atual, R7), mostra mensagem + link de volta
 * para `/perfil`. Senha atual errada: mensagem específica. Senha fraca: lista
 * de erros do back (política de senha, PT-BR). 401 inesperado (não deveria
 * acontecer, o acesso à página já exige sessão válida): redireciona para
 * `/login`.
 */

type FormFields = {
  currentPassword: string;
  newPassword: string;
  newPasswordConfirmation: string;
};

type SubmitState =
  | { kind: "idle" }
  | { kind: "loading" }
  | { kind: "success" }
  | { kind: "incorrect-current-password" }
  | { kind: "validation-error"; messages: string[] }
  | { kind: "network-error" };

type ProblemDetails = {
  type?: string;
  title?: string;
};

type ValidationProblemDetails = {
  errors?: Record<string, string[]>;
};

const initialFields: FormFields = {
  currentPassword: "",
  newPassword: "",
  newPasswordConfirmation: "",
};

const INCORRECT_CURRENT_PASSWORD_MESSAGE =
  "A senha atual informada não confere.";
const NETWORK_ERROR_MESSAGE =
  "Não foi possível falar com o servidor agora. Verifique sua conexão ou tente novamente em instantes.";
const PASSWORD_MISMATCH_MESSAGE =
  "A confirmação de senha não corresponde à senha informada.";

export default function TrocarSenhaPage() {
  const router = useRouter();
  const auth = useAuth();
  const [fields, setFields] = useState<FormFields>(initialFields);
  const [state, setState] = useState<SubmitState>({ kind: "idle" });

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace("/login?redirect=/perfil/senha");
    }
  }, [auth.status, router]);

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
      const response = await apiFetch("/api/v1/auth/change-password", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          currentPassword: fields.currentPassword,
          newPassword: fields.newPassword,
          newPasswordConfirmation: fields.newPasswordConfirmation,
        }),
      });

      if (response.ok) {
        setFields(initialFields);
        setState({ kind: "success" });
        return;
      }

      if (response.status === 400) {
        const problem = (await response.json().catch(() => null)) as
          (ProblemDetails & ValidationProblemDetails) | null;

        if (
          problem?.type ===
          "https://fecha11.app/errors/incorrect-current-password"
        ) {
          setState({ kind: "incorrect-current-password" });
          return;
        }

        const messages = Object.values(problem?.errors ?? {}).flat();
        setState({
          kind: "validation-error",
          messages:
            messages.length > 0
              ? messages
              : [
                  "Não foi possível trocar a senha. Confira os dados informados.",
                ],
        });
        return;
      }

      if (response.status === 401) {
        // Não deveria acontecer (a página já exige sessão válida) — defesa em
        // profundidade: trata como sessão expirada e manda logar de novo.
        router.push("/login?redirect=/perfil/senha");
        return;
      }

      setState({ kind: "network-error" });
    } catch {
      setState({ kind: "network-error" });
    }
  }

  const isLoading = state.kind === "loading";

  if (auth.status !== "authenticated") {
    return (
      <AuthPage title="Trocar senha">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </AuthPage>
    );
  }

  if (state.kind === "success") {
    return (
      <AuthPage
        title="Trocar senha"
        description="Pronto, a conta está com a senha nova."
      >
        <div
          role="status"
          aria-live="polite"
          data-testid="trocar-senha-status"
          className="flex flex-col gap-6"
        >
          <StateBadge icon={ShieldCheck} tone="success" />
          <p className="text-lg font-semibold text-success">
            Senha trocada com sucesso! Outras sessões foram desconectadas, mas
            você continua conectado neste dispositivo.
          </p>

          <Button asChild size="lg" className="w-full">
            <Link href="/perfil" data-testid="trocar-senha-perfil-link">
              Voltar para o perfil
            </Link>
          </Button>
        </div>
      </AuthPage>
    );
  }

  return (
    <AuthPage
      title="Trocar senha"
      description="Confirme a senha atual e escolha a nova."
    >
      <form
        onSubmit={handleSubmit}
        data-testid="trocar-senha-form"
        className="flex flex-col gap-5"
      >
        <p className="leading-relaxed text-muted-foreground">
          Informe sua senha atual e a nova senha desejada.
        </p>

        <FormField
          id="currentPassword"
          label="Senha atual"
          name="currentPassword"
          type="password"
          autoComplete="current-password"
          required
          value={fields.currentPassword}
          onChange={(event) =>
            updateField("currentPassword", event.target.value)
          }
          data-testid="trocar-senha-current-password-input"
        />

        <FormField
          id="newPassword"
          label="Nova senha"
          name="newPassword"
          type="password"
          autoComplete="new-password"
          required
          value={fields.newPassword}
          onChange={(event) => updateField("newPassword", event.target.value)}
          data-testid="trocar-senha-new-password-input"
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
          data-testid="trocar-senha-confirmation-input"
        />

        {state.kind === "incorrect-current-password" && (
          <FormAlert data-testid="trocar-senha-error">
            {INCORRECT_CURRENT_PASSWORD_MESSAGE}
          </FormAlert>
        )}

        {state.kind === "validation-error" && (
          <FormAlert data-testid="trocar-senha-error">
            <MessageList messages={state.messages} />
          </FormAlert>
        )}

        {state.kind === "network-error" && (
          <FormAlert data-testid="trocar-senha-error">
            {NETWORK_ERROR_MESSAGE}
          </FormAlert>
        )}

        <Button
          type="submit"
          size="lg"
          disabled={isLoading}
          data-testid="trocar-senha-submit"
          className="w-full"
        >
          {isLoading ? "Trocando…" : "Trocar senha"}
        </Button>
      </form>

      <div className="flex justify-center">
        <AuthLinkButton href="/perfil">Voltar para o perfil</AuthLinkButton>
      </div>
    </AuthPage>
  );
}
