# Integrações — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** parcialmente implementado — geocodificação de endereço via Google Maps (spec `0006-match-creation`) já existe de verdade; busca manual de local, distância/raio e imagens via Google Places continuam sendo o alvo.
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 (seção de geocodificação atualizada em 2026-12-06 após a implementação da spec 0006)

## Google Maps Platform

- **Propósito:** geocodificação de endereço (**implementado, spec 0006**, na criação/edição de partida — `IAddressGeocoder`), busca manual de local (quando a localização por GPS é negada), consultas de distância/raio (junto com PostGIS), imagens de local via Google Places para a capa da partida quando o organizador não envia uma própria. Os três últimos continuam alvo (spec de descoberta, P1).
- **Autenticação:** chave de API na variável de ambiente `GOOGLE_MAPS_API_KEY`, enviada na **query string** da chamada ao Google (não num header) — o back lê a chave uma vez no startup (`GoogleMapsGeocodingOptions`, singleton) e a injeta no cliente. **Fora de `Development`, a ausência de `GOOGLE_MAPS_API_KEY` faz o host falhar ao subir** (fail-fast, mesmo padrão de `RESEND_API_KEY`/`JWT_SIGNING_KEY`) — nunca degrada silenciosamente para uma geocodificação que não funciona.
- **Limites:** ⚠ A DEFINIR: cota de requisições do plano gratuito/pago do Google Maps Platform — impacto: afeta o volume de criações/edições de partida suportado — dono: Bruno, a confirmar ao provisionar a chave. Mitigado parcialmente por rate limit próprio no nosso lado (`MatchMutations`, ver `API.md`).
- **Timeout/retry (decidido, spec 0006):** timeout de **5 segundos** (`HttpClient.Timeout`), **sem retry automático** — geocodificação é uma consulta sem efeito colateral (idempotente), então uma falha simplesmente devolve um erro imediato ao organizador (ver split 400/503 abaixo) em vez de reenfileirar; não há como criar a partida "depois" de a geocodificação funcionar, porque `Coordinates` é obrigatório antes de persistir.
- **Idempotência:** geocodificação é uma consulta, sem efeito colateral — idempotente por natureza.
- **Falha e fallback (ajustado, spec 0006):** na criação/edição de partida, **não há** fallback de busca manual ainda — isso fica para a spec de descoberta (P1). A chamada ao Google mapeia dois tipos de falha, nunca confundidos entre si: endereço sem resultado (`ZERO_RESULTS`) devolve `400 address-not-geocoded` ao organizador, pedindo para revisar o endereço; falha do serviço (`REQUEST_DENIED`, `OVER_QUERY_LIMIT`, `UNKNOWN_ERROR`, erro 5xx ou timeout) devolve `503 geocoding-unavailable`, para não fazer o organizador reescrever um endereço que já estava correto. Em `Development`/testes, um `FakeAddressGeocoder` (coordenada fixa determinística) substitui a chamada real, sem exigir `GOOGLE_MAPS_API_KEY` local. Se não houver imagem do Google Places disponível (alvo, não implementado), usar imagem de fallback da marca (PRD §3.12) — já é o comportamento de capa da spec 0006 (sempre fallback, nunca Google Places ainda).
- **Dados trocados e PII:** endereço buscado (do organizador, ao criar/editar a partida) é enviado ao Google para geocodificação — não é PII do organizador (é o local do evento), mas ainda assim um dado trocado com terceiro. **Nunca logar** a URL completa da chamada (contém endereço + chave na query string) nem o endereço em texto livre — falha de geocodificação só loga o nome da integração (`"Google Maps Geocoding"`) e o tipo de falha (`status` da resposta, ou `"timeout"`). Respeitar os termos do Google Maps Platform quanto a atribuição e políticas de armazenamento de imagem (PRD §3.12).
- **Dono:** Bruno.

## Resend

- **Propósito:** e-mail transacional — verificação de e-mail, recuperação de senha, notificações (reserva recebida/aprovada/rejeitada/cancelada, partida atualizada/cancelada, lembrete de partida, vaga de lista de espera disponível).
- **Autenticação:** chave de API (variável de ambiente `RESEND_API_KEY`, sem seção aninhada).
- **Limites:** free tier do Resend — ⚠ A DEFINIR: limite exato de envios/mês — impacto: pode exigir upgrade se o volume de notificações crescer — dono: Bruno, a confirmar ao provisionar a conta.
- **Timeout/retry:** envio de e-mail é assíncrono via Hangfire (storage Postgres, `Hangfire.PostgreSql`); falha de envio é reenfileirada automaticamente, `[AutomaticRetry(Attempts = 3)]` (decidido na spec `0002-user-registration-email-verification`, aplicado primeiro ao e-mail de verificação — vale como padrão para as demais notificações transacionais, salvo exceção registrada por spec futura).
- **Idempotência:** cada job de notificação é identificado pelo evento que o originou, para não duplicar e-mail em caso de retry.
- **Ambiente de desenvolvimento/testes (`Development`):** sem `RESEND_API_KEY` provisionada, um sender fake em memória substitui o `ResendVerificationEmailSender` (`IVerificationEmailSender`, módulo Identity) — guarda o último "e-mail enviado" por destinatário e o expõe via `GET /api/v1/dev/last-email?to=` (minimal API mapeada só em `Development`, nunca em produção). **Fora de `Development`, a ausência de `RESEND_API_KEY` faz o host falhar ao subir** (fail-fast) — nunca degrada silenciosamente para um envio que não funciona. Ver `.adrs/0008-identity-e-persistencia-entre-modulos.md`.
- **Falha e fallback:** notificação in-app não depende do e-mail — se o e-mail falhar, a notificação in-app ainda existe (dois canais independentes, PRD §3.14).
- **Dados trocados e PII:** e-mail do destinatário, nome de exibição, conteúdo da notificação (nunca dados sensíveis como endereço completo).
- **Dono:** Bruno.

## Supabase Storage

- **Propósito:** upload e armazenamento de imagens de capa de partida enviadas pelo organizador (S3-compatível).
- **Autenticação:** chave de serviço do Supabase (variável de ambiente).
- **Limites:** free tier do Supabase — ⚠ A DEFINIR: limite de armazenamento/transferência — impacto: pode exigir upgrade com volume real de imagens — dono: Bruno, a confirmar ao provisionar o projeto Supabase.
- **Timeout/retry:** ⚠ A DEFINIR — dono: Bruno, spec de upload de imagens (P1).
- **Idempotência:** upload gera um identificador único por imagem; reenvio não sobrescreve silenciosamente uma imagem existente sem o usuário escolher substituir.
- **Falha e fallback:** se não houver imagem (nem própria, nem do Google Places), usar imagem de fallback da marca (PRD §3.12).
- **Dados trocados e PII:** só a imagem em si; nenhum dado pessoal estruturado trafega nessa integração.
- **Dono:** Bruno.

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| As 3 integrações (Google Maps, Resend, Supabase Storage) | decidido | PRD + rodadas de stack, 2026-12-04 | Define as specs de descoberta, notificações e upload de imagens | — |
| Cotas/limites exatos de cada provedor free tier | A DEFINIR | Dependem do provisionamento real | Pode afetar volume suportado antes de upgrade | Bruno |
| Política de timeout/retry por integração | parcialmente decidido | Resend: `[AutomaticRetry(Attempts = 3)]` via Hangfire, decidido na spec `0002-user-registration-email-verification`. Google Maps (geocodificação): 5s, sem retry, decidido e implementado na spec `0006-match-creation`. Supabase Storage: A DEFINIR | Detalhar Supabase na spec de upload de imagens (P1) | Bruno |
