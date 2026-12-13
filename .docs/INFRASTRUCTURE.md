# Infraestrutura — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** parcialmente implementado — CI e `docker-compose.yml` existem; deploy em Vercel/Render/Supabase é manual; IaC e backup ainda A DEFINIR
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 · sincronização de status em 2026-12-13 (specs 0001–0029), ainda sem revisão formal de Bruno

## Ambientes

Dois ambientes (decidido, dado o orçamento zero): **Local** e **Produção** — sem staging dedicado. Validação acontece localmente e via preview automático por PR (Vercel gera preview do front-end a cada PR).

| Ambiente | Front-end | Back-end | Banco/Storage |
|---|---|---|---|
| Local | `next dev` (porta `3000`) | `dotnet run --project src/Api` (perfil `http`, porta `5047`) | Postgres + PostGIS local via Docker (`docker-compose.yml` na raiz do repositório), resolvido na spec de fundação |
| Produção | Vercel | Render (free tier) | Supabase (Postgres + PostGIS + Storage) |

## Pipeline de CI/CD

- Todo PR roda os gates obrigatórios de `QA.md` (lint, build, testes unitários/integração, verificação de arquitetura) antes de poder ser mesclado.
- Playwright roda nas jornadas críticas antes do deploy em produção.
- **Deploy automático** a cada merge na branch padrão (`main`); **rollback** por revert do commit, deixando o CI reimplantar (decidido, rodada de qualidade/operação).
- Ferramenta de CI: **GitHub Actions** (decidido, resolvido na spec de fundação — workflow real em `.github/workflows/ci.yml`, ver `QA.md`).

## Infra como código

⚠ A DEFINIR: se haverá algum arquivo de infraestrutura como código (ex.: `render.yaml`, `vercel.json`) versionado no repositório — impacto: baixo, resolvido na spec de fundação — dono: Bruno.

## Variáveis de ambiente (nomes e propósito, sem valores)

