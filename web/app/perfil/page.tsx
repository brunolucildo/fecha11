"use client";

import { useEffect, useRef, useState } from "react";
import { useRouter } from "next/navigation";
import { useAuth } from "@/lib/auth-context";
import { logoutAndGoHome } from "@/lib/logout-redirect";
import { useMeProfile } from "@/lib/use-me-profile";
import { LogOut } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Badges } from "@/components/badges";
import { PlayerStatistics } from "@/components/player-statistics";
import { ProfileMenu } from "@/components/profile-menu";
import { ReceivedReviews } from "@/components/received-reviews";
import { PageShell } from "@/components/ui/page";
import { initialsOf } from "@/components/ui/slot-dot";
import { UserAvatar } from "@/components/ui/user-avatar";

/**
 * Página "Perfil" (Fatia 3, `.plans/0005-user-profile-preferences-plan.md`,
 * R1/R2/R3/R4). Mantém a proteção de rota, o cartão de e-mail/ID, o link
 * "Trocar senha" e o botão "Sair" já existentes desde a Fatia 3 da spec 0003
 * (`web/e2e/password-recovery.spec.ts` depende de `perfil-email`,
 * `trocar-senha-link` e `logout-button` continuarem funcionando exatamente
 * como hoje).
 *
 * "Dados pessoais", "Preferências esportivas" e "Foto de perfil" vivem em
 * `/perfil/dados`, `/perfil/preferencias` e `/perfil/foto` (spec 0037); esta
 * página mostra o cabeçalho (lido por `useMeProfile`), o `ProfileMenu`,
 * estatísticas, emblemas e avaliações, o botão Sair e os detalhes da conta.
 */

export default function PerfilPage() {
  const router = useRouter();
  const auth = useAuth();

  // Marca um logout explícito (clique no botão) para que o efeito abaixo não
  // o confunda com o caso de a renovação silenciosa falhar (cookie presente
  // mas inválido/expirado) — só este último deve preservar
  // `?redirect=/perfil`; um logout explícito vai para a home (`/`).
  const isLoggingOutRef = useRef(false);
  const [loggingOut, setLoggingOut] = useState(false);

  const { state: profileFetch } = useMeProfile();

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
          <h1 className="headline line-clamp-2 break-words text-[32px] md:text-5xl">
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

      <ProfileMenu />

      <div className="grid min-w-0 gap-10 md:grid-cols-2 md:items-start">
        <div className="flex min-w-0 flex-col gap-10">
          {auth.user && <PlayerStatistics userId={auth.user.id} />}

          {auth.user && <Badges />}
        </div>

        <ReceivedReviews />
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
