"use client";

import { useEffect } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useAuth } from "@/lib/auth-context";
import { useNotificationFeed } from "@/lib/notifications";
import { NotificationFeed } from "@/components/notification-feed";
import { PageShell, PageTitle } from "@/components/ui/page";
import { PushToggle } from "@/components/push-toggle";

/**
 * Página `/notificacoes` (spec 0018, Fatia 4): o mesmo feed do sino em tela
 * cheia. Protegida como as demais rotas autenticadas: anônimo vai para
 * `/login?redirect=%2Fnotificacoes`.
 */
export function NotificationsView() {
  const router = useRouter();
  const auth = useAuth();
  const feed = useNotificationFeed();
  const authenticated = auth.status === "authenticated";
  const { reload } = feed;

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace("/login?redirect=%2Fnotificacoes");
    }
  }, [auth.status, router]);

  useEffect(() => {
    if (authenticated) {
      void reload();
    }
  }, [authenticated, reload]);

  if (!authenticated) {
    return (
      <PageShell className="items-center justify-center">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </PageShell>
    );
  }

  return (
    <PageShell>
      <PageTitle
        title="Notificações"
        actions={
          <Link
            href="/explorar"
            className="inline-flex min-h-11 items-center text-sm font-semibold text-primary underline-offset-4 hover:underline"
          >
            Explorar partidas
          </Link>
        }
      />

      <PushToggle />

      <NotificationFeed feed={feed} />
    </PageShell>
  );
}