| Variável | Propósito |
|---|---|
| `ConnectionStrings__Fecha11Db` (back-end; localmente via `dotnet user-secrets set "ConnectionStrings:Fecha11Db" "..."`, ver `QA.md`) | Connection string do PostgreSQL |
| `NEXT_PUBLIC_API_URL` (front-end) | URL base da API (back-end) consumida pelo front-end |
| `SUPABASE_URL` (back-end; spec 0015) | URL base do projeto Supabase (`https://<projeto>.supabase.co`, absoluta, https, sem query nem fragmento). Fail-closed: fora de `Development`, ausente/inválida impede o host de subir. Em `Development`/testes o `FakeImageStorage` substitui o Supabase |
| `SUPABASE_STORAGE_KEY` (back-end; spec 0015) | Chave de serviço do Supabase Storage (só escrita pelo back; nunca logada). Fail-closed junto com `SUPABASE_URL` |
| `SUPABASE_STORAGE_BUCKET` (back-end; spec 0015) | Nome do bucket das capas, **público de leitura** (sem `/`). Fail-closed junto com `SUPABASE_URL`. Passo manual do Bruno: criar o bucket e configurar as três variáveis no Render |
| `Media:DevPublicBaseUrl` (back-end; só `Development`) | Base das URLs de capa servidas pelo `FakeImageStorage` (padrão `http://localhost:5047/api/v1/dev/images`) |
| `GOOGLE_MAPS_API_KEY` (back-end) | Chave da Google Maps Platform, usada pelo `GoogleMapsAddressGeocoder` (módulo Matches) para geocodificar o endereço da partida (spec 0006). Fail-closed: fora de `Development`, ausente/vazia impede o host de subir — mesmo padrão do `RESEND_API_KEY`/`JWT_SIGNING_KEY`. Em `Development`/testes, um `FakeAddressGeocoder` substitui a chamada real, sem precisar da chave |
| `NEXT_PUBLIC_MAP_STYLE_URL` (front-end, spec 0016) | URL do estilo do mapa (MapLibre) com os tiles claros, **sem chave** (ADR 0021). Embutida no bundle por ser `NEXT_PUBLIC_*` — não é segredo. Ausente (e sem `NEXT_PUBLIC_MAPS_FAKE`) → o mapa mostra o estado de erro. Valor padrão e provedor a confirmar (ver `INTEGRATIONS.md`) |
| `NEXT_PUBLIC_MAP_STYLE_URL_DARK` (front-end; opcional, spec 0016) | URL do estilo escuro do mapa. Ausente → usa o estilo claro nos dois temas (desvio registrado do `DESIGN_SYSTEM.md`) |
| `NEXT_PUBLIC_MAPS_FAKE` (front-end; só `1`, spec 0016) | Troca o mapa real pelo `FakeMapView` em E2E/desenvolvimento. **Ignorada em produção** (`NODE_ENV === "production"`), para o bundle de produção descartar o código do fake |
| `RESEND_API_KEY` | Chave de API do Resend — usada pelo `ResendVerificationEmailSender` (módulo Identity). Fail-closed: fora de `Development`, ausente/vazia impede o host de subir (spec 0002, Fatia 2) |
| `FRONTEND_URL` (back-end; default `http://localhost:3000` em `Development`) | URL do front-end usada para montar o link de confirmação de e-mail enviado pelo `SendVerificationEmailJob` (ex.: `{FRONTEND_URL}/confirmar-email?...`) **e, desde a spec 0019, os links dos e-mails de notificação** (`{FRONTEND_URL}/matches/{id}...`). **Fora de `Development` é obrigatória, URI absoluta `https`, sem barra final, sem query e sem fragmento; ausente ou inválida impede o host de subir (fail-closed, depois dos demais blocos fail-closed).** Nunca é embutido `?redirect=` no link |
| `Hangfire:StartServer` (back-end; bool, default `true`) | Liga/desliga o servidor de polling do Hangfire no processo da API — `false` só nos testes de integração (`WebApplicationFactory`), para não deixar o servidor fazendo polling no Postgres durante a suíte |
| `Notifications:ReminderLeadHours` (back-end; int, default `3`) | Antecedência, em horas, do lembrete de partida enviado pelo job recorrente `SendMatchRemindersJob` (spec 0018, R7); a janela é `now < StartsAt <= now + N h`. Ajustável sem redeploy de código |
| `Notifications:EmailBatchSize` (back-end; int, default `20`) | Itens reivindicados por rodada do `SendNotificationEmailsJob` (spec 0019); o envio é sequencial |
| `Notifications:EmailMaxAgeHours` (back-end; int, default `24`) | Idade máxima, em horas, de um e-mail `Pending`: acima disso (e para lembrete de ocorrência já iniciada) o item vira `Skipped` em vez de ser enviado atrasado (spec 0019) |
| `VAPID_PUBLIC_KEY`, `VAPID_PRIVATE_KEY`, `VAPID_SUBJECT` (back-end) | Par de chaves VAPID (base64url; pública 65 bytes com prefixo `0x04`, privada 32 bytes) e assunto (`mailto:` ou `https:`) do Web Push (spec 0020). **Fail-closed:** fora de `Development` o host não sobe sem as três válidas. Gerar um par próprio de produção (nunca reutilizar o de DEV do repositório) e configurar no Render **antes do deploy**. Rotacionar invalida todas as assinaturas (limpar `PushSubscriptions`). |
| `Push:AllowedEndpointHosts` (back-end; lista, opcional) | Substitui a allowlist padrão de hosts de serviço de push (fcm.googleapis.com, push.services.mozilla.com, notify.windows.com, web.push.apple.com); cada entrada é um nome DNS (sem IP/curinga). |
| `Notifications:PushBatchSize` (back-end; int, default `20`) | Itens reivindicados por rodada do `SendNotificationPushesJob`. |
| `Notifications:PushMaxAgeHours` (back-end; int, default `6`) | Idade máxima de um push `Pending`; acima disso (e para lembrete de ocorrência já iniciada) vira `Skipped`. |
| `RateLimiting:PushSubscriptions:PermitLimit` (back-end; int, default `20`) | Limite por usuário da política `PushSubscriptions` (`PUT`/`DELETE` de assinatura). |
| `RateLimiting:ReviewMutations:PermitLimit` (back-end; int, default `10`) | Limite por usuário, por minuto, da política `ReviewMutations` (`POST` de avaliação; `429` ao exceder). |
| `RateLimiting:PlayerStatistics:PermitLimit` (back-end; int, default `30`) | Limite por usuário, por minuto, da política `PlayerStatistics` (`GET /api/v1/users/{id}/statistics`; `429` ao exceder). |
| `RateLimiting:Badges:PermitLimit` (back-end; int, default `30`) | Limite por usuário, por minuto, da política `Badges` (`GET /api/v1/me/badges`, que avalia e concede emblemas; `429` ao exceder). |
| `RateLimiting:GroupMatchInvites:PermitLimit` (back-end; int, default `5`) | Limite por usuário, por minuto, da política `GroupMatchInvites` (`POST /api/v1/matches/{id}/group-invites`, que cria até 49 reservas; `429` ao exceder). Spec 0025. Sem migration. |
| `RateLimiting:ChatMessages:PermitLimit` (back-end; int, default `20`) | Limite por usuário, por minuto, da política `ChatMessages` (`POST /api/v1/matches/{id}/occurrences/{occurrenceId}/chat`; `429` ao exceder). |
| `RateLimiting:ChatReads:PermitLimit` (back-end; int, default `60`) | Limite por usuário, por minuto, da política `ChatReads` (`GET` do chat, usado pelo polling de ~10 s; `429` ao exceder). |
| `RateLimiting:DmMessages:PermitLimit` (back-end; int, default `20`) | Limite por usuário, por minuto, do envio de mensagem direta (`POST /api/v1/conversations/{id}/messages`; `429` ao exceder). |
| `RateLimiting:DmReads:PermitLimit` (back-end; int, default `60`) | Limite por usuário, por minuto, de lista e leitura de conversas (polling de ~10 s). |
| `RateLimiting:DmActions:PermitLimit` (back-end; int, default `10`) | Limite por usuário, por minuto, de iniciar conversa, bloquear/desbloquear e denunciar. |
| `RateLimiting:SubscriptionActions:PermitLimit` (back-end; int, default `10`) | Limite por usuário, por minuto, de assinar e cancelar a assinatura do organizador (spec 0029). |
| `RateLimiting:BillingWebhook:PermitLimit` (back-end; int, default `120`) | Limite por IP, por minuto, do webhook do gateway de cobrança (spec 0029). |
| `RateLimiting:ImageUploads:PermitLimit` (back-end; int, default `10`) | Limite por usuário, por minuto, do upload/remoção de capa (spec 0015). |
| `RateLimiting:PlaceLookups:PermitLimit` (back-end; int, default `10`) | Limite por usuário, por minuto, das consultas de local no Google Places (spec 0015; protege a cota paga). |
| `RateLimiting:PlaceImage:PermitLimit` (back-end; int, default `60`) | Limite, por minuto, de `GET .../place-image` (spec 0015). |
| `RateLimiting:LocationSearch:PermitLimit` (back-end; int) | Limite da busca manual de local (`POST /api/v1/matches/search-location`, spec 0008; protege a cota do Google Geocoding). |
| `Push:DevVapidPublicKey` / `Push:DevVapidPrivateKey` (back-end; só `Development`, em `appsettings.Development.json`) | Par VAPID de desenvolvimento, **nunca usado fora de `Development`**. Em produção gere um par próprio (`VAPID_*`). |
| `RateLimiting:GroupInvites:PermitLimit` (back-end; int, default `5`) | Limite por usuário, por minuto, da política `GroupInvites` (`POST /api/v1/groups/{id}/invitations`; `429` ao exceder). |
| `JWT_SIGNING_KEY` (back-end) | Chave simétrica (HS256) de assinatura do access token JWT (spec 0003, ADR 0009). Fail-closed: fora de `Development`, ausente ou com menos de 256 bits (`Encoding.UTF8.GetByteCount`) impede o host de subir — mesmo padrão do `RESEND_API_KEY` |
| `API_ORIGIN` (front-end; server-only, **nunca** `NEXT_PUBLIC_*`; default `http://localhost:5047` em dev) | Destino do rewrite do Next.js (`next.config.ts`) para `/api/v1/auth/:path*` — faz login/refresh/logout/`me` parecerem mesma origem do navegador (spec 0003, ADR 0009), eliminando o cookie cross-site. **Desde a spec 0009** também é lida em runtime de servidor pelo `generateMetadata` de `/matches/[id]` para chamar `GET {API_ORIGIN}/api/v1/matches/{id}/preview` (anônimo, cacheado por minutos); em produção precisa apontar para o back real |
| `SITE_URL` (front-end; server-only, **nunca** `NEXT_PUBLIC_*`; default `http://localhost:3000` em dev) | Origem pública do front, usada pelo `generateMetadata` de `/matches/[id]` (spec 0009) para montar `metadataBase`, `og:url` e `og:image` como URLs absolutas (bots de preview exigem). Em produção, definir como a URL real do site (Vercel) |
| `RateLimiting:AuthEndpoints:PermitLimit` / `RateLimiting:SessionMaintenance:PermitLimit` (back-end; int) | Limite das duas policies de rate limit (spec 0003) — `appsettings.Development.json` sobrescreve para valores altos; produção usa o default restritivo (ver `API.md`) |
| `RateLimiting:MatchMutations:PermitLimit` (back-end; int) | Limite da policy de rate limit de `POST`/`PATCH /api/v1/matches` (spec 0006, protege a cota paga do Google Maps) — mesmo padrão de sobrescrita em `appsettings.Development.json` (ver `API.md`) |
| `RateLimiting:PublicMatchList:PermitLimit` (back-end; int, default `60`/min por IP) | Limite da policy `PublicMatchList` de `GET /api/v1/matches` (spec 0031), **só para requisições anônimas** (o logado não é limitado); token inválido consome a cota do IP. `appsettings.Development.json` usa `1000` (testes e E2E vêm do mesmo IP). Atrás de Vercel/Render o IP vem de `X-Forwarded-For` (ver risco em `SECURITY.md`). Sem migration. |
| `RateLimiting:MatchPreview:PermitLimit` (back-end; int, default `300`/min por IP) | Limite da policy de `GET /api/v1/matches/{id}/preview` (spec 0009, anônimo) — `appsettings.Development.json` usa `1000`; ver `API.md` |
| `ForwardedHeaders:ForwardLimit` (back-end; int, default `2`) | Quantos hops de `X-Forwarded-For` o `ForwardedHeadersMiddleware` processa — `2` é o melhor palpite considerando o rewrite do Vercel na frente do Render (um hop a mais que o default `1` da spec 0002); configurável para ajustar sem redeploy de código quando o comportamento real do Render/Vercel for confirmado (dívida aceita, ver ADR 0009) |

