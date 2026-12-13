"use client";

import Image from "next/image";
import Link from "next/link";
import { Button } from "@/components/ui/button";
import { useAuth } from "@/lib/auth-context";

const CTA_CLASS = "min-h-11 min-w-40 px-5 text-base";

/**
 * Home (spec 0030, R1). O tema e a navegação ficam na barra global; aqui só o
 * hero e as chamadas por sessão. Em `loading` nenhum botão aparece, para não
 * piscar o estado errado.
 */
export default function Home() {
  const auth = useAuth();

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

      {auth.status === "anonymous" && (
        <div className="flex flex-wrap items-center justify-center gap-3">
          <Button asChild size="lg" className={CTA_CLASS}>
            <Link href="/login" data-testid="home-cta-entrar">
              Entrar
            </Link>
          </Button>
          <Button asChild size="lg" variant="outline" className={CTA_CLASS}>
            <Link href="/cadastro" data-testid="home-cta-cadastro">
              Criar conta
            </Link>
          </Button>
        </div>
      )}

      {auth.status === "authenticated" && (
        <div className="flex flex-wrap items-center justify-center gap-3">
          <Button asChild size="lg" className={CTA_CLASS}>
            <Link href="/explorar" data-testid="home-cta-explorar">
              Explorar partidas
            </Link>
          </Button>
          <Button asChild size="lg" variant="outline" className={CTA_CLASS}>
            <Link
              href="/minhas-partidas"
              data-testid="home-cta-minhas-partidas"
            >
              Minhas partidas
            </Link>
          </Button>
        </div>
      )}

      <Link
        href="/health"
        data-testid="home-health-link"
        className="inline-flex min-h-11 items-center text-sm text-muted-foreground underline-offset-4 hover:underline"
      >
        Status do sistema
      </Link>
    </main>
  );
}
