"use client";

import Link from "next/link";
import { Plus } from "lucide-react";
import { Button } from "@/components/ui/button";
import { SectionTitle } from "@/components/ui/page";
import { useAuth } from "@/lib/auth-context";
import { cn } from "@/lib/utils";

const CTA_CLASS = "w-full sm:w-auto sm:min-w-48";

/** Escalação 4-4-3: oito já fecharam, três vagas tracejadas esperando você. */
const LINEUP: { filled: boolean }[][] = [
  [{ filled: true }, { filled: true }, { filled: true }, { filled: true }],
  [{ filled: true }, { filled: true }, { filled: true }, { filled: true }],
  [{ filled: false }, { filled: false }, { filled: false }],
];

const STEPS = [
  {
    title: "Ache um jogo perto",
    text: "Futsal, society ou campo, no horário e no nível que combinam com você.",
  },
  {
    title: "Peça sua vaga",
    text: "Um toque e o organizador responde. Sem grupo lotado de mensagem.",
  },
  {
    title: "Apareça na quadra",
    text: "Vaga confirmada, endereço liberado. É só levar a chuteira.",
  },
] as const;

function enter(delayMs: number): React.CSSProperties {
  return {
    animation: `rise-in 600ms var(--ease-out-quint, ease-out) ${delayMs}ms both`,
  };
}

function Lineup() {
  let order = 0;
  return (
    <div
      aria-hidden="true"
      className="mx-auto flex w-fit flex-col items-center gap-3 rounded-2xl border border-white/10 bg-white/5 px-6 py-5 md:gap-4 md:px-9 md:py-7"
    >
      {LINEUP.map((row, rowIndex) => (
        <div key={rowIndex} className="flex gap-3 md:gap-4">
          {row.map((slot) => {
            const delay = 300 + order++ * 60;
            return (
              <span
                key={order}
                style={enter(delay)}
                className={cn(
                  "inline-flex size-12 items-center justify-center rounded-full md:size-14",
                  slot.filled
                    ? "bg-white/15"
                    : "border-2 border-dashed border-brand-lime text-brand-lime",
                )}
              >
                {!slot.filled && <Plus className="size-5" strokeWidth={3} />}
              </span>
            );
          })}
        </div>
      ))}
      <p
        className="score text-lg tracking-wide text-brand-lime"
        style={enter(900)}
      >
        8/11 · faltam 3
      </p>
    </div>
  );
}

/**
 * Home (spec 0030, R1). O tema e a navegação ficam na barra global; a faixa de
 * marca do cabeçalho continua aqui, no hero. Em `loading` nenhum botão
 * aparece, para não piscar o estado errado.
 */
export default function Home() {
  const auth = useAuth();

  return (
    <main className="flex flex-1 flex-col bg-background text-foreground">
      <section className="rounded-b-3xl bg-brand-band px-5 pt-4 pb-10 text-brand-on-band md:px-8 md:pt-8 md:pb-16">
        <div className="mx-auto grid max-w-5xl items-center gap-10 md:grid-cols-[1.2fr_1fr] md:gap-12">
          <div className="flex flex-col gap-5">
            <h1
              className="headline text-[56px] md:text-[80px]"
              style={enter(0)}
            >
              <span className="sr-only">Fecha11: </span>
              Faltou jogador? A gente fecha o time.
            </h1>
            <p
              className="max-w-md text-base leading-relaxed text-brand-on-band/75"
              style={enter(120)}
            >
              Ache uma pelada com vaga perto de você ou chame a galera para a
              sua. O time fecha, o jogo rola.
            </p>

            {auth.status === "anonymous" && (
              <div
                className="flex flex-col gap-3 pt-2 sm:flex-row"
                style={enter(200)}
              >
                <Button asChild size="lg" variant="lime" className={CTA_CLASS}>
                  <Link href="/login" data-testid="home-cta-entrar">
                    Entrar
                  </Link>
                </Button>
                <Button
                  asChild
                  size="lg"
                  variant="outline"
                  className={cn(
                    CTA_CLASS,
                    "border-white/25 bg-transparent text-brand-on-band hover:bg-white/10 hover:text-brand-on-band",
                  )}
                >
                  <Link href="/cadastro" data-testid="home-cta-cadastro">
                    Criar conta
                  </Link>
                </Button>
              </div>
            )}

            {auth.status === "authenticated" && (
              <div
                className="flex flex-col gap-3 pt-2 sm:flex-row"
                style={enter(200)}
              >
                <Button asChild size="lg" variant="lime" className={CTA_CLASS}>
                  <Link href="/explorar" data-testid="home-cta-explorar">
                    Explorar partidas
                  </Link>
                </Button>
                <Button
                  asChild
                  size="lg"
                  variant="outline"
                  className={cn(
                    CTA_CLASS,
                    "border-white/25 bg-transparent text-brand-on-band hover:bg-white/10 hover:text-brand-on-band",
                  )}
                >
                  <Link
                    href="/minhas-partidas"
                    data-testid="home-cta-minhas-partidas"
                  >
                    Minhas partidas
                  </Link>
                </Button>
              </div>
            )}
          </div>
          <Lineup />
        </div>
      </section>

      <section className="mx-auto flex w-full max-w-5xl flex-col gap-6 px-5 py-10 md:px-8 md:py-14">
        <SectionTitle className="text-3xl">Como funciona</SectionTitle>
        <ol className="grid gap-4 md:grid-cols-3">
          {STEPS.map((step, index) => (
            <li
              key={step.title}
              className="flex gap-4 rounded-xl border border-border bg-card p-5 md:flex-col"
            >
              <span
                aria-hidden="true"
                className="score text-5xl text-primary md:text-6xl"
              >
                {index + 1}
              </span>
              <div className="flex flex-col gap-1.5">
                <h3 className="font-display text-2xl leading-tight font-bold">
                  {step.title}
                </h3>
                <p className="text-[15px] leading-relaxed text-muted-foreground">
                  {step.text}
                </p>
              </div>
            </li>
          ))}
        </ol>
      </section>

      <footer className="mt-auto flex justify-center px-5 pb-6">
        <Link
          href="/health"
          data-testid="home-health-link"
          className="inline-flex min-h-11 items-center text-sm text-muted-foreground underline-offset-4 hover:underline"
        >
          Status do sistema
        </Link>
      </footer>
    </main>
  );
}
