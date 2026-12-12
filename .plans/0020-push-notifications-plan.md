# Plano — Push notifications

- **Status:** implementado (fatias 1–5 concluídas; pendências do responsável abaixo) (Advisor: APROVADO COM AJUSTES A1–A16, incorporados; Bruno autorizou em 2026-12-12 seguir sem pausas e confirmou fail-closed das `VAPID_*`)
- **Slug:** push-notifications
- **Spec:** `.specs/0020-push-notifications.md`
- **Data:** 2026-12-12
- **Branch:** `feat/0020-push-notifications` (a partir da `main` em `97d3afa`)
- **Iteração:** `não` (política do projeto): parar ao fim de cada fatia e perguntar. Pendência bloqueante continua parando tudo.

## Contexto

- `0018` criou `Notification` + `INotificationPublisher` (mesma transação do evento de negócio) e o job de lembrete. `0019` acrescentou o e-mail como **outbox na própria `Notification`** (`EmailStatus`/`EmailAttempts`/…) com job recorrente que reivindica com `FOR UPDATE SKIP LOCKED`, envia item a item e isola falhas (at-most-once). O push repete esse molde, sem segunda fonte de "quando notificar".
- O front é PWA parcial: `public/manifest.json` existe, **não há service worker**.
- Decisões do Bruno (2026-12-12): **Web Push direto com VAPID** (sem FCM), pacote NuGet **`Lib.Net.Http.WebPush`** aprovado (troca da `WebPush` original aprovada por Bruno em 2026-12-12 após o spike A5: a `WebPush` 1.0.13 só gera `aesgcm`), texto **por tipo, sem endereço nem nome de outras pessoas**, gatilho = **outbox na `Notification` + job**.

## Objetivo

Entregar por Web Push, a quem ativou, os mesmos 9 tipos de notificação (8 eventos) de `0018`, com opt-in/opt-out por dispositivo, texto que nunca expõe dado sensível e falha de entrega sempre isolada da ação original.

## Não-objetivos

Eventos novos; preferência por tipo; push nativo de loja; agrupamento/digest; fila externa; badge/contagem no ícone; ações no corpo da notificação (só abrir o app); reenvio manual.

## Usuários e permissões

Qualquer usuário autenticado com e-mail verificado gerencia **só as próprias** assinaturas (claim `NameIdentifier`; nunca `userId` no corpo). Destinatário do push = `Notification.UserId`.

## Fluxos e estados

- **Opt-in:** tela de notificações → "Ativar notificações" → permissão do navegador → `serviceWorker.register('/sw.js')` → `pushManager.subscribe({ applicationServerKey })` → `PUT /api/v1/me/push/subscription`.
- **Envio:** evento → `Notification` (`PushStatus = Pending`, mesma transação) → job recorrente reivindica lote → busca as assinaturas do usuário → **nenhuma = `Skipped` sem chamada de rede (R3)** → senão envia a cada dispositivo; ≥ 1 entrega = `Sent`.
- **Falha transitória** (5xx, 429, rede, timeout): item volta a `Pending` com espera crescente até 3 tentativas, depois `Failed`. **`404`/`410` do serviço de push** = assinatura morta: é apagada e não conta como falha do item. Falha de um dispositivo não impede os outros (R5/R6).
- **Permissão negada** (`Notification.permission === "denied"`): a UI explica como liberar nas configurações do navegador; o resto do app segue (spec §5). Navegador sem suporte: mensagem e botão desabilitado.
- **Opt-out:** `DELETE /api/v1/me/push/subscription` + `subscription.unsubscribe()`; outros canais intactos (R4).
- **Expiração:** pendente com mais de 6 h é `Skipped` (push atrasado perde o sentido); lembrete de ocorrência já iniciada idem.

## Requisitos

| ID | Requisito | Prioridade | Critério de aceite (resumo) |
|---|---|---|---|
| R1 | Opt-in | Must | Aceitar a permissão registra a assinatura do dispositivo |
| R2 | Push para os 9 tipos | Must | Cada tipo gera exatamente 1 push por dispositivo do destinatário certo quando o job roda |
| R3 | Sem push para quem não optou | Must | Sem assinatura: `Skipped`, **zero** chamadas ao sender |
| R4 | Opt-out | Must | Após `DELETE`, nenhum push; in-app e e-mail intactos |
| R5 | Múltiplos dispositivos | Should | Duas assinaturas do mesmo usuário recebem, independentes; apagar uma não afeta a outra |
| R6 | Falha isolada | Must | Sender falhando: ação original válida, outros itens/dispositivos seguem, retry até 3, `404`/`410` apaga a assinatura |
| R7 | Texto seguro | Must | Corpo do push nunca contém rua, CEP, telefone, e-mail nem nome de outras pessoas; só tipo + nome da partida (truncado) + data/hora quando houver |

