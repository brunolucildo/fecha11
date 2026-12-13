"use client";

import { useEffect, useState } from "react";
import { Database, DatabaseZap, Loader2 } from "lucide-react";
import { getApiUrl } from "@/lib/api";
import { AuthPage, StateBadge } from "@/components/auth-kit";

/**
 * Página de health-check (Fatia 3, `.plans/0001-project-foundation-plan.md`,
 * R6). Decisão: rota própria (`/health`) em vez de uma seção na página
 * inicial — mantém `app/page.tsx` intacto (Fatia 1, já testado) e dá uma URL
 * estável para checagem manual e para o teste E2E (Playwright), espelhando
 * o nome do endpoint do back-end (`GET /api/v1/health`).
 */

type HealthState =
  | { kind: "loading" }
  | { kind: "success"; database: string }
  | { kind: "error"; message: string };

async function fetchHealth(signal: AbortSignal): Promise<HealthState> {
  try {
    const response = await fetch(`${getApiUrl()}/api/v1/health`, { signal });

    if (!response.ok) {
      return {
        kind: "error",
        message:
          "O servidor respondeu, mas relatou um problema para verificar o banco de dados. Tente novamente em instantes.",
      };
    }

    const data = (await response.json()) as {
      status: string;
      database: string;
    };
    return { kind: "success", database: data.database };
  } catch {
    return {
      kind: "error",
      message:
        "Não foi possível falar com o servidor agora. Verifique sua conexão ou tente novamente em instantes.",
    };
  }
}

export default function HealthPage() {
  const [state, setState] = useState<HealthState>({ kind: "loading" });

  useEffect(() => {
    const controller = new AbortController();
    const timeoutId = setTimeout(() => controller.abort(), 8000);

    fetchHealth(controller.signal)
      .then(setState)
      .finally(() => clearTimeout(timeoutId));

    return () => {
      clearTimeout(timeoutId);
      controller.abort();
    };
  }, []);

  return (
    <AuthPage
      title="Status do sistema"
      description="Conferência rápida: o app está falando com o banco?"
    >
      <div
        role="status"
        aria-live="polite"
        data-testid="health-status"
        className="flex flex-col gap-4"
      >
        {state.kind === "loading" && (
          <>
            <span
              aria-hidden="true"
              className="flex size-20 items-center justify-center rounded-full bg-muted text-muted-foreground"
            >
              <Loader2 className="size-9 motion-safe:animate-spin" />
            </span>
            <p className="text-muted-foreground">
              Verificando conexão com o banco de dados…
            </p>
          </>
        )}

        {state.kind === "success" && (
          <>
            <StateBadge icon={Database} tone="success" />
            <p className="text-lg font-semibold text-success">
              Tudo certo: o banco de dados está conectado.
            </p>
          </>
        )}

        {state.kind === "error" && (
          <>
            <StateBadge icon={DatabaseZap} tone="danger" />
            <p className="text-lg font-semibold text-danger">{state.message}</p>
          </>
        )}
      </div>
    </AuthPage>
  );
}
