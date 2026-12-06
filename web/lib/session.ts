/**
 * Estado de sessão compartilhado (Fatia 3,
 * `.plans/0003-login-session-protected-routes-plan.md`, ADR 0009 item 6).
 * Módulo puro (sem React) para que `AuthProvider` (`lib/auth-context.tsx`) e
 * qualquer chamador fora de componentes compartilhem o mesmo estado.
 *
 * Decisão de implementação (ver relatório final): o access token vive só
 * numa variável de módulo — **nunca** em `localStorage`/`sessionStorage`, e
 * nunca num cookie legível por JavaScript. A renovação concorrente (mount do
 * `AuthProvider` + retry automático de `apiFetch` num 401) é deduplicada por
 * uma única promise em voo (`refreshPromise`), relevante mesmo dentro da
 * mesma aba (o `StrictMode` do React 19 invoca efeitos duas vezes). Isso não
 * substitui o cache de graça do back (que resolve a corrida entre
 * abas/dispositivos diferentes, ADR 0009 item 5) — só evita duas chamadas de
 * `refresh` partindo do mesmo mount/retry.
 *
 * `login`/`refresh`/`logout`/`me` são chamados por caminho **relativo**
 * (`/api/v1/auth/...`), encaminhado pelo rewrite do `next.config.ts` — nunca
 * via `getApiUrl()`/`NEXT_PUBLIC_API_URL` (isso é só para
 * `register`/`confirm-email`/`resend-verification`, que não mudam nesta
 * fatia).
 */

export type SessionUser = {
  id: string;
  email: string;
};

export type RefreshSuccess = {
  accessToken: string;
  accessTokenExpiresAt: string;
  user: SessionUser;
};

let accessToken: string | null = null;

// Promise em voo da renovação atual, compartilhada entre o mount do
// `AuthProvider` e o retry automático de `apiFetch` num 401 — garante que
// nunca há duas chamadas de `/api/v1/auth/refresh` concorrentes partindo da
// mesma aba.
let refreshPromise: Promise<RefreshSuccess | null> | null = null;

export function getAccessToken(): string | null {
  return accessToken;
}

export function setAccessToken(token: string | null): void {
  accessToken = token;
}

async function performRefresh(): Promise<RefreshSuccess | null> {
  try {
    const response = await fetch("/api/v1/auth/refresh", { method: "POST" });

    if (!response.ok) {
      accessToken = null;
      return null;
    }

    const body = (await response.json()) as RefreshSuccess;
    accessToken = body.accessToken;
    return body;
  } catch {
    accessToken = null;
    return null;
  }
}

/**
 * Renova a sessão via `POST /api/v1/auth/refresh` (caminho relativo, sem
 * corpo). Deduplica chamadas concorrentes: se já houver uma renovação em
 * voo, devolve a mesma promise em vez de disparar uma nova.
 */
export function refreshSession(): Promise<RefreshSuccess | null> {
  if (!refreshPromise) {
    refreshPromise = performRefresh().finally(() => {
      refreshPromise = null;
    });
  }

  return refreshPromise;
}

/**
 * Aguarda uma renovação em voo, se houver uma, sem se importar com o
 * resultado. Usada pelo `logout()` do `AuthProvider` para nunca correr na
 * frente de um `refreshSession()` disparado pelo mount (ou por um
 * `apiFetch` concorrente) — sem isso, essa renovação poderia terminar
 * *depois* do logout e regravar o cookie/token como se a sessão ainda
 * existisse.
 */
export async function waitForPendingRefresh(): Promise<void> {
  if (refreshPromise) {
    await refreshPromise;
  }
}

function fetchWithCurrentToken(
  path: string,
  options: RequestInit,
): Promise<Response> {
  const headers = new Headers(options.headers);

  if (accessToken) {
    headers.set("Authorization", `Bearer ${accessToken}`);
  }

  return fetch(path, { ...options, headers });
}

/**
 * `fetch` autenticado por caminho relativo: anexa `Authorization: Bearer
 * <access token atual>` quando houver um. Numa resposta `401`, dispara a
 * renovação compartilhada (reaproveitando a promise em voo se já houver uma)
 * e tenta a chamada original mais uma vez com o token novo. Se a renovação
 * também falhar, propaga a resposta `401` original — quem chamar decide o
 * que fazer (ex. redirecionar para `/login`).
 */
export async function apiFetch(
  path: string,
  options: RequestInit = {},
): Promise<Response> {
  const response = await fetchWithCurrentToken(path, options);

  if (response.status !== 401) {
    return response;
  }

  const refreshed = await refreshSession();

  if (!refreshed) {
    return response;
  }

  return fetchWithCurrentToken(path, options);
}
