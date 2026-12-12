import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  disablePush,
  enablePush,
  getPushState,
  syncPushSubscription,
  unsubscribePushOnLogout,
  urlBase64ToUint8Array,
} from "@/lib/push";

/**
 * Spec 0020 (A9/A10): fluxo de assinatura no navegador. `navigator`,
 * `PushManager`, `Notification` e `apiFetch` mockados.
 */

const apiFetchMock = vi.fn();
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetchMock(...args),
}));

// 65 bytes começando com 0x04, em base64url.
const PUBLIC_KEY =
  "BHb6ESLXpwWa0mEXS_GdLVL-AzetLQ9VVlvqhEKbSnrClX1tFBBtalJFpHCGTqhhJkucc0_bsr9jtJUzhs982pE";
const ENDPOINT = "https://fcm.googleapis.com/fcm/send/abc";

function json(status: number, body?: unknown): Response {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

type FakeSub = {
  endpoint: string;
  options: { applicationServerKey: ArrayBuffer | null };
  toJSON: () => unknown;
  unsubscribe: ReturnType<typeof vi.fn>;
};

function fakeSub(key: Uint8Array | null): FakeSub {
  return {
    endpoint: ENDPOINT,
    options: {
      applicationServerKey: key ? (key.buffer.slice(0) as ArrayBuffer) : null,
    },
    toJSON: () => ({ endpoint: ENDPOINT, keys: { p256dh: "pk", auth: "au" } }),
    unsubscribe: vi.fn().mockResolvedValue(true),
  };
}

let current: FakeSub | null;
let subscribeMock: ReturnType<typeof vi.fn>;
let registerMock: ReturnType<typeof vi.fn>;
let permission: NotificationPermission;
let requestPermission: ReturnType<typeof vi.fn>;

beforeEach(() => {
  apiFetchMock.mockReset();
  current = null;
  permission = "default";
  requestPermission = vi.fn(async () => {
    permission = "granted";
    return permission;
  });
  subscribeMock = vi.fn(async () => {
    current = fakeSub(urlBase64ToUint8Array(PUBLIC_KEY));
    return current;
  });
  registerMock = vi.fn().mockResolvedValue({});
  const registration = {
    pushManager: {
      getSubscription: async () => current,
      subscribe: subscribeMock,
    },
  };
  Object.defineProperty(globalThis.navigator, "serviceWorker", {
    configurable: true,
    value: {
      register: registerMock,
      ready: Promise.resolve(registration),
      getRegistration: async () => registration,
    },
  });
  vi.stubGlobal("PushManager", class {});
  vi.stubGlobal("Notification", {
    get permission() {
      return permission;
    },
    requestPermission,
  });
});

afterEach(() => {
  vi.unstubAllGlobals();
  Reflect.deleteProperty(globalThis.navigator, "serviceWorker");
});

describe("urlBase64ToUint8Array", () => {
  it("decodifica a chave VAPID em 65 bytes com prefixo 0x04", () => {
    const bytes = urlBase64ToUint8Array(PUBLIC_KEY);
    expect(bytes).toHaveLength(65);
    expect(bytes[0]).toBe(4);
  });
});

describe("getPushState", () => {
  it("unsupported sem serviceWorker", async () => {
    Reflect.deleteProperty(globalThis.navigator, "serviceWorker");
    expect(await getPushState()).toBe("unsupported");
  });

  it("denied, disabled e enabled", async () => {
    permission = "denied";
    expect(await getPushState()).toBe("denied");
    permission = "default";
    expect(await getPushState()).toBe("disabled");
    permission = "granted";
    expect(await getPushState()).toBe("disabled");
    current = fakeSub(urlBase64ToUint8Array(PUBLIC_KEY));
    expect(await getPushState()).toBe("enabled");
  });
});

describe("enablePush", () => {
  it("registra o worker com scope / e updateViaCache none, assina e faz PUT", async () => {
    apiFetchMock
      .mockResolvedValueOnce(json(200, { publicKey: PUBLIC_KEY }))
      .mockResolvedValueOnce(json(204));

    expect(await enablePush()).toBe("enabled");

    expect(registerMock).toHaveBeenCalledWith("/sw.js", {
      scope: "/",
      updateViaCache: "none",
    });
    expect(subscribeMock).toHaveBeenCalledWith(
      expect.objectContaining({ userVisibleOnly: true }),
    );
    const [path, init] = apiFetchMock.mock.calls[1];
    expect(path).toBe("/api/v1/me/push/subscription");
    expect(init.method).toBe("PUT");
    expect(JSON.parse(init.body)).toEqual({
      endpoint: ENDPOINT,
      keys: { p256dh: "pk", auth: "au" },
    });
  });

  it("permissão negada não chama o back", async () => {
    requestPermission.mockResolvedValueOnce("denied");
    expect(await enablePush()).toBe("denied");
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("refaz a assinatura quando a chave do servidor mudou", async () => {
    const stale = fakeSub(new Uint8Array(65).fill(7));
    current = stale;
    apiFetchMock
      .mockResolvedValueOnce(json(200, { publicKey: PUBLIC_KEY }))
      .mockResolvedValueOnce(json(204));

    expect(await enablePush()).toBe("enabled");
    expect(stale.unsubscribe).toHaveBeenCalled();
    expect(subscribeMock).toHaveBeenCalled();
  });

  it("reaproveita a assinatura quando a chave é a mesma", async () => {
    current = fakeSub(urlBase64ToUint8Array(PUBLIC_KEY));
    apiFetchMock
      .mockResolvedValueOnce(json(200, { publicKey: PUBLIC_KEY }))
      .mockResolvedValueOnce(json(204));

    expect(await enablePush()).toBe("enabled");
    expect(subscribeMock).not.toHaveBeenCalled();
  });

  it("erro do back no PUT ou na chave vira error", async () => {
    apiFetchMock.mockResolvedValueOnce(json(500));
    expect(await enablePush()).toBe("error");

    apiFetchMock
      .mockResolvedValueOnce(json(200, { publicKey: PUBLIC_KEY }))
      .mockResolvedValueOnce(json(400));
    expect(await enablePush()).toBe("error");
  });
});

describe("disablePush", () => {
  it("manda o endpoint no CORPO do DELETE (nunca na query) e cancela a assinatura", async () => {
    current = fakeSub(urlBase64ToUint8Array(PUBLIC_KEY));
    const sub = current;
    apiFetchMock.mockResolvedValueOnce(json(204));

    await disablePush();

    const [path, init] = apiFetchMock.mock.calls[0];
    expect(path).toBe("/api/v1/me/push/subscription");
    expect(path).not.toContain("?");
    expect(init.method).toBe("DELETE");
    expect(JSON.parse(init.body)).toEqual({ endpoint: ENDPOINT });
    expect(sub.unsubscribe).toHaveBeenCalled();
  });

  it("cancela no navegador mesmo se o DELETE falhar", async () => {
    current = fakeSub(urlBase64ToUint8Array(PUBLIC_KEY));
    const sub = current;
    apiFetchMock.mockRejectedValueOnce(new Error("rede"));

    await expect(disablePush()).rejects.toThrow();
    expect(sub.unsubscribe).toHaveBeenCalled();
  });

  it("sem assinatura não faz nada", async () => {
    await disablePush();
    expect(apiFetchMock).not.toHaveBeenCalled();
  });
});

describe("syncPushSubscription", () => {
  it("reenvia o PUT só com permissão concedida e assinatura existente", async () => {
    await syncPushSubscription();
    expect(apiFetchMock).not.toHaveBeenCalled();

    permission = "granted";
    await syncPushSubscription();
    expect(apiFetchMock).not.toHaveBeenCalled();

    current = fakeSub(urlBase64ToUint8Array(PUBLIC_KEY));
    apiFetchMock.mockResolvedValueOnce(json(204));
    await syncPushSubscription();
    expect(apiFetchMock.mock.calls[0][1].method).toBe("PUT");
  });
});

describe("unsubscribePushOnLogout", () => {
  it("nunca lança e não trava o logout quando o back não responde", async () => {
    vi.useFakeTimers();
    current = fakeSub(urlBase64ToUint8Array(PUBLIC_KEY));
    apiFetchMock.mockReturnValueOnce(new Promise(() => undefined));

    const done = unsubscribePushOnLogout();
    await vi.advanceTimersByTimeAsync(2000);
    await expect(done).resolves.toBeUndefined();
    vi.useRealTimers();
  });

  it("engole erros", async () => {
    current = fakeSub(urlBase64ToUint8Array(PUBLIC_KEY));
    apiFetchMock.mockRejectedValueOnce(new Error("rede"));
    await expect(unsubscribePushOnLogout()).resolves.toBeUndefined();
  });
});
