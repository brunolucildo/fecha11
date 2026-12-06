import Image from "next/image";
import Link from "next/link";
import { ThemeToggle } from "@/components/theme-toggle";

export default function Home() {
  return (
    <main className="flex flex-1 flex-col items-center justify-center gap-8 bg-background px-6 py-16 text-foreground">
      <Image
        src="/fecha11-horizontal-light.svg"
        alt="Fecha11"
        width={220}
        height={62}
        priority
        className="h-14 w-auto dark:hidden"
      />
      <Image
        src="/fecha11-horizontal-dark.svg"
        alt="Fecha11"
        width={220}
        height={62}
        priority
        className="hidden h-14 w-auto dark:block"
      />
      <div className="flex flex-col items-center gap-2 text-center">
        <h1 className="font-display text-3xl font-semibold uppercase tracking-tight">
          Fecha11
        </h1>
        <p className="max-w-xs text-sm text-muted-foreground">
          Faltou jogador? A gente fecha o time.
        </p>
      </div>
      <ThemeToggle />
      <Link
        href="/health"
        className="text-sm text-muted-foreground underline-offset-4 hover:underline"
      >
        Status do sistema
      </Link>
    </main>
  );
}
