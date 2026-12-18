"use client";

import { useSyncExternalStore } from "react";
import { Moon, Sun } from "lucide-react";
import { useTheme } from "next-themes";
import { cn } from "@/lib/utils";

const subscribeNoop = () => () => {};

/**
 * Alternador de tema: botão redondo de 44 px com ícone (sol no tema escuro =
 * "ir para o claro"). Pensado para a faixa escura do cabeçalho.
 */
export function ThemeToggle({ className }: { className?: string }) {
  const { resolvedTheme, setTheme } = useTheme();
  const mounted = useSyncExternalStore(
    subscribeNoop,
    () => true,
    () => false,
  );

  const isDark = mounted && resolvedTheme === "dark";
  const Icon = isDark ? Sun : Moon;

  return (
    <button
      type="button"
      onClick={() => setTheme(isDark ? "light" : "dark")}
      aria-label="Alternar entre tema claro e escuro"
      aria-hidden={mounted ? undefined : true}
      tabIndex={mounted ? undefined : -1}
      className={cn(
        "flex size-11 items-center justify-center rounded-full border border-white/15 text-brand-on-band outline-none transition-colors hover:bg-white/10 focus-visible:ring-3 focus-visible:ring-brand-lime/60",
        className,
      )}
    >
      <Icon aria-hidden="true" className="size-5" />
    </button>
  );
}
