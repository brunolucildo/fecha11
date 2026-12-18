import * as React from "react";
import { cn } from "@/lib/utils";

/**
 * Chip de filtro/seleção (pílula). Estados: padrão, hover, foco, pressionado
 * (`aria-pressed`/`aria-selected` = selecionado), desabilitado. Alvo >= 44 px de
 * altura. `tone="onBand"` é para uso sobre a faixa escura da marca.
 */
export function Chip({
  className,
  selected,
  tone = "default",
  type = "button",
  ...props
}: React.ComponentProps<"button"> & {
  selected?: boolean;
  tone?: "default" | "onBand";
}) {
  return (
    <button
      type={type}
      aria-pressed={props["aria-pressed"] ?? selected}
      data-selected={selected ? "true" : undefined}
      className={cn(
        "inline-flex h-11 shrink-0 items-center justify-center gap-2 rounded-full border px-5 text-sm font-medium whitespace-nowrap transition-[background-color,color,border-color] duration-150 outline-none focus-visible:ring-3 focus-visible:ring-ring/50 disabled:pointer-events-none disabled:opacity-50 [&_svg]:size-4",
        tone === "default" &&
          (selected
            ? "border-foreground bg-foreground text-background"
            : "border-border bg-card text-foreground hover:border-muted-foreground/60"),
        tone === "onBand" &&
          (selected
            ? "border-brand-lime bg-brand-lime text-brand-on-lime"
            : "border-white/15 bg-white/5 text-brand-on-band hover:bg-white/10"),
        className,
      )}
      {...props}
    />
  );
}
