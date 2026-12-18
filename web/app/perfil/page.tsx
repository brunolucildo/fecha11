"use client";

import * as React from "react";
import { useEffect, useRef, useState } from "react";
import { useRouter } from "next/navigation";
import Link from "next/link";
import { useAuth } from "@/lib/auth-context";
import { logoutAndGoHome } from "@/lib/logout-redirect";
import { fetchSubscription } from "@/lib/subscription";
import { useMeProfile } from "@/lib/use-me-profile";
import {
  ChevronRight,
  CalendarDays,
  Crown,
  KeyRound,
  LogOut,
  MessageCircle,
  PlusCircle,
  Search,
  SlidersHorizontal,
  UserRound,
  Users,
  type LucideIcon,
} from "lucide-react";
import { Button } from "@/components/ui/button";
import { Badges } from "@/components/badges";
import { PlayerStatistics } from "@/components/player-statistics";
import { ReceivedReviews } from "@/components/received-reviews";
import { PageShell } from "@/components/ui/page";
import { initialsOf } from "@/components/ui/slot-dot";
import { UserAvatar } from "@/components/ui/user-avatar";
import { ProfilePhotoSection } from "@/components/profile-photo-section";

/**
 * Página "Perfil" (Fatia 3, `.plans/0005-user-profile-preferences-plan.md`,
 * R1/R2/R3/R4). Mantém a proteção de rota, o cartão de e-mail/ID, o link
 * "Trocar senha" e o botão "Sair" já existentes desde a Fatia 3 da spec 0003
 * (`web/e2e/password-recovery.spec.ts` depende de `perfil-email`,
 * `trocar-senha-link` e `logout-button` continuarem funcionando exatamente
 * como hoje).
 *
 * "Dados pessoais" e "Preferências esportivas" foram movidos para
 * `/perfil/dados` e `/perfil/preferencias` (spec 0037, fatias 1 e 2); o
 * cabeçalho lê o perfil pelo hook compartilhado `useMeProfile`.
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
    <Shortcut href="/assinatura" icon={Crown} testId="assinatura-link">
      Assinatura de organizador
    </Shortcut>
  );
}

export default function PerfilPage() {
  const router = useRouter();
  const auth = useAuth();

  // Marca um logout explícito (clique no botão) para que o efeito abaixo não
  // o confunda com o caso de a renovação silenciosa falhar (cookie presente
  // mas inválido/expirado) — só este último deve preservar
  // `?redirect=/perfil`; um logout explícito vai para a home (`/`).
  const isLoggingOutRef = useRef(false);
  const [loggingOut, setLoggingOut] = useState(false);

  const { state: profileFetch, setProfile } = useMeProfile();

  useEffect(() => {
    if (auth.status === "anonymous" && !isLoggingOutRef.current) {
      router.replace("/login?redirect=/perfil");
    }
  }, [auth.status, router]);

  async function handleLogout() {
    isLoggingOutRef.current = true;
    setLoggingOut(true);
    try {
      await logoutAndGoHome(auth.logout);
    } finally {
      setLoggingOut(false);
    }
  }

  if (auth.status !== "authenticated") {
    return (
      <PageShell width="wide" className="max-w-4xl">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </PageShell>
    );
  }

  const loadedProfile =
    profileFetch.kind === "loaded" ? profileFetch.data : null;
  const headerName =
    loadedProfile?.fullName ?? auth.user?.email?.split("@")[0] ?? "";

  return (
    <PageShell width="wide" className="max-w-4xl gap-8">
      <header
        data-testid="perfil-card"
        className="flex items-center gap-4 md:gap-5"
      >
        <UserAvatar
          photoUrl={loadedProfile?.photoUrl}
          name={headerName}
          className="size-20 md:size-24"
          data-testid="perfil-header-avatar"
          fallback={
            <span
              aria-hidden="true"
              className="score flex size-20 shrink-0 items-center justify-center rounded-full bg-primary text-[32px] text-primary-foreground md:size-24 md:text-[38px]"
            >
              {initialsOf(headerName)}
            </span>
          }
        />

        <div className="flex min-w-0 flex-col gap-1">
          <h1 className="headline truncate text-[32px] md:text-5xl">
            {loadedProfile?.fullName ?? "Perfil"}
          </h1>
          {loadedProfile && (
            <p className="text-[15px] text-muted-foreground">
              Nome de exibição:{" "}
              <span
                data-testid="perfil-display-name"
                className="font-semibold text-foreground"
              >
                {loadedProfile.displayName}
              </span>
            </p>
          )}
          <p
            data-testid="perfil-email"
            className="truncate text-[15px] text-muted-foreground"
          >
            {auth.user?.email}
          </p>
        </div>
      </header>

      <nav aria-label="Atalhos da conta">
        <ul className="grid gap-3 sm:grid-cols-2">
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
          <li className="empty:hidden">
            <SubscriptionShortcut />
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
        </ul>
      </nav>

      <div className="grid gap-10 md:grid-cols-2 md:items-start md:gap-8">
        <div className="flex min-w-0 flex-col gap-10">
          {loadedProfile && (
            <ProfilePhotoSection
              name={headerName}
              photoUrl={loadedProfile.photoUrl}
              onChange={(photoUrl) =>
                setProfile((previous) => ({ ...previous, photoUrl }))
              }
            />
          )}
        </div>

        <div className="flex min-w-0 flex-col gap-10">
          {auth.user && <PlayerStatistics userId={auth.user.id} />}

          {auth.user && <Badges />}

          <ReceivedReviews />
        </div>
      </div>

      <div className="flex flex-col gap-4 border-t border-border pt-6">
        <Button
          type="button"
          variant="destructive"
          size="lg"
          onClick={handleLogout}
          disabled={loggingOut}
          data-testid="logout-button"
          className="w-full md:w-auto md:self-start"
        >
          <LogOut aria-hidden="true" />
          Sair
        </Button>

        <details className="text-xs text-muted-foreground">
          <summary className="inline-flex min-h-11 cursor-pointer items-center">
            Detalhes da conta
          </summary>
          <p className="break-all">
            ID da conta:{" "}
            <span data-testid="perfil-id" className="font-mono">
              {auth.user?.id}
            </span>
          </p>
        </details>
      </div>
    </PageShell>
  );
}
