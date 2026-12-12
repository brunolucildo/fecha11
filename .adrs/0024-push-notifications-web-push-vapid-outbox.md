# 0024 — Push notifications: Web Push direto (VAPID), outbox na `Notification` e assinaturas por dispositivo

- **Status:** aceito (Bruno Silva, 2026-12-12: provedor Web Push direto com VAPID, dependência `Lib.Net.Http.WebPush` após o spike, texto por tipo sem endereço, outbox na `Notification`)
- **Data:** 2026-12-12

## Contexto

A spec `0020-push-notifications` entrega os 9 tipos de notificação da `0018` também por push, para quem optar, sem criar evento novo. O Fecha11 é uma PWA (sem app de loja), então o mecanismo é a Push API web. A `0019` já resolveu "quando notificar" e "como isolar falha de envio" para o e-mail com um outbox na própria `Notification`.

## Decisão

1. **Web Push direto com VAPID**, sem FCM: sem projeto/credencial de terceiro e sem SDK no front; um par de chaves VAPID (`VAPID_PUBLIC_KEY`, `VAPID_PRIVATE_KEY`, `VAPID_SUBJECT`), **fail-closed** fora de `Development`.
2. **Dependência `Lib.Net.Http.WebPush` (NuGet, 3.3.1)** para VAPID + criptografia do payload; não se escreve criptografia própria. A fatia de envio começa com um spike (formato `aes128gcm`, vulnerabilidades transitivas); o spike mostrou que a `WebPush` 1.0.13 só gera `aesgcm` (legado, sem Safari); Bruno aprovou a troca por esta, que entrega `aes128gcm` (RFC 8291).
3. **Outbox na `Notification`** (`PushStatus`/`PushAttempts`/`PushClaimedAt`/`PushNextAttemptAt`/`PushSentAt`) + job recorrente com claim atômico, o mesmo molde da `0019`. Uma só fonte de "quando notificar".
4. **Assinaturas em `PushSubscriptions`** (por dispositivo, `Endpoint` único): upsert por endpoint, teto de 10 por usuário, apagadas por opt-out, por `404`/`410` do serviço de push e pela anonimização/exclusão da conta. Sem user agent nem IP.
5. **Texto por tipo, sem endereço nem nome de terceiros** (tela de bloqueio é pública). O nome da partida é texto livre do organizador, já público no preview (ADR 0012); é truncado e sem caracteres de controle.
6. **Anti-SSRF:** o servidor faz `POST` em endpoint informado pelo cliente, então o host precisa estar numa allowlist de serviços de push (`https`, porta 443, sem userinfo, revalidada no envio), e o `HttpClient` não segue redirects.

## Alternativas consideradas

| Alternativa | Por que não |
|---|---|
| Firebase Cloud Messaging | Mais peças (projeto, credencial de serviço, SDK) sem ganho para uma PWA |
| Fila/tabela de entregas própria | Duplica a lógica de "quando notificar" |
| Criptografia VAPID própria | Risco desnecessário em código de criptografia |
| Texto genérico em todos os pushes | Máxima privacidade, mas pouco útil; o texto por tipo já cumpre R7 |

## Consequências

- Nova tabela e novas colunas (migration aditiva); `DATA.md`/`SECURITY.md` registram que a anonimização futura deve apagar as assinaturas do titular.
- Dependência nova (`Lib.Net.Http.WebPush` e transitivas) a monitorar no `NuGetAudit`.
- O push é at-most-once por dispositivo (como o e-mail): uma entrega perdida é preferível a duplicada.
- Produção exige o par VAPID configurado no Render antes do deploy.
