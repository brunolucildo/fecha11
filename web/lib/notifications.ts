"use client";

import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type SetStateAction,
} from "react";
import { apiFetch } from "@/lib/session";

/**
 * Notificações in-app (spec 0018, Fatia 4). Contrato do back:
 * `GET /api/v1/me/notifications?page&pageSize`,
 * `GET /api/v1/me/notifications/unread-count`,
 * `POST /api/v1/me/notifications/{id}/read` e
 * `POST /api/v1/me/notifications/read-all`.
 *
 * `useNotificationFeed` é compartilhado entre o popover do sino e a página
 * `/notificacoes`; `useUnreadCount` (polling) só é usado pelo sino.
 */

export type NotificationItem = {
  id: string;
  type: string;
  text: string;
  link: string | null;
  createdAt: string;
  isRead: boolean;
};

type NotificationPage = {
  items: NotificationItem[];
  unreadCount: number;
  page: number;
  pageSize: number;
  hasNextPage: boolean;
};

export type FeedStatus = "loading" | "ready" | "error";

const PAGE_SIZE = 20;
const POLL_INTERVAL_MS = 60_000;
const MAX_AUTH_FAILURES = 2;

const LOAD_ERROR_MESSAGE =
  "Não deu para carregar as notificações. Tente de novo.";
const MARK_READ_ERROR_MESSAGE = "Não deu para marcar como lida. Tente de novo.";
const MARK_ALL_ERROR_MESSAGE =
  "Não deu para marcar todas como lidas. Tente de novo.";

const dateFormatter = new Intl.DateTimeFormat("pt-BR", {
  timeZone: "America/Sao_Paulo",
  day: "2-digit",
  month: "2-digit",
  hour: "2-digit",
  minute: "2-digit",
});

/** Só links relativos internos (começam com `/`, mas não `//`) são seguidos. */
export function isInternalLink(link: string | null): link is string {
  return link !== null && link.startsWith("/") && !link.startsWith("//");
}

export function formatNotificationDate(
  iso: string,
  now: number = Date.now(),
): string {
  const time = new Date(iso).getTime();
  if (Number.isNaN(time)) {
    return "";
  }
  const minutes = Math.floor((now - time) / 60_000);
  if (minutes < 1) {
    return "agora";
  }
  if (minutes < 60) {
    return `há ${minutes} min`;
  }
  const hours = Math.floor(minutes / 60);
  if (hours < 24) {
    return `há ${hours} h`;
  }
  return dateFormatter.format(new Date(time)).replace(",", " às");
}

export function formatUnreadBadge(count: number): string {
  return count > 99 ? "99+" : String(count);
}

function mergeById(
  current: NotificationItem[],
  incoming: NotificationItem[],
): NotificationItem[] {
  const seen = new Set(current.map((item) => item.id));
  return [...current, ...incoming.filter((item) => !seen.has(item.id))];
}

async function fetchPage(page: number): Promise<NotificationPage | null> {
  try {
    const response = await apiFetch(
      `/api/v1/me/notifications?page=${page}&pageSize=${PAGE_SIZE}`,
    );
    if (!response.ok) {
      return null;
    }
    return (await response.json()) as NotificationPage;
  } catch {
    return null;
  }
}

async function postOk(path: string): Promise<boolean> {
  try {
    const response = await apiFetch(path, { method: "POST" });
    return response.ok;
  } catch {
    return false;
  }
}

export type NotificationFeed = {
  items: NotificationItem[];
  unreadCount: number | null;
  status: FeedStatus;
  hasNextPage: boolean;
  loadingMore: boolean;
  actionError: string | null;
  reload: () => Promise<void>;
  loadMore: () => Promise<void>;
  /** Marca como lida; devolve `true` só se o back confirmou. */
  markRead: (item: NotificationItem) => Promise<boolean>;
  markAllRead: () => Promise<void>;
};

