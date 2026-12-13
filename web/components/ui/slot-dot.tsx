import { Plus } from "lucide-react";
import { cn } from "@/lib/utils";

/** Iniciais (até 2) a partir de um nome. */
export function initialsOf(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) return "?";
  const first = parts[0][0] ?? "";
  const last = parts.length > 1 ? (parts[parts.length - 1][0] ?? "") : "";
  return (first + last).toUpperCase();
}

const BASE =
  "inline-flex size-11 shrink-0 items-center justify-center rounded-full text-sm font-semibold";

/**
 * Vaga da escalação. `filled` = jogador confirmado (iniciais; `emphasis` pinta
 * o próprio usuário no accent). Vaga livre = círculo tracejado com "+", o eco do
 * "+" do logo (DESIGN.md).
 */
export function SlotDot({
  kind,
  label,
  emphasis,
  className,
}: {
  kind: "filled" | "empty" | "more";
  label?: string;
  emphasis?: boolean;
  className?: string;
}) {
  if (kind === "empty") {
    return (
      <span
        aria-hidden="true"
        className={cn(
          BASE,
          "border-2 border-dashed border-primary/70 text-primary",
          className,
        )}
      >
        <Plus className="size-4" strokeWidth={3} />
      </span>
    );
  }
  return (
    <span
      className={cn(
        BASE,
        "score text-[15px]",
        emphasis
          ? "bg-primary text-primary-foreground"
          : "bg-muted text-foreground",
        className,
      )}
    >
      {label}
    </span>
  );
}