## Contratos de dados

- **Entidade `PushSubscription`** (módulo Notifications, tabela `PushSubscriptions`): `Id`, `UserId` (FK lógica → `AspNetUsers`, Cascade no host para a exclusão de conta/LGPD), `Endpoint` (≤ 2048, **índice único**), `P256dh` (≤ 200), `Auth` (≤ 100), `CreatedAt`, `LastSeenAt`. Sem user agent nem IP (menos dado pessoal). `Endpoint` é credencial de entrega: nunca logado.
- **`Notification` ganha** `PushStatus smallint NOT NULL DEFAULT 0` (0 `None` legado, 1 `Pending`, 2 `Sending`, 3 `Sent`, 4 `Skipped`, 5 `Failed`), `PushAttempts`, `PushClaimedAt`, `PushNextAttemptAt`, `PushSentAt`; índice parcial `IX_Notifications_PushOutbox` (`PushStatus IN (1,2)`). Migration **aditiva**; linhas legadas ficam `None` (nenhum push retroativo).
- `NotificationPublisher` e `SendMatchRemindersJob` gravam `PushStatus = Pending`.
- **Retenção:** assinatura vive até opt-out, `404`/`410` do serviço de push ou exclusão da conta (cascade). `PushStatus`/`PushSentAt` seguem a retenção da `Notification`.

## API

| Endpoint | Corpo | Sucesso | Erros |
|---|---|---|---|
| `GET /api/v1/me/push/public-key` | — | `200 { publicKey }` (chave VAPID pública) | `401` |
| `PUT /api/v1/me/push/subscription` | `{ endpoint, keys: { p256dh, auth } }` | `200` (upsert por `Endpoint`; endpoint já de outro usuário passa a ser do chamador, pois o navegador mudou de dono) | `400 invalid-push-subscription`, `401`, `429` |
| `DELETE /api/v1/me/push/subscription` | `{ endpoint }` | `204` (idempotente; só apaga a do próprio usuário) | `401` |

Rate limit `PushSubscriptions` (20/min por usuário). **Validação do endpoint (anti-SSRF, o servidor faz `POST` nele):** `https`, ≤ 2048, sem credenciais na URL, e **host na allowlist** dos serviços de push conhecidos (`fcm.googleapis.com`, `*.push.services.mozilla.com`, `*.notify.windows.com`, `web.push.apple.com`/`*.push.apple.com`), configurável em `Push:AllowedEndpointHosts` para novos provedores; chaves em base64url com tamanho esperado (p256dh 65 bytes decodificados, auth 16).

## Integrações

Pacote **`Lib.Net.Http.WebPush`** 3.3.1 (MIT; a `WebPush`/web-push-csharp foi descartada: só entrega `aesgcm`): VAPID (RFC 8292) + criptografia `aes128gcm` (RFC 8291). `IWebPushSender` (módulo Notifications) com `LibWebPushSender` (fora de `Development`) e `FakeWebPushSender` em memória (`Development`/testes; endpoint de dev `GET /api/v1/dev/last-push?to=` e `POST /api/v1/dev/run-notification-pushes`, só `Development`). Variáveis: `VAPID_PUBLIC_KEY`, `VAPID_PRIVATE_KEY`, `VAPID_SUBJECT` (`mailto:` ou `https:`); **fora de `Development` a ausência/formato inválido derruba o host ao subir** (fail-closed, como `SUPABASE_*`). Timeout 10 s, sem redirects, TTL 6 h, `Urgency: normal`, sem retry interno (o retry é do job). Payload ≤ 1 KB: `{ title, body, url, tag }`, `tag = notificationId`. Logs: só id da notificação, tipo, tentativa, status HTTP; nunca endpoint, chaves nem corpo.

## Decisões e premissas

