import { apiFetch } from "@/lib/session";

/**
 * Web Push no navegador (spec 0020). Contrato do back (rewrite `/api/v1/me/*`):
 * `GET /api/v1/me/push/public-key`, `PUT /api/v1/me/push/subscription` e
 * `DELETE /api/v1/me/push/subscription` (o endpoint vai no corpo do DELETE,
 * nunca na query). O service worker é `/sw.js`, escopo `/`.
 */

export type PushState = "unsupported" | "denied" | "enabled" | "disabled";

export type EnablePushOutcome = "enabled" | "denied" | "unsupported" | "error";

const SW_URL = "/sw.js";
const PUBLIC_KEY_PATH = "/api/v1/me/push/public-key";
const SUBSCRIPTION_PATH = "/api/v1/me/push/subscription";
const LOGOUT_WAIT_MS = 1500;

export function isPushSupported(): boolean {
  return (
    typeof window !== "undefined" &&
    "serviceWorker" in navigator &&
    "PushManager" in window &&
    "Notification" in window
  );
}

/** Decodifica base64url (chave pública VAPID) em bytes. */
export function urlBase64ToUint8Array(value: string): Uint8Array<ArrayBuffer> {
  const padding = "=".repeat((4 - (value.length % 4)) % 4);
  const base64 = (value + padding).replace(/-/g, "+").replace(/_/g, "/");
  const raw = atob(base64);
  const bytes = new Uint8Array(new ArrayBuffer(raw.length));
  for (let index = 0; index < raw.length; index += 1) {
    bytes[index] = raw.charCodeAt(index);
  }
  return bytes;
}

function sameKey(current: ArrayBuffer | null, expected: Uint8Array): boolean {
  if (!current) {
    return false;
  }
  const bytes = new Uint8Array(current);
  return (
    bytes.length === expected.length &&
    bytes.every((byte, index) => byte === expected[index])
  );
}

async function getRegistration(): Promise<ServiceWorkerRegistration | null> {
  return (await navigator.serviceWorker.getRegistration("/")) ?? null;
}

async function registerWorker(): Promise<ServiceWorkerRegistration> {
  await navigator.serviceWorker.register(SW_URL, {
    scope: "/",
    updateViaCache: "none",
  });
  return navigator.serviceWorker.ready;
}

async function fetchPublicKey(): Promise<string | null> {
  const response = await apiFetch(PUBLIC_KEY_PATH);
  if (!response.ok) {
    return null;
  }
  const body = (await response.json()) as { publicKey?: unknown };
  return typeof body.publicKey === "string" ? body.publicKey : null;
}

async function putSubscription(
  subscription: PushSubscription,
): Promise<boolean> {
  const json = subscription.toJSON();
  const response = await apiFetch(SUBSCRIPTION_PATH, {
    method: "PUT",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ endpoint: json.endpoint, keys: json.keys }),
  });
  return response.ok;
}

async function deleteSubscription(endpoint: string): Promise<void> {
  await apiFetch(SUBSCRIPTION_PATH, {
    method: "DELETE",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ endpoint }),
  });
}

/** Estado atual deste aparelho: sem suporte, bloqueado, ativo ou desativado. */
export async function getPushState(): Promise<PushState> {
  if (!isPushSupported()) {
    return "unsupported";
  }
  if (Notification.permission === "denied") {
    return "denied";
  }
  if (Notification.permission !== "granted") {
    return "disabled";
  }
  try {
    const registration = await getRegistration();
    const subscription = await registration?.pushManager.getSubscription();
    return subscription ? "enabled" : "disabled";
  } catch {
    return "disabled";
  }
}

/** Pede permissão, assina o push e registra a assinatura no back. */
export async function enablePush(): Promise<EnablePushOutcome> {
  if (!isPushSupported()) {
    return "unsupported";
  }
  try {
    const permission = await Notification.requestPermission();
    if (permission !== "granted") {
      return permission === "denied" ? "denied" : "error";
    }

    const publicKey = await fetchPublicKey();
    if (!publicKey) {
      return "error";
    }
    const applicationServerKey = urlBase64ToUint8Array(publicKey);

    const registration = await registerWorker();
    let subscription = await registration.pushManager.getSubscription();
    if (
      subscription &&
      !sameKey(subscription.options.applicationServerKey, applicationServerKey)
    ) {
      // Chave VAPID trocada no servidor: a assinatura antiga não vale mais.
      await subscription.unsubscribe();
      subscription = null;
    }
    subscription ??= await registration.pushManager.subscribe({
      userVisibleOnly: true,
      applicationServerKey,
    });

    return (await putSubscription(subscription)) ? "enabled" : "error";
  } catch {
    return "error";
  }
}

/** Desativa neste aparelho: apaga no back e cancela a assinatura do navegador. */
export async function disablePush(): Promise<void> {
  if (!isPushSupported()) {
    return;
  }
  const registration = await getRegistration();
  const subscription = await registration?.pushManager.getSubscription();
  if (!subscription) {
    return;
  }
  try {
    await deleteSubscription(subscription.endpoint);
  } finally {
    await subscription.unsubscribe();
  }
}

/**
 * Reenvia a assinatura (PUT) quando a permissão está concedida e já existe
 * uma: renova `LastSeenAt` e recupera o registro se o back o perdeu.
 */
export async function syncPushSubscription(): Promise<void> {
  if (!isPushSupported() || Notification.permission !== "granted") {
    return;
  }
  const registration = await getRegistration();
  const subscription = await registration?.pushManager.getSubscription();
  if (subscription) {
    await putSubscription(subscription);
  }
}

/**
 * No logout: tenta apagar a assinatura deste aparelho para o próximo usuário
 * dele não receber o aviso do anterior. Nunca falha e espera no máximo
 * {@link LOGOUT_WAIT_MS} ms, para não travar a saída.
 */
export async function unsubscribePushOnLogout(): Promise<void> {
  if (!isPushSupported()) {
    return;
  }
  const attempt = disablePush().catch(() => undefined);
  const timeout = new Promise<void>((resolve) => {
    setTimeout(resolve, LOGOUT_WAIT_MS);
  });
  await Promise.race([attempt, timeout]);
}
