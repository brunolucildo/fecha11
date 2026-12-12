import { routeApiFetch } from "./notification-bell";

/**
 * A tela de criar partida carrega `GET /api/v1/groups` ao montar (spec 0025).
 * Este helper responde essa chamada (por padrão, sem grupos) sem consumir os
 * `mockResolvedValueOnce` da tela, além de responder a do sino.
 */
export function routeApiFetchWithGroups(
  mock: (...args: unknown[]) => unknown,
  args: unknown[],
  groups: unknown[] = [],
): unknown {
  if (String(args[0]) === "/api/v1/groups") {
    return Promise.resolve(
      new Response(JSON.stringify({ items: groups }), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      }),
    );
  }
  return routeApiFetch(mock, args);
}