- **D1** — Web Push direto com VAPID, sem FCM (decisão do Bruno).
- **D2** — Dependência `Lib.Net.Http.WebPush` aprovada pelo Bruno (troca da `WebPush` após o spike, 2026-12-12); sem cripto própria.
- **D3** — Texto por tipo, sem endereço nem nomes de terceiros (decisão do Bruno). Título "Fecha11"; corpo por tipo, ex.: `ReservationApproved` → "Sua vaga foi confirmada em {partida}"; `ReservationRequested` → "Novo pedido de vaga em {partida}"; lembrete → "{partida} começa em breve". Nome da partida truncado em 60 caracteres, sem caracteres de controle.
- **D4** — Outbox na `Notification` + job a cada minuto (mesmo agendamento do e-mail), `Notifications:PushBatchSize` (20), `Notifications:PushMaxAgeHours` (6).
- **D5** — Um status por notificação (não por dispositivo): `Sent` se pelo menos um dispositivo aceitou; dispositivos que falham transitoriamente numa rodada em que outro entregou **não** são reenviados (at-most-once por dispositivo, aceito e documentado).
- **D6** — Fail-closed das 3 variáveis VAPID fora de `Development` (premissa; mesmo padrão do projeto). **Merge exige o Bruno gerar o par VAPID e configurar no Render antes do deploy.**
- **P1** — O link do clique é o relativo do feed (`/matches/{id}[?occurrenceId=…][#pedidos]`); o login continua exigido como em 0009.

## Abordagem

Espelhar a 0019 (job, claim atômico, orphans, expiração) com `Push*`; reutilizar `NotificationContentResolver` para dados e um `NotificationPushRenderer` novo só para o texto seguro. Front: `public/sw.js` (push + notificationclick) e componente `PushToggle` na tela `/notificacoes`.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Dados e contrato: `PushSubscription`, colunas `Push*`, migration, publisher/lembrete gravam `Pending`, ADR 0024 | base R2/R3 | Integração: publisher e lembrete criam `PushStatus = Pending`; migration aplica em banco com linhas legadas (`None`) | concluída — migration `AddPushNotifications`, `NotificationPushOutboxFoundationTests` 4/4, `dotnet format` ok, suíte `Notifications` 104/105 (a falha é só o teste que exige `FECHA11_TEST_DB_CONNECTION`) |
| 2 | API de assinatura: `public-key`, `PUT`/`DELETE`, validação + allowlist, rate limit, variáveis VAPID fail-closed | R1, R4, R5 | Integração: upsert, dono trocado, delete idempotente e só do próprio, 401, endpoint não `https`/fora da allowlist/credencial na URL, chaves inválidas, `429`, fail-closed do host | concluída — `PushSubscriptionApiTests` 42/42 (upsert, troca de dono, allowlist anti-SSRF, chaves, 401/403, DELETE idempotente e só do próprio, teto de 10, 429, fail-closed VAPID); Identity+Notifications+Media 254/254; `dotnet format` ok |
| 3 | Envio: `IWebPushSender` (Lib.Net.Http.WebPush + fake), `NotificationPushRenderer`, `SendNotificationPushesJob` + registro recorrente + endpoints de dev | R2, R3, R6, R7 | Integração (fake): 9 tipos → 1 push por dispositivo; sem assinatura = zero chamadas e `Skipped`; `410` apaga; falha transitória reprograma; 3 tentativas → `Failed`; ação original intacta; texto sem endereço/nome de terceiros; expiração; órfãos | **concluída** — spike: `WebPush` 1.0.13 só gera `Content-Encoding: aesgcm`; trocada (aprovação do Bruno) por `Lib.Net.Http.WebPush` 3.3.1, verificado `aes128gcm` + VAPID; `SendNotificationPushesJobTests` 32/32; filtro Identity\|Notifications\|Media 286/286; `dotnet format` ok. Achado: o job de e-mail (0019) tem o mesmo defeito latente de `ReleaseUnattempted(index+1)` quando o cancelamento chega entre itens (corrigido só no push) |
| 4 | Front: `sw.js`, `PushToggle` (estados: sem suporte, permissão negada, desativado, ativo, carregando, erro), integração em `/notificacoes` | R1, R4 | Vitest dos estados e das chamadas | **concluída** — `public/sw.js` + `public/sw-logic.js` (lógica pura, desvio: JS em `public/` em vez de `lib/`, porque o worker não importa TS), `lib/push.ts`, `components/push-toggle.tsx` em `/notificacoes`, logout remove a assinatura (espera ≤ 1,5 s), cabeçalhos `no-cache` do worker; Vitest 788/788 (+3 arquivos novos), `npm run lint` e `tsc` limpos, `npm run build` ok |
| 5 | E2E Playwright, docs (`API`, `INTEGRATIONS`, `SECURITY`, `DATA`, `INFRASTRUCTURE`, `TESTING`, `QA`), gates finais | todos | E2E com `pushManager.subscribe` simulado e envio via endpoint de dev; gates de `QA.md` | **concluída** — E2E `web/e2e/push-notifications.spec.ts` 3/3 (ativar → `PUT`; pedido de vaga → push do organizador com texto seguro e link relativo; desativar → `DELETE` com endpoint no corpo, 204 pelo rewrite) + regressão `notifications`/`notificacoes-email`/`login` 11/11; suíte completa do back 1064/1064, `dotnet format` ok; docs `API`, `INTEGRATIONS`, `SECURITY`, `DATA`, `INFRASTRUCTURE`, `TESTING`, `QA` atualizadas |

