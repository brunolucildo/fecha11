"use client";

import { useState } from "react";
import Link from "next/link";
import { Bell } from "lucide-react";
import { Popover } from "radix-ui";
import { useAuth } from "@/lib/auth-context";
import {
  formatUnreadBadge,
  useNotificationFeed,
  useUnreadCount,
} from "@/lib/notifications";
import { NotificationFeed } from "@/components/notification-feed";

/**
 * Sino de notificações (spec 0018, Fatia 4). Só renderiza para usuário
 * autenticado. `variant="cover"` é o estilo sobre a capa de `/matches/[id]`
 * (mesmo botão redondo de "Compartilhar").
 */
export function NotificationBell({
  variant = "default",
}: {
  variant?: "default" | "cover";
}) {
  const auth = useAuth();
  const authenticated = auth.status === "authenticated";
  const { count, setCount } = useUnreadCount(authenticated);
  const feed = useNotificationFeed(setCount);
  const [open, setOpen] = useState(false);

  if (!authenticated) {
    return null;
  }

  const label =
    count > 0
      ? `Notificações, ${count} ${count === 1 ? "não lida" : "não lidas"}`
      : "Notificações";
  const { reload } = feed;

  function handleOpenChange(next: boolean) {
    setOpen(next);
    if (next) {
      void reload();
    }
  }

  return (
    <Popover.Root open={open} onOpenChange={handleOpenChange}>
      <Popover.Trigger asChild>
        <button
          type="button"
          aria-label={label}
          data-testid="notification-bell"
          className={`relative flex size-11 items-center justify-center rounded-full outline-none transition-colors focus-visible:ring-3 focus-visible:ring-brand-lime/60 ${
            variant === "cover"
              ? "bg-brand-band text-white shadow-lift"
              : "border border-white/15 text-brand-on-band hover:bg-white/10"
          }`}
        >
          <Bell aria-hidden="true" className="size-5" />
          {count > 0 && (
            <span
              aria-hidden="true"
              data-testid="notification-bell-count"
              className="score absolute -right-1 -top-1 flex min-w-5 items-center justify-center rounded-full bg-brand-lime px-1 text-xs leading-5 text-brand-on-lime"
            >
              {formatUnreadBadge(count)}
            </span>
          )}
        </button>
      </Popover.Trigger>
      <Popover.Portal>
        <Popover.Content
          align="end"
          sideOffset={8}
          aria-label="Notificações"
          data-testid="notification-popover"
          className="z-50 max-h-[min(32rem,var(--radix-popover-content-available-height))] w-[min(24rem,calc(100vw-2rem))] overflow-y-auto rounded-2xl border border-border bg-popover p-4 text-popover-foreground shadow-lift outline-none"
        >
          <NotificationFeed feed={feed} onNavigate={() => setOpen(false)} />
          <div className="mt-3 flex justify-center border-t border-border pt-3">
            <Link
              href="/notificacoes"
              onClick={() => setOpen(false)}
              data-testid="notification-see-all"
              className="text-sm font-medium text-foreground underline underline-offset-4"
            >
              Ver todas
            </Link>
          </div>
        </Popover.Content>
      </Popover.Portal>
    </Popover.Root>
  );
}
