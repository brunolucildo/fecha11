"use client";

import { useEffect, type ReactNode } from "react";
import { useRouter } from "next/navigation";
import { ChevronLeft } from "lucide-react";
import { useAuth } from "@/lib/auth-context";
import { AuthLinkButton } from "@/components/auth-kit";
import { PageShell } from "@/components/ui/page";

/**
 * Casca das subtelas do perfil (`/perfil/dados`, …): Voltar para `/perfil`,
 * `<h1>` com o nome da seção e proteção de rota no cliente (segunda camada,
 * depois de `proxy.ts`). Os filhos só são montados com a sessão autenticada.
 * `titleId` é o id do `<h1>`, para quem precisar nomear uma região por
 * `aria-labelledby`.
 */
export function ProfileSubpage({
  title,
  route,
  titleId = "perfil-subpage-title",
  children,
}: {
  title: string;
  route: string;
  titleId?: string;
  children: ReactNode;
}) {
  const router = useRouter();
  const auth = useAuth();

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace(`/login?redirect=${route}`);
    }
  }, [auth.status, route, router]);

  if (auth.status !== "authenticated") {
    return (
      <PageShell width="default">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </PageShell>
    );
  }

  return (
    <PageShell width="default">
      <AuthLinkButton
        href="/perfil"
        data-testid="perfil-voltar-link"
        className="self-start"
      >
        <ChevronLeft aria-hidden="true" className="size-4" />
        Voltar para o perfil
      </AuthLinkButton>

      <h1 id={titleId} className="headline text-[38px] md:text-5xl">
        {title}
      </h1>

      {children}
    </PageShell>
  );
}