> **Checklist de deploy (spec 0019):** antes de subir o código, conferir `FRONTEND_URL` no Render: `https`, sem barra final, sem query e sem fragmento. O CORS aceitava barra final; a regra nova derruba o host (fail-closed) se ela existir.

Nenhum valor real aparece neste documento nem é commitado (ver `SECURITY.md`).

## Portas e serviços

Resolvido na spec de fundação:

- Front-end: `3000` (`next dev`).
- Back-end: `5047` (`dotnet run --project src/Api`, perfil `http` de `launchSettings.json`; perfil `https` também disponível, em `7071`).
- Banco: `5432` (Postgres+PostGIS local via Docker, `docker-compose.yml` na raiz).

## Backup e rollback

- **Rollback de aplicação:** revert do commit + redeploy automático (acima).
- **Backup de banco:** ⚠ A DEFINIR — depende da política de backup do plano Supabase usado — dono: Bruno, a confirmar ao provisionar o projeto.
- **Migration `AddMatchReservations` (spec 0010):** cria `MatchReservations`, a coluna `MatchOccurrences.ConfirmedCount` com `CHECK`, índices e faz o backfill das reservas dos organizadores. Nenhum código do projeto chama `Database.Migrate()`/`EnsureCreated()` em tempo de execução (comentário em `ci.yml`); o CI aplica as migrations só no banco do job de testes (`dotnet ef database update --project Api`), então em produção ela precisa ser aplicada **manualmente** pelo mesmo comando. O backfill é idempotente, mas o `Down` da migration **apaga a tabela `MatchReservations` inteira**: depois de haver uso real, só com confirmação explícita do responsável. Como o backup de produção é A DEFINIR, aplicar essa migration em produção sem backup definido é um risco aberto, registrado aqui para o Bruno decidir antes. **Ordem de deploy:** aplicar a migration e fazer o deploy do código imediatamente em seguida; depois reexecutar `MatchReservationBackfill.Sql` (idempotente) para cobrir partidas criadas pelo código antigo no intervalo entre os dois passos. Deploy do código **antes** da migration causa `500` em tudo que lê `ConfirmedCount` (a coluna ainda não existe).
- **Migration `AddNotifications` (spec 0018, ADR 0019):** cria a tabela `Notifications` (FK `Restrict` para `AspNetUsers`, três índices), aditiva, sem backfill. **Ordem de deploy: aplicar a migration em produção ANTES do merge** (o deploy do código é automático a cada merge na `main`; com o código novo e sem a tabela, toda ação que publica notificação — solicitar, aprovar, rejeitar, cancelar, remover e convidar reserva; editar e cancelar partida, ocorrência e série — falha com `500`, porque o `INSERT` faz parte da transação). O `Down` apaga a tabela **com notificações reais**: só rodar com confirmação explícita (`RULES.md` §7). **Rollback preferido:** reverter o commit (revert + redeploy) e **manter a tabela** (inofensiva sem o código); depois **remover o job recorrente `match-reminders` do storage do Hangfire** (sem o código, ele falharia a cada 10 min por não resolver a classe). Em dev/CI: `dotnet ef database update --project Api` aplica a migration (o CI já aplica no banco do job de testes).
- **Migration `AddNotificationEmailOutbox` (spec 0019, ADR 0020):** adiciona a `Notifications` as colunas `EmailStatus`, `EmailAttempts` (`smallint NOT NULL DEFAULT 0`), `EmailClaimedAt`, `EmailNextAttemptAt`, `EmailSentAt` (`timestamptz NULL`) e o índice parcial `IX_Notifications_EmailOutbox`; aditiva, **sem backfill** (linhas existentes ficam `0 = None`, nenhum e-mail retroativo). **Ordem de deploy: aplicar a migration em produção ANTES do deploy do código** (o código novo lê e grava as colunas; sem elas, toda ação que publica notificação e o job falham). **Rollback preferido:** reverter o código e manter as colunas; depois remover o recorrente `notification-emails` do storage do Hangfire. `Down` só remove colunas de controle (perde o histórico de envio): confirmar antes (`RULES.md` §7). Requisitos de ambiente novos: `FRONTEND_URL` https (acima); `RESEND_API_KEY` já era exigida.
- **Job recorrente `notification-emails` (spec 0019):** `SendNotificationEmailsJob`, id `notification-emails`, `Cron.Minutely()`, registrado em `Program.cs` **só com `Hangfire:StartServer` ligado**; `[AutomaticRetry(Attempts = 0)]` (o outbox faz o retry). **Hibernação do Render free (ADR 0005):** dormindo, o job não roda; **e-mails e lembretes atrasam** (e, após `EmailMaxAgeHours`, viram `Skipped`). Mesmas opções do lembrete (aceitar, ping externo a cada 1-10 min, instância paga); decisão de Bruno, não bloqueante.
- **Migration `AddPushNotifications` (spec 0020, ADR 0024):** cria `PushSubscriptions` e adiciona as colunas `Push*` e o índice parcial `IX_Notifications_PushOutbox` a `Notifications`; aditiva, sem backfill. **Aplicar em produção antes do deploy**, junto com as variáveis `VAPID_*` (fail-closed).
- **Job recorrente `notification-pushes` (spec 0020):** `SendNotificationPushesJob`, `Cron.Minutely()`, registrado em `Program.cs` quando o servidor Hangfire está ligado (mesmo padrão do `notification-emails`).
- **Migration `AddReviews` (spec 0021, ADR 0025):** cria a tabela `Reviews` (índice único `(OccurrenceId, AuthorId)`, check de nota 1–5, FKs `Restrict`); aditiva, sem backfill. Aplicar antes do deploy.
- **Migration `AddUserBadges` (spec 0023, ADR 0027):** cria a tabela `UserBadges` (índice único `(UserId, BadgeId)`, FK `Restrict` para `AspNetUsers`); aditiva, sem backfill. **Aplicar em produção ANTES do deploy** (`dotnet ef database update --project Api`): com o código novo e sem a tabela, `GET /api/v1/me/badges` falha com `500`. Rollback preferido: reverter o código e manter a tabela. O `Down` apaga a tabela com os emblemas reais: só com confirmação explícita.
- **Migration `AddGroups` (spec 0024, ADR 0028):** cria `Groups` e `GroupMembers` (índice único `(GroupId, UserId)`, FKs `Restrict` para `AspNetUsers`, `Cascade` de membros para o grupo); aditiva, sem backfill. **Aplicar em produção ANTES do deploy:** sem as tabelas, os endpoints de grupos e a leitura de notificações de grupo falham com `500`. O `Down` apaga os grupos reais: só com confirmação explícita.
- **Migration `AddChat` (spec 0026, ADR 0030):** cria `ChatMessages` (`Id` `bigint` identity, índice `(OccurrenceId, Id)`) e `ChatReadStates` (PK `(OccurrenceId, UserId)`); FKs `Cascade` para `MatchOccurrences` e `Restrict` para `AspNetUsers`; aditiva, sem backfill. **Aplicar em produção antes do deploy do back-end**; o `Down` apaga as mensagens.
- **Migration `AddDirectMessages` (spec 0027, ADR 0031):** cria `Conversations` (par ordenado com `CHECK` e índice único), `ConversationMessages`, `ConversationReadStates`, `UserBlocks` e `UserReports`; FKs `Restrict` para `AspNetUsers` e `Cascade` de mensagens/estados para a conversa; aditiva, sem backfill. **Aplicar em produção antes do deploy do back-end**; o `Down` apaga as tabelas.
- **Migration `AddReservationPaymentStatus` (spec 0028, ADR 0032):** adiciona `PaymentStatus` (`varchar(10)`, `NOT NULL`, default `'Pending'`) e `PaymentUpdatedAt` (nulo) a `MatchReservations`; aditiva, as linhas existentes ficam `Pending`. **Aplicar em produção antes do deploy do back-end** (o código novo lê a coluna); o `Down` remove as colunas e perde o registro.
- **Migration `AddOrganizerSubscriptions` (spec 0029, ADR 0033):** cria `OrganizerSubscriptions` (índices únicos em `UserId` e `GatewaySubscriptionId`, FK `Restrict` para `AspNetUsers`) e `BillingWebhookEvents`; aditiva, sem backfill. **Aplicar em produção ANTES do deploy.** Com `Billing:Provider=None` (padrão) nada muda para o usuário. **Rollback:** reverter o código; as tabelas podem ficar.
- **Variáveis da cobrança (spec 0029):** `Billing:Provider` (`None` padrão; `Fake` só em `Development`; `Stripe` ainda não implementado — a subida falha), `Billing:WebhookSecret` (obrigatória com provedor ligado), `Billing:PlanPriceLabel` (texto do preço na tela; sem valor no código), `Billing:GraceDays` (padrão 3), `Billing:FreeActiveMatchLimit` (padrão 3). **Produção fica com `None` até existir um adaptador real de pagamento** (spec seguinte). Job recorrente `reconcile-subscriptions` (`7 * * * *`, só com `Hangfire:StartServer` ligado e a cobrança ligada).