export function useNotificationFeed(
  onUnreadCountChange?: (count: SetStateAction<number>) => void,
): NotificationFeed {
  const [items, setItems] = useState<NotificationItem[]>([]);
  const [unreadCount, setUnreadCount] = useState<number | null>(null);
  const [status, setStatus] = useState<FeedStatus>("loading");
  const [page, setPage] = useState(1);
  const [hasNextPage, setHasNextPage] = useState(false);
  const [loadingMore, setLoadingMore] = useState(false);
  const [actionError, setActionError] = useState<string | null>(null);
  const requestId = useRef(0);
  const hasItems = useRef(false);

  const updateUnread = useCallback(
    (count: number) => {
      setUnreadCount(count);
      onUnreadCountChange?.(count);
    },
    [onUnreadCountChange],
  );

  const reload = useCallback(async () => {
    const id = ++requestId.current;
    setLoadingMore(false);
    setActionError(null);
    if (!hasItems.current) {
      setStatus("loading");
    }
    const result = await fetchPage(1);
    if (id !== requestId.current) {
      return;
    }
    if (result === null) {
      setStatus("error");
      return;
    }
    hasItems.current = result.items.length > 0;
    setItems(result.items);
    setPage(1);
    setHasNextPage(result.hasNextPage);
    updateUnread(result.unreadCount);
    setStatus("ready");
  }, [updateUnread]);

  const loadMore = useCallback(async () => {
    const id = requestId.current;
    setLoadingMore(true);
    setActionError(null);
    const result = await fetchPage(page + 1);
    setLoadingMore(false);
    if (id !== requestId.current) {
      return;
    }
    if (result === null) {
      setActionError(LOAD_ERROR_MESSAGE);
      return;
    }
    setItems((current) => mergeById(current, result.items));
    setPage(page + 1);
    setHasNextPage(result.hasNextPage);
    updateUnread(result.unreadCount);
  }, [page, updateUnread]);

  const markRead = useCallback(
    async (item: NotificationItem) => {
      setActionError(null);
      if (!(await postOk(`/api/v1/me/notifications/${item.id}/read`))) {
        setActionError(MARK_READ_ERROR_MESSAGE);
        return false;
      }
      setItems((current) =>
        current.map((entry) =>
          entry.id === item.id ? { ...entry, isRead: true } : entry,
        ),
      );
      if (!item.isRead) {
        // Decremento funcional sobre a contagem atual (o polling pode ter
        // trazido um valor mais novo que o do feed).
        setUnreadCount((current) =>
          current === null ? current : Math.max(0, current - 1),
        );
        onUnreadCountChange?.((current) => Math.max(0, current - 1));
      }
      return true;
    },
    [onUnreadCountChange],
  );

  const markAllRead = useCallback(async () => {
    setActionError(null);
    if (!(await postOk("/api/v1/me/notifications/read-all"))) {
      setActionError(MARK_ALL_ERROR_MESSAGE);
      return;
    }
    setItems((current) => current.map((entry) => ({ ...entry, isRead: true })));
    updateUnread(0);
  }, [updateUnread]);

  return {
    items,
    unreadCount,
    status,
    hasNextPage,
    loadingMore,
    actionError,
    reload,
    loadMore,
    markRead,
    markAllRead,
  };
}

/**
 * Contagem de não lidas com polling: ao montar, a cada 60 s e ao voltar o
 * foco da aba; nunca consulta com a aba oculta; para após falhas 401/403
 * consecutivas (sessão perdida).
 */
export function useUnreadCount(enabled: boolean) {
  const [count, setCount] = useState(0);

  useEffect(() => {
    if (!enabled) {
      return;
    }

    let stopped = false;
    let authFailures = 0;
    let timer: ReturnType<typeof setInterval> | null = null;

    function stop() {
      stopped = true;
      if (timer !== null) {
        clearInterval(timer);
        timer = null;
      }
      document.removeEventListener("visibilitychange", handleVisibility);
    }

    async function refresh() {
      if (stopped || document.hidden) {
        return;
      }
      try {
        const response = await apiFetch(
          "/api/v1/me/notifications/unread-count",
        );
        if (stopped) {
          return;
        }
        if (response.status === 401 || response.status === 403) {
          authFailures += 1;
          if (authFailures >= MAX_AUTH_FAILURES) {
            stop();
          }
          return;
        }
        authFailures = 0;
        if (response.ok) {
          const body = (await response.json()) as { unreadCount: number };
          if (!stopped) {
            setCount(body.unreadCount);
          }
        }
      } catch {
        // Falha de rede: mantém a contagem anterior e tenta no próximo ciclo.
      }
    }

    function handleVisibility() {
      if (!document.hidden) {
        void refresh();
      }
    }

    void refresh();
    timer = setInterval(() => void refresh(), POLL_INTERVAL_MS);
    document.addEventListener("visibilitychange", handleVisibility);

    return () => stop();
  }, [enabled]);

  return { count, setCount };
}
