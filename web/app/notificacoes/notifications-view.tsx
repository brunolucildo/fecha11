"use client";

import { useEffect } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useAuth } from "@/lib/auth-context";
import { useNotificationFeed } from "@/lib/notifications";
import { NotificationFeed } from "@/components/notification-feed";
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
      <main className="flex flex-1 flex-col items-center justify-center bg-background px-6 py-16 text-foreground">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </main>
    );
  }

  return (
    <main className="flex flex-1 flex-col items-center gap-6 bg-background px-6 py-16 text-foreground">
      <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
        Notificações
      </h1>

      <Link
        href="/explorar"
        className="text-sm font-medium text-foreground underline underline-offset-4"
      >
        Explorar partidas
      </Link>

      <PushToggle />

      <div className="w-full max-w-2xl">
        <NotificationFeed feed={feed} />
      </div>
    </main>
  );
}
