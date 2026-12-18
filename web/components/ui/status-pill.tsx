import * as React from "react";
import { cn } from "@/lib/utils";

export type PillTone =
  "success" | "warning" | "danger" | "neutral" | "accent" | "onPhoto";

const TONES: Record<PillTone, string> = {
  success: "bg-success-bg text-success",
  warning: "bg-warning-bg text-warning",
  danger: "bg-danger-bg text-danger",
  neutral: "bg-muted text-muted-foreground",
  accent: "bg-primary/15 text-primary",
  // Selo sobre foto/gramado: sempre legível, nos dois temas.
  onPhoto: "bg-white text-brand-ink",
};

/**
 * Selo de status. Mapeamento de reserva (DESIGN_SYSTEM.md): confirmada →
 * success; pendente/espera → warning; rejeitada/cancelada/removida → danger.
 */
export function StatusPill({
  tone = "neutral",
  className,
  ...props
}: React.ComponentProps<"span"> & { tone?: PillTone }) {
  return (
    <span
      className={cn(
        "inline-flex items-center gap-1.5 rounded-full px-3 py-1 text-xs leading-none font-semibold whitespace-nowrap",
        TONES[tone],
        className,
      )}
      {...props}
    />
  );
}
