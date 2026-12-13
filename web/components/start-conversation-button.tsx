"use client";

import { useState } from "react";
import { useRouter } from "next/navigation";
import { Button } from "@/components/ui/button";
import {
  startConversation,
  startErrorMessage,
  type DmTarget,
} from "@/lib/messages";

/**
 * Inicia (ou reabre) a conversa direta pelo contexto compartilhado e leva a ela
 * (spec 0027). Falha mostra uma mensagem genérica, sem revelar o motivo.
 */
export function StartConversationButton({
  target,
  label = "Enviar mensagem",
  ariaLabel,
  testId = "start-conversation",
  variant = "outline",
  className,
}: {
  target: DmTarget;
  label?: string;
  ariaLabel?: string;
  testId?: string;
  variant?: "outline" | "ghost" | "default" | "link";
  className?: string;
}) {
  const router = useRouter();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const start = async () => {
    setBusy(true);
    setError(null);
    const result = await startConversation(target);
    setBusy(false);
    if (result.kind === "ok") {
      router.push(`/mensagens/${result.value.id}`);
      return;
    }
    if (result.kind === "unauthorized") {
      router.push("/login");
      return;
    }
    setError(startErrorMessage(result.kind === "failed" ? result.code : null));
  };

  return (
    <span className="flex flex-col items-start gap-1">
      <Button
        type="button"
        variant={variant}
        size="sm"
        className={className}
        disabled={busy}
        aria-label={ariaLabel}
        onClick={() => void start()}
        data-testid={testId}
      >
        {busy ? "Abrindo…" : label}
      </Button>
      {error && (
        <span
          role="status"
          className="text-xs font-medium text-danger"
          data-testid={`${testId}-error`}
        >
          {error}
        </span>
      )}
    </span>
  );
}
