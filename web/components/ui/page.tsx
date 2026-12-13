import * as React from "react";
import { cn } from "@/lib/utils";

/**
 * Casca de página: coluna central, margem lateral de 20 px no celular
 * (`--space-page-x`) e largura máxima no desktop. `width="wide"` para listagens.
 */
export function PageShell({
  className,
  width = "default",
  ...props
}: React.ComponentProps<"main"> & { width?: "narrow" | "default" | "wide" }) {
  return (
    <main
      className={cn(
        "mx-auto flex w-full flex-1 flex-col gap-6 px-5 pt-6 pb-10 md:px-8 md:pt-10",
        width === "narrow" && "max-w-md",
        width === "default" && "max-w-2xl",
        width === "wide" && "max-w-6xl",
        className,
      )}
      {...props}
    />
  );
}

/** Título de tela: Barlow Condensed 800 em caixa alta, alinhado à esquerda. */
export function PageTitle({
  title,
  description,
  actions,
  className,
  ...props
}: Omit<React.ComponentProps<"h1">, "title"> & {
  title: React.ReactNode;
  description?: React.ReactNode;
  actions?: React.ReactNode;
}) {
  return (
    <header className={cn("flex items-end justify-between gap-4", className)}>
      <div className="flex min-w-0 flex-col gap-2">
        <h1 className="headline text-[38px] md:text-5xl" {...props}>
          {title}
        </h1>
        {description && (
          <p className="max-w-prose text-[15px] leading-relaxed text-muted-foreground">
            {description}
          </p>
        )}
      </div>
      {actions}
    </header>
  );
}

/** Título de seção dentro de uma tela ("ESCALAÇÃO", "CONFIRMADAS"). */
export function SectionTitle({
  className,
  ...props
}: React.ComponentProps<"h2">) {
  return <h2 className={cn("headline text-2xl", className)} {...props} />;
}

/** Bloco de conteúdo: superfície do tema, raio de 20 px, borda de 1 px. */
export function Surface({
  className,
  ...props
}: React.ComponentProps<"section">) {
  return (
    <section
      className={cn(
        "flex flex-col gap-4 rounded-xl border border-border bg-card p-5 text-card-foreground md:p-6",
        className,
      )}
      {...props}
    />
  );
}
