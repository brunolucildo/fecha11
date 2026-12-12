/*
 * Service worker do Web Push (spec 0020). Sem cache offline: só recebe o push
 * e trata o clique. A lógica testável está em `sw-logic.js`.
 */
importScripts("/sw-logic.js");

const logic = self.Fecha11PushLogic;

self.addEventListener("install", () => {
  self.skipWaiting();
});

self.addEventListener("activate", (event) => {
  event.waitUntil(self.clients.claim());
});

self.addEventListener("push", (event) => {
  const payload = logic.parsePushPayload(event.data ? event.data.text() : "");

  // Todo push precisa mostrar uma notificação (userVisibleOnly), sempre dentro de waitUntil.
  event.waitUntil(
    self.registration.showNotification(payload.title, {
      body: payload.body,
      tag: payload.tag,
      icon: "/icon-192.png",
      badge: "/icon-192.png",
      data: { url: payload.url },
    }),
  );
});

self.addEventListener("notificationclick", (event) => {
  event.notification.close();
  const target = logic.safeUrl(
    event.notification.data && event.notification.data.url,
    self.location.origin,
  );

  event.waitUntil(
    (async () => {
      const windowClients = await self.clients.matchAll({
        type: "window",
        includeUncontrolled: true,
      });
      const existing = logic.findClientToFocus(
        windowClients,
        self.location.origin,
      );

      if (existing) {
        await existing.focus();
        if ("navigate" in existing) {
          await existing.navigate(target);
        }
        return;
      }

      await self.clients.openWindow(target);
    })(),
  );
});
