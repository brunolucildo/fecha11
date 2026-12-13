import Image from "next/image";
import { cn } from "@/lib/utils";

/**
 * Logo horizontal FECHA 11+. `onBand` = sobre a faixa escura da marca (sempre a
 * versão de letras claras, nos dois temas); sem `onBand` segue o tema da página.
 * O nome do produto no texto continua "Fecha11" (BRAND.md).
 */
export function BrandLogo({
  className,
  onBand = false,
  priority = false,
}: {
  className?: string;
  onBand?: boolean;
  priority?: boolean;
}) {
  const size = { width: 220, height: 62 };
  if (onBand) {
    return (
      <Image
        src="/fecha11-horizontal-dark.svg"
        alt="Fecha11"
        priority={priority}
        {...size}
        className={cn("h-8 w-auto", className)}
      />
    );
  }
  return (
    <>
      <Image
        src="/fecha11-horizontal-light.svg"
        alt="Fecha11"
        priority={priority}
        {...size}
        className={cn("h-8 w-auto dark:hidden", className)}
      />
      <Image
        src="/fecha11-horizontal-dark.svg"
        alt="Fecha11"
        priority={priority}
        {...size}
        className={cn("hidden h-8 w-auto dark:block", className)}
      />
    </>
  );
}
