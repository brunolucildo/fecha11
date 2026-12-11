/**
 * Sino de notificações (spec 0018) faz `GET /api/v1/me/notifications/unread-count`
 * ao montar, quando o usuário está autenticado. Nas telas que o exibem, essa
 * chamada não é da tela: estes helpers a respondem com `{ unreadCount: 0 }` e
 * permitem separá-la das asserções de contagem/ordem das demais chamadas.
 */
export const UNREAD_COUNT_PATH = "/api/v1/me/notifications/unread-count";

export function isUnreadCountCall(input: unknown): boolean {
  return String(input) === UNREAD_COUNT_PATH;
}

export function unreadCountResponse(unreadCount = 0): Response {
  return new Response(JSON.stringify({ unreadCount }), {
    status: 200,
    headers: { "Content-Type": "application/json" },
  });
}

/**
 * Para mocks de `apiFetch` (módulo `@/lib/session`): responde a chamada do sino
 * sem consumir os `mockResolvedValueOnce` da tela, e delega as demais ao mock.
 */
export function routeApiFetch(
  mock: (...args: unknown[]) => unknown,
  args: unknown[],
): unknown {
  if (isUnreadCountCall(args[0])) {
    return Promise.resolve(unreadCountResponse());
  }
  return mock(...args);
}
