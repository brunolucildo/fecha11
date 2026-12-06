"use client";

import { useEffect, useState } from "react";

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

// Porta real do `Fecha11.Api` em desenvolvimento local (`src/Api/Properties/launchSettings.json`,
// perfil "http"). Sobrescrita em produção via `NEXT_PUBLIC_API_URL` (ver `.env.local.example`).
const DEFAULT_API_URL = "http://localhost:5047";

function getApiUrl() {
  return process.env.NEXT_PUBLIC_API_URL ?? DEFAULT_API_URL;
}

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
    <main className="flex flex-1 flex-col items-center justify-center gap-6 bg-background px-6 py-16 text-foreground">
      <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
        Status do sistema
      </h1>

      <div
        role="status"
        aria-live="polite"
        data-testid="health-status"
        className="w-full max-w-sm rounded-lg border border-border bg-card p-6 text-center text-card-foreground"
      >
        {state.kind === "loading" && (
          <p className="text-sm text-muted-foreground">
            Verificando conexão com o banco de dados…
          </p>
        )}

        {state.kind === "success" && (
          <p className="text-sm font-medium text-[var(--color-success)]">
            Tudo certo: o banco de dados está conectado.
          </p>
        )}

        {state.kind === "error" && (
          <p className="text-sm font-medium text-[var(--color-danger)]">
            {state.message}
          </p>
        )}
      </div>
    </main>
  );
}