## Arquivos previstos

Notifications: `Domain/{PushSubscription,NotificationPushStatus,Notification}.cs`, `Infrastructure/{PushSubscriptionConfiguration,NotificationConfiguration}.cs`, `Infrastructure/PushSending/{IWebPushSender,WebPushSender,FakeWebPushSender,PushOptions}.cs`, `Application/{PushSubscriptionUseCases,NotificationPushRenderer,SendNotificationPushesJob,NotificationPublisher,SendMatchRemindersJob}.cs`, `Presentation/Controllers/MyPushController.cs`, `NotificationsModuleExtensions.cs`; host: `Program.cs`, migration, `CrossModuleRelationships`; testes em `Tests/Fecha11.Api.Tests/Notifications/`. Front: `public/sw.js`, `lib/push.ts`, `components/push-toggle.tsx`, `app/notificacoes/*`, `tests/push-toggle.test.tsx`, `e2e/push-notifications.spec.ts`.

## Testes

Integração com Postgres real e fakes; Vitest dos estados do toggle; E2E Playwright (permissão concedida via `context.grantPermissions`, `pushManager.subscribe` simulado com endpoint da allowlist, envio observado em `last-push`). **Push real num navegador de teste** (evidência esperada da spec) é verificação manual do Bruno com as chaves VAPID reais.

## Riscos e rollback

| Risco | Mitigação |
|---|---|
| Endpoint do cliente vira SSRF | Allowlist de hosts, `https`, sem redirects, sem credenciais |
| Texto na tela de bloqueio vaza dado | Renderer próprio, teste de conteúdo por tipo |
| Push duplicado | Claim atômico; at-most-once aceito |
| Assinaturas mortas acumulam | `404`/`410` apaga; limpeza no envio |
| Safari/iOS só com PWA instalada | Mensagem na UI; sem promessa de suporte universal |
| Variáveis VAPID ausentes derrubam o deploy | Documentado; Bruno configura antes do merge |
| Rollback | Migration só adiciona; reverter o código para o job e o endpoint; `PushStatus` fica ignorado |

## Critério de pronto

- [ ] R1–R7 com teste passando; zero chamadas ao sender para quem não optou
- [ ] Gates de `QA.md` verdes; E2E Playwright verde
- [ ] `.docs/` atualizados e ADR 0024 criado
- [ ] Commits com autor `brunolucildo`, sem atribuição de IA; PR só a pedido

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| P-1 — Gerar o par VAPID e definir `VAPID_*` no Render | Produção | Não (dev usa fake) | Bruno |
| P-2 — Push real em navegador/dispositivo com chaves reais | Verificação | Não | Bruno |

## Revisão do Advisor (prevalece sobre o texto acima)

Veredito: **APROVADO COM AJUSTES**, sem bloqueantes. Itens confirmados no código antes de aceitar (molde da 0019, `Program.cs`, `CrossModuleRelationships.cs`, `EmailVerificationTestSupport.cs`).