- **Job recorrente `match-reminders` (spec 0018):** `SendMatchRemindersJob`, id `match-reminders`, cron `*/10 * * * *`, registrado em `Program.cs` **só quando `Hangfire:StartServer` está ligado** (os testes de integração usam `false` e nunca tocam o storage do Hangfire para isso). Idempotente no banco (índice único parcial + `ON CONFLICT DO NOTHING`), seguro com mais de um servidor. Sem dashboard do Hangfire. **Risco de hibernação (ADR 0005):** o Render free hiberna sem tráfego e, dormindo, o servidor Hangfire não roda, então o lembrete pode atrasar ou não sair. Opções: (a) aceitar agora (recomendado), (b) ping externo gratuito a cada 10 min ao provisionar produção, (c) instância paga sem hibernação. Decisão de Bruno, não bloqueante.

## Onde obter chaves e conexões (provisionamento manual)

Nenhum valor real mora no repositório. Cada item abaixo é configurado no painel do serviço de hospedagem (back-end no **Render**, front-end na **Vercel**) ou, localmente, por `dotnet user-secrets`/variável de ambiente. Valores de desenvolvimento (`docker-compose.yml`, `appsettings.Development.json`) não são segredos.

| O que | Onde obter | Onde configurar |
|---|---|---|
| `ConnectionStrings__Fecha11Db` | Supabase → projeto → *Connect* / *Project Settings → Database* (use o pooler de transação ou a conexão direta; PostGIS: `create extension postgis`). Local: `docker compose up -d` | Render (back); migrations aplicadas à mão **antes** do deploy (`dotnet ef database update --project Api`) |
| `JWT_SIGNING_KEY` | Você gera: ≥ 256 bits aleatórios (ex.: `openssl rand -base64 48`); guarde em gerenciador de senhas | Render |
| `RESEND_API_KEY` | resend.com → *API Keys*; antes, *Domains* → adicionar e verificar `fecha11.app` (DNS SPF/DKIM) para enviar de `notificacoes@fecha11.app` | Render |
| `GOOGLE_MAPS_API_KEY` | Google Cloud Console → *APIs & Services* → habilitar **Geocoding API** e **Places API (New)** → *Credentials → Create API key*; restrinja por API e defina teto de gasto/cota diária (P-4) | Render |
| `SUPABASE_URL`, `SUPABASE_STORAGE_KEY`, `SUPABASE_STORAGE_BUCKET` | Supabase → *Project Settings → API* (URL e chave `service_role`, só no back, nunca no front); *Storage* → criar o bucket **público de leitura** | Render |
| `VAPID_PUBLIC_KEY`, `VAPID_PRIVATE_KEY`, `VAPID_SUBJECT` | Você gera um par próprio de produção (ex.: `npx web-push generate-vapid-keys`); assunto `mailto:` ou `https:`; não reutilize o par de dev | Render |
| `FRONTEND_URL` | URL pública do front (https, sem barra final) | Render |
| `NEXT_PUBLIC_API_URL`, `API_ORIGIN`, `SITE_URL` | URLs públicas do back (Render) e do front (Vercel) | Vercel |
| `NEXT_PUBLIC_MAP_STYLE_URL` (+ `_DARK`) | Estilo do provedor de tiles (OpenFreeMap, sem chave; confirmar termos e estilo escuro) | Vercel |
| `Billing__Provider` | Deixe `None` em produção. Futuro adaptador Stripe: dashboard.stripe.com → *Developers → API keys* e *Webhooks* (endpoint `/api/v1/billing/webhook`, segredo de assinatura em `Billing__WebhookSecret`) | Render |
| Segredos do CI | O workflow usa só o service container Postgres; não há segredo de produção no GitHub Actions | — |

