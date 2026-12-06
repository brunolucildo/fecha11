import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";

/**
 * Testes diretos de `lib/session.ts` (Fatia 3,
 * `.plans/0003-login-session-protected-routes-plan.md`, decisão "front-end").
 * Cobre a deduplicação de `refreshSession()`, o retry automático de
 * `apiFetch()` num 401 e `waitForPendingRefresh()`. `fetch` é mockado com
 * `vi.fn()` controlando cada resposta, na ordem.
 *
 * `session.ts` guarda `accessToken`/`refreshPromise` em variáveis de módulo,
 * então cada teste reimporta o módulo (`vi.resetModules()`) para não vazar
 * estado entre casos.
 */

type SessionModule = typeof import("@/lib/session");

let session: SessionModule;

const REFRESH_PATH = "/api/v1/auth/refresh";

function refreshSuccessBody(accessToken: string) {
  return {
    accessToken,
    accessTokenExpiresAt: "2026-12-06T12:00:00Z",
    user: { id: "user-1", email: "maria@example.com" },
  };
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

function headerOf(call: unknown[], name: string): string | null {
  const init = call[1] as RequestInit | undefined;
  return new Headers(init?.headers).get(name);
}

describe("lib/session", () => {
  beforeEach(async () => {
    vi.resetModules();
    vi.stubGlobal("fetch", vi.fn());
    session = await import("@/lib/session");
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("refreshSession() deduplica chamadas concorrentes: fetch uma vez, mesmo resultado", async () => {
    const pending = deferred<Response>();
    vi.mocked(fetch).mockReturnValueOnce(pending.promise);

    const first = session.refreshSession();
    const second = session.refreshSession();

    expect(fetch).toHaveBeenCalledTimes(1);
    expect(fetch).toHaveBeenCalledWith(REFRESH_PATH, { method: "POST" });

    pending.resolve(
      new Response(JSON.stringify(refreshSuccessBody("token-novo")), {
        status: 200,
      }),
    );

    const [firstResult, secondResult] = await Promise.all([first, second]);

    expect(firstResult).not.toBeNull();
    expect(firstResult?.accessToken).toBe("token-novo");
    expect(secondResult).toBe(firstResult);
    expect(fetch).toHaveBeenCalledTimes(1);
  });

  it("refreshSession() depois de uma renovação concluída dispara uma chamada nova", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(JSON.stringify(refreshSuccessBody("token-1")), {
        status: 200,
      }),
    );
    vi.mocked(fetch).mockResolvedValueOnce(
      new Response(JSON.stringify(refreshSuccessBody("token-2")), {
        status: 200,
      }),
    );

    const first = await session.refreshSession();
    expect(first?.accessToken).toBe("token-1");
    expect(fetch).toHaveBeenCalledTimes(1);

    const second = await session.refreshSession();
    expect(second?.accessToken).toBe("token-2");
    expect(fetch).toHaveBeenCalledTimes(2);
    expect(session.getAccessToken()).toBe("token-2");
  });

  it("refreshSession() com resposta não-ok devolve null e zera o access token", async () => {
    session.setAccessToken("token-antigo");
    vi.mocked(fetch).mockResolvedValueOnce(new Response(null, { status: 401 }));

    const result = await session.refreshSession();

    expect(result).toBeNull();
    expect(session.getAccessToken()).toBeNull();
  });

  it("refreshSession() com fetch rejeitando devolve null e zera o access token", async () => {
    session.setAccessToken("token-antigo");
    vi.mocked(fetch).mockRejectedValueOnce(new TypeError("Failed to fetch"));

    const result = await session.refreshSession();

    expect(result).toBeNull();
    expect(session.getAccessToken()).toBeNull();
  });

  it("apiFetch anexa Authorization: Bearer <token> quando há access token", async () => {
    session.setAccessToken("algum-token");
    vi.mocked(fetch).mockResolvedValueOnce(new Response("ok", { status: 200 }));

    const response = await session.apiFetch("/api/v1/algo");

    expect(response.status).toBe(200);
    expect(fetch).toHaveBeenCalledTimes(1);
    const call = vi.mocked(fetch).mock.calls[0];
    expect(call[0]).toBe("/api/v1/algo");
    expect(headerOf(call, "Authorization")).toBe("Bearer algum-token");
  });

  it("apiFetch sem access token não envia o header Authorization", async () => {
    vi.mocked(fetch).mockResolvedValueOnce(new Response("ok", { status: 200 }));

    await session.apiFetch("/api/v1/algo");

    expect(fetch).toHaveBeenCalledTimes(1);
    const call = vi.mocked(fetch).mock.calls[0];
    expect(headerOf(call, "Authorization")).toBeNull();
  });

  it("apiFetch com 401 dispara refresh e repete a chamada com o token novo", async () => {
    session.setAccessToken("token-expirado");

    vi.mocked(fetch)
      .mockResolvedValueOnce(new Response(null, { status: 401 }))
      .mockResolvedValueOnce(
        new Response(JSON.stringify(refreshSuccessBody("token-novo")), {
          status: 200,
        }),
      )
      .mockResolvedValueOnce(new Response("ok", { status: 200 }));

    const response = await session.apiFetch("/api/v1/algo", { method: "GET" });

    expect(response.status).toBe(200);
    expect(fetch).toHaveBeenCalledTimes(3);

    const calls = vi.mocked(fetch).mock.calls;
    expect(calls[0][0]).toBe("/api/v1/algo");
    expect(headerOf(calls[0], "Authorization")).toBe("Bearer token-expirado");

    expect(calls[1][0]).toBe(REFRESH_PATH);

    expect(calls[2][0]).toBe("/api/v1/algo");
    expect(headerOf(calls[2], "Authorization")).toBe("Bearer token-novo");
    expect(session.getAccessToken()).toBe("token-novo");
  });

  it("apiFetch com 401 e refresh falhando devolve a resposta 401 original", async () => {
    session.setAccessToken("token-expirado");

    vi.mocked(fetch)
      .mockResolvedValueOnce(new Response(null, { status: 401 }))
      .mockResolvedValueOnce(new Response(null, { status: 401 }));

    const response = await session.apiFetch("/api/v1/algo");

    expect(response.status).toBe(401);
    expect(fetch).toHaveBeenCalledTimes(2);
    expect(session.getAccessToken()).toBeNull();
  });

  it("waitForPendingRefresh() sem renovação em voo resolve imediatamente", async () => {
    await expect(session.waitForPendingRefresh()).resolves.toBeUndefined();
    expect(fetch).not.toHaveBeenCalled();
  });

  it("waitForPendingRefresh() espera a renovação em voo terminar", async () => {
    const pending = deferred<Response>();
    vi.mocked(fetch).mockReturnValueOnce(pending.promise);

    void session.refreshSession();

    let settled = false;
    const waiting = session.waitForPendingRefresh().then(() => {
      settled = true;
    });

    await Promise.resolve();
    await Promise.resolve();
    expect(settled).toBe(false);

    pending.resolve(
      new Response(JSON.stringify(refreshSuccessBody("token-novo")), {
        status: 200,
      }),
    );

    await waiting;
    expect(settled).toBe(true);
    expect(session.getAccessToken()).toBe("token-novo");
  });
});
