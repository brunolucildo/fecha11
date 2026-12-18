"use client";

import * as React from "react";
import { useEffect, useState } from "react";
import Link from "next/link";
import {
  ChevronRight,
  CalendarDays,
  Camera,
  Crown,
  KeyRound,
  MessageCircle,
  PlusCircle,
  Search,
  SlidersHorizontal,
  UserRound,
  Users,
  type LucideIcon,
} from "lucide-react";
import { fetchSubscription } from "@/lib/subscription";
import { SectionTitle } from "@/components/ui/page";

/**
 * Menu do perfil (spec 0037, R1/R2/R3/R6/R10): um único `<nav>` com dois
 * blocos — "Minha conta" (foto, dados, preferências, senha, assinatura) e
 * "Atalhos" (partidas, grupos, mensagens, explorar). Não depende de nenhuma
 * leitura para aparecer; só a assinatura espera a consulta de cobrança.
 */

/** Atalho da conta: linha de toque grande com ícone, texto e chevron. */
function Shortcut({
  href,
  icon: Icon,
  testId,
  children,
}: {
  href: string;
  icon: LucideIcon;
  testId: string;
  children: React.ReactNode;
}) {
  return (
    <Link
      href={href}
      data-testid={testId}
      className="flex min-h-14 items-center gap-3 rounded-xl border border-border bg-card px-4 py-2 text-[15px] font-semibold outline-none transition-[background-color,border-color] duration-150 hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50"
    >
      <span
        aria-hidden="true"
        className="flex size-9 shrink-0 items-center justify-center rounded-full bg-muted text-primary"
      >
        <Icon className="size-[18px]" />
      </span>
      <span className="min-w-0 flex-1">{children}</span>
      <ChevronRight
        aria-hidden="true"
        className="size-5 shrink-0 text-muted-foreground"
      />
    </Link>
  );
}

/** Atalho "Assinatura de organizador": só aparece com a cobrança ligada (spec 0029). */
function SubscriptionShortcut() {
  const [enabled, setEnabled] = useState(false);

  useEffect(() => {
    let active = true;
    void (async () => {
      const result = await fetchSubscription();
      if (active && result.kind === "ok") {
        setEnabled(result.value.enabled);
      }
    })();
    return () => {
      active = false;
    };
  }, []);

  if (!enabled) {
    return null;
  }

  return (
    <li>
      <Shortcut href="/assinatura" icon={Crown} testId="assinatura-link">
        Assinatura de organizador
      </Shortcut>
    </li>
  );
}

export function ProfileMenu() {
  return (
    <nav aria-label="Menu do perfil" className="flex flex-col gap-8">
      <div data-testid="perfil-menu-conta" className="flex flex-col gap-3">
        <SectionTitle>Minha conta</SectionTitle>
        <ul className="grid gap-3 sm:grid-cols-2">
          <li>
            <Shortcut
              href="/perfil/foto"
              icon={Camera}
              testId="perfil-foto-link"
            >
              Foto de perfil
            </Shortcut>
          </li>
          <li>
            <Shortcut
              href="/perfil/dados"
              icon={UserRound}
              testId="perfil-dados-link"
            >
              Dados pessoais
            </Shortcut>
          </li>
          <li>
            <Shortcut
              href="/perfil/preferencias"
              icon={SlidersHorizontal}
              testId="perfil-preferencias-link"
            >
              Preferências esportivas
            </Shortcut>
          </li>
          <li>
            <Shortcut
              href="/perfil/senha"
              icon={KeyRound}
              testId="trocar-senha-link"
            >
              Trocar senha
            </Shortcut>
          </li>
          <SubscriptionShortcut />
        </ul>
      </div>

      <div data-testid="perfil-menu-atalhos" className="flex flex-col gap-3">
        <SectionTitle>Atalhos</SectionTitle>
        <ul className="grid gap-3 sm:grid-cols-2">
          <li>
            <Shortcut
              href="/minhas-partidas"
              icon={CalendarDays}
              testId="minhas-partidas-link"
            >
              Minhas partidas
            </Shortcut>
          </li>
          <li>
            <Shortcut
              href="/partidas/criar"
              icon={PlusCircle}
              testId="criar-partida-link"
            >
              Criar partida
            </Shortcut>
          </li>
          <li>
            <Shortcut href="/grupos" icon={Users} testId="grupos-link">
              Meus grupos
            </Shortcut>
          </li>
          <li>
            <Shortcut
              href="/mensagens"
              icon={MessageCircle}
              testId="mensagens-link"
            >
              Mensagens
            </Shortcut>
          </li>
          <li>
            <Shortcut href="/explorar" icon={Search} testId="explorar-link">
              Explorar partidas
            </Shortcut>
          </li>
        </ul>
      </div>
    </nav>
  );
}