## Custos conhecidos

Todos os serviços (Vercel, Render, Supabase, Resend) operam em **free tier** no MVP (decidido, orçamento zero). Limitação conhecida: Render free tier hiberna após inatividade, podendo gerar uma primeira resposta lenta — aceito conscientemente para o estágio do MVP (ver `ADR 0005`).

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| Dois ambientes (Local + Produção, sem staging) | decidido | Rodada de qualidade/operação, 2026-12-04 | Define o pipeline de CI/CD | — |
| Deploy automático + rollback por revert | decidido | Rodada de qualidade/operação, 2026-12-04 | Define a operação do dia a dia | — |
| Tudo em free tier (Vercel + Render + Supabase + Resend) | decidido | ADR 0005 | Custos zero no MVP, com a limitação de hibernação do Render | — |
| Ferramenta de CI exata (GitHub Actions) | decidido | Spec de fundação, Fatia 4 (CI), 2026-12-05 | Gates 1–6 rodando em `.github/workflows/ci.yml` (ver `QA.md`) | — |
| Banco local de desenvolvimento (Postgres+PostGIS via Docker) | decidido | Spec de fundação, Fatia 2, 2026-12-05 | `docker-compose.yml` na raiz; porta `5432` | — |
| Portas locais (front `3000`, back `5047`) | decidido | Spec de fundação, Fatia 1/2, 2026-12-05 | Confirmado em `package.json`/`launchSettings.json` | — |
| Infra como código (arquivos versionados) | A DEFINIR | Não decidido, não bloqueante | Baixo | Bruno |
| Política de backup do banco | A DEFINIR | Depende do plano Supabase | Médio, revisitar antes de usuários reais | Bruno |
| Migration `AddMatchReservations` aplicada manualmente em produção; `Down` destrutivo após uso real; backup de produção continua A DEFINIR | registrado | Spec `0010-reservation-request-auto-approval-capacity`, 2026-12-07 | Risco operacional na primeira aplicação em produção | Bruno |
| Migration `AddNotifications` aplicada manualmente em produção antes do merge; `Down` destrutivo após uso real; rollback = reverter código e manter a tabela, removendo o recorrente `match-reminders` do Hangfire | registrado | Spec `0018-in-app-notifications`, 2026-12-11 (ADR 0019, aceito) | Código antes da migration derruba as ações que publicam notificação (500) | Bruno |
| Migration `AddNotificationEmailOutbox` aplicada manualmente em produção ANTES do deploy; sem backfill; `FRONTEND_URL` https obrigatória fora de `Development`; e-mails dependem do Hangfire acordado e do domínio `fecha11.app` verificado no Resend | registrado | Spec `0019-email-notifications`, ADR 0020, 2026-12-11 | Deploy fora de ordem quebra toda ação que notifica; sem domínio verificado nenhum e-mail real sai | Bruno |
| Lembrete de partida depende do servidor Hangfire acordado (hibernação do Render free) | registrado; opções (a) aceitar, (b) ping externo, (c) instância paga; recomendação (a) | Spec `0018-in-app-notifications`, 2026-12-11 (ADR 0019 item 10) | Lembrete pode atrasar ou não sair em hibernação | Bruno |
