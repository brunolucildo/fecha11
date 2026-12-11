"use client";

import { useRouter } from "next/navigation";
import { Button } from "@/components/ui/button";
import {
  formatNotificationDate,
  isInternalLink,
  type NotificationFeed as Feed,
  type NotificationItem,
} from "@/lib/notifications";

/**
 * Feed de notificações (spec 0018, Fatia 4), compartilhado entre o popover do
 * sino e a página `/notificacoes`. Clicar num item marca como lido e, só se o
 * back confirmar, navega para o link relativo; se falhar, mostra o erro e
 * mantém o item não lido, sem navegar.
 */
export function NotificationFeed({
  feed,
  onNavigate,
}: {
  feed: Feed;
  onNavigate?: () => void;
}) {
  const router = useRouter();

  async function handleItemClick(item: NotificationItem) {
    const ok = await feed.markRead(item);
    if (ok && isInternalLink(item.link)) {
      onNavigate?.();
      router.push(item.link);
    }
  }

  const hasUnread = (feed.unreadCount ?? 0) > 0;

  return (
    <div className="flex flex-col gap-3">
      <div className="flex justify-end">
        <Button
          type="button"
          variant="ghost"
          size="sm"
          disabled={!hasUnread}
          onClick={() => void feed.markAllRead()}
          data-testid="notification-read-all"
        >
          Marcar todas como lidas
        </Button>
      </div>

      {feed.actionError !== null && (
        <p
          role="alert"
          data-testid="notification-action-error"
          className="text-sm text-destructive"
        >
          {feed.actionError}
        </p>
      )}

      {feed.status === "loading" && (
        <ul
          aria-busy="true"
          aria-label="Carregando notificações"
          data-testid="notification-loading"
          className="flex flex-col gap-2"
        >
          {[0, 1, 2].map((index) => (
            <li
              key={index}
              className="h-14 animate-pulse rounded-lg bg-muted"
            />
          ))}
        </ul>
      )}

      {feed.status === "error" && (
        <div
          role="alert"
          data-testid="notification-error"
          className="flex flex-col items-start gap-2"
        >
          <p className="text-sm text-destructive">
            Não deu para carregar as notificações.
          </p>
          <Button
            type="button"
            variant="outline"
            size="sm"
            onClick={() => void feed.reload()}
            data-testid="notification-retry"
          >
            Tentar de novo
          </Button>
        </div>
      )}

      {feed.status === "ready" && feed.items.length === 0 && (
        <p
          data-testid="notification-empty"
          className="py-6 text-center text-sm text-muted-foreground"
        >
          Nenhuma notificação ainda.
        </p>
      )}

      {feed.status !== "error" && feed.items.length > 0 && (
        <ul className="flex flex-col gap-2">
          {feed.items.map((item) => (
            <li key={item.id}>
              <button
                type="button"
                onClick={() => void handleItemClick(item)}
                data-testid={`notification-item-${item.id}`}
                data-read={item.isRead}
                className={`flex w-full items-start gap-3 rounded-lg border border-border p-3 text-left text-sm outline-none transition-colors hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50 ${
                  item.isRead ? "bg-card" : "bg-muted"
                }`}
              >
                <span
                  aria-hidden="true"
                  className={`mt-1.5 size-2 shrink-0 rounded-full ${
                    item.isRead ? "bg-transparent" : "bg-primary"
                  }`}
                />
                <span className="flex min-w-0 flex-1 flex-col gap-1">
                  {!item.isRead && <span className="sr-only">não lida</span>}
                  <span
                    className={
                      item.isRead
                        ? "text-foreground"
                        : "font-semibold text-foreground"
                    }
                  >
                    {item.text}
                  </span>
                  <time
                    dateTime={item.createdAt}
                    className="text-xs text-muted-foreground"
                  >
                    {formatNotificationDate(item.createdAt)}
                  </time>
                </span>
              </button>
            </li>
          ))}
        </ul>
      )}

      {feed.status === "ready" && feed.hasNextPage && (
        <Button
          type="button"
          variant="outline"
          disabled={feed.loadingMore}
          onClick={() => void feed.loadMore()}
          data-testid="notification-load-more"
        >
          {feed.loadingMore ? "Carregando…" : "Carregar mais"}
        </Button>
      )}
    </div>
  );
}
