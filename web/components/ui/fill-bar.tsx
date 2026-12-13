import { cn } from "@/lib/utils";

/**
 * Barra de preenchimento do time ("12/14"). `showCount` mostra o par à direita;
 * o leitor de tela recebe o texto completo em `label`.
 */
export function FillBar({
  value,
  max,
  label,
  showCount = true,
  className,
}: {
  value: number;
  max: number;
  label: string;
  showCount?: boolean;
  className?: string;
}) {
  const pct = max > 0 ? Math.min(100, Math.max(0, (value / max) * 100)) : 0;
  return (
    <div className={cn("flex items-center gap-3", className)}>
      <div
        role="progressbar"
        aria-label={label}
        aria-valuemin={0}
        aria-valuemax={max}
        aria-valuenow={value}
        className="h-2 flex-1 overflow-hidden rounded-full bg-border"
      >
        <div
          className="h-full rounded-full bg-primary transition-[width] duration-500 ease-out-quint"
          style={{ width: `${pct}%` }}
        />
      </div>
      {showCount && (
        <span
          aria-hidden="true"
          className="score text-sm text-muted-foreground"
        >
          {value}/{max}
        </span>
      )}
    </div>
  );
}
