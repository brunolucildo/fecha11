import * as React from "react";
import { cn } from "@/lib/utils";

/**
 * Estado vazio: um convite à ação (BRAND.md: vazio nunca é só "nada aqui").
 * Borda tracejada ecoa a vaga livre da escalação.
 */
export function EmptyState({
  title,
  children,
  action,
  className,
  ...props
}: Omit<React.ComponentProps<"div">, "title"> & {
  title?: React.ReactNode;
  action?: React.ReactNode;
}) {
  return (
    <div
      className={cn(
        "flex flex-col items-start gap-3 rounded-2xl border-2 border-dashed border-border px-5 py-6 text-sm text-muted-foreground",
        className,
      )}
      {...props}
    >
      {title && <p className="headline text-xl text-foreground">{title}</p>}
      {children && (
        <div className="max-w-prose leading-relaxed">{children}</div>
      )}
      {action}
    </div>
  );
}