- **A1 — LGPD:** o usuário nunca é apagado fisicamente (só anonimizado, e a anonimização ainda não existe), então a Cascade nunca dispara. Manter a Cascade como exceção justificada (como `UserProfile`, ADR 0008 item 2) e registrar em `DATA.md`/`SECURITY.md` que a futura anonimização **deve apagar `PushSubscriptions` do titular**.
- **A2 — Logout:** o logout chama `DELETE /me/push/subscription` e `subscription.unsubscribe()` sem bloquear se falhar (aparelho compartilhado); entra no Vitest e no E2E.
- **A3 — Teto:** no máximo **10 assinaturas por usuário**; ao passar, apaga a de `LastSeenAt` mais antigo. Teste de integração.
- **A4 — Allowlist exata:** `HttpClient` do `IHttpClientFactory` com `AllowAutoRedirect = false` e timeout 10 s injetado no sender; host por `Uri.IdnHost` com fronteira de ponto (`== x` ou `EndsWith("." + x)`), sem IP literal, porta só 443, sem userinfo; **revalidada no envio**; só `web.push.apple.com` (sem `*.push.apple.com`); entradas de `Push:AllowedEndpointHosts` precisam ser nomes DNS (não IP nem `localhost`).
- **A5 — Pacote `WebPush`:** a fatia 3 **começa com um spike**: restore, `dotnet list package --vulnerable` (BouncyCastle/Newtonsoft transitivos) e confirmar que o pacote entrega `aes128gcm` (RFC 8291), não só o `aesgcm` antigo (crítico para Safari). Lê o status HTTP de `WebPushException`. **Se falhar, a alternativa (`Lib.Net.Http.WebPush`) volta ao Bruno: trocar de dependência exige nova aprovação.**
- **A6 — Classificação de respostas (D5 ampliado):** `404`/`410` apaga a assinatura; `400`/`401`/`403`/`413` = falha permanente **do dispositivo**, sem retry (403 = par VAPID trocado); `429`/`5xx`/rede = transitória. Se **todos** os dispositivos derem 404/410 o item vira `Skipped`. Documentar a troca de chave VAPID (limpar a tabela; o front se reinscreve ao abrir `/notificacoes`).
- **A7 — Vazão:** antes do claim, um `UPDATE` em massa passa a `Skipped` as `Pending` de usuários sem assinatura; o check por item depois do claim permanece.
- **A8 — Testes de host:** `VerificationTestHelpers.UseDefaultVapidSettings` na fatia 2 (como o Supabase) e teste do fail-closed: ausente, base64url inválido, `VAPID_SUBJECT` sem `mailto:`/`https:`, tamanho (pública 65 bytes, privada 32).
- **A9 — Service worker:** lógica numa função pura (`lib/push-sw-logic`, coberta por Vitest e usada por `sw.js`): `push` sempre `event.waitUntil(showNotification)` (payload inválido → texto genérico); `notificationclick` só abre URL de **mesma origem** (`new URL(url, origin)`, rejeita `//` e `/\`, senão `/notificacoes`) e foca aba aberta. Toggle: com permissão concedida e assinatura existente, **reenvia o `PUT`** ao abrir a tela (cobre rotação e 410); se a `applicationServerKey` difere da chave do servidor, refaz a assinatura. Registro com `scope: "/"`, `updateViaCache: "none"`.
- **A10 — Next:** `proxy.ts` não intercepta `/sw.js` e o rewrite `/api/v1/me/:path*` cobre `/me/push/*`; o E2E confirma que o corpo do `DELETE` chega ao back (endpoint no corpo, nunca na query).
- **A11 — E2E:** `grantPermissions(["notifications"])` + `addInitScript` sobrescrevendo `PushManager.prototype.subscribe/getSubscription`; só valida o caminho servidor/fake. **Push real com chaves VAPID reais é verificação manual do Bruno (P-2) e entra no critério de pronto.**
- **A12 — Dev:** par VAPID **fixo só de dev** em `appsettings.Development.json` (nunca usado fora de `Development`); `GET /api/v1/dev/last-push?userId=` (não pelo endpoint); `FakeWebPushSender.FailWith(status)` (404/410/429/500).
- **A13 — R7:** nome da partida é texto livre do organizador (já público no preview, ADR 0012) — registrar no ADR 0024; remover controles/quebras e truncar em 60; data/hora formatada em `America/Sao_Paulo` (código e teste novos).
- **A14 — Upsert:** SQL `INSERT ... ON CONFLICT ("Endpoint") DO UPDATE` (sem `DbUpdateException` com o endpoint no log); apagar por 410 filtrando por `Id` **e** chaves antigas (não remove reinscrição concorrente). Documentar que o endpoint é segredo de capacidade.
- **A15 — Elegibilidade:** sem equivalente a `EmailConfirmed`; coberto por A1 (anonimização apaga assinaturas) e pela política `EmailVerified` nos endpoints.
- **A16 — Testes extras:** fatia 2: `403` sem e-mail verificado, `DELETE` do endpoint de outro usuário preserva a assinatura dele. Fatia 3: dois jobs concorrentes sem duplicar, `ReleaseUnattempted` no cancelamento, um dispositivo 410 + outro OK no mesmo item.
