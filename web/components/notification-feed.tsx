"use client";

import { useRouter } from "next/navigation";
import { AlertCircle, Bell } from "lucide-react";
import { Button } from "@/components/ui/button";
import { EmptyState } from "@/components/ui/empty-state";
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
          className="flex items-center gap-2 rounded-xl bg-danger-bg px-4 py-3 text-sm font-medium text-danger"
        >
          <AlertCircle aria-hidden="true" className="size-4 shrink-0" />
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
              className="h-[72px] animate-pulse rounded-xl bg-muted"
            />
          ))}
        </ul>
      )}

      {feed.status === "error" && (
        <div
          role="alert"
          data-testid="notification-error"
          className="flex flex-col items-start gap-3 rounded-xl bg-danger-bg px-5 py-4"
        >
          <p className="flex items-center gap-2 text-sm font-medium text-danger">
            <AlertCircle aria-hidden="true" className="size-4 shrink-0" />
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
        <EmptyState title="Tudo quieto por aqui">
          <p data-testid="notification-empty">Nenhuma notificação ainda.</p>
          <p>Quando alguém responder seu pedido de vaga, você vê aqui.</p>
        </EmptyState>
      )}

      {feed.status !== "error" && feed.items.length > 0 && (
        <ul className="flex flex-col overflow-hidden rounded-xl border border-border bg-card">
          {feed.items.map((item) => (
            <li
              key={item.id}
              className="border-b border-border last:border-b-0"
            >
              <button
                type="button"
                onClick={() => void handleItemClick(item)}
                data-testid={`notification-item-${item.id}`}
                data-read={item.isRead}
                className={`flex min-h-[72px] w-full items-start gap-3 p-4 text-left text-[15px] outline-none transition-colors hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50 focus-visible:ring-inset ${
                  item.isRead ? "bg-card" : "bg-primary/5"
                }`}
              >
                <span
                  aria-hidden="true"
                  className={`inline-flex size-10 shrink-0 items-center justify-center rounded-full ${
                    item.isRead
                      ? "bg-muted text-muted-foreground"
                      : "bg-primary/15 text-primary"
                  }`}
                >
                  <Bell className="size-[18px]" />
                </span>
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
                {!item.isRead && (
                  <span
                    aria-hidden="true"
                    className="mt-2 size-2.5 shrink-0 rounded-full bg-primary"
                  />
                )}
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
