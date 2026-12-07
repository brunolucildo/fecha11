# Integrações — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** parcialmente implementado — geocodificação de endereço (spec `0006-match-creation`) e busca manual de local/distância/raio via PostGIS (spec `0008-location-discovery-filters`) já existem de verdade; só imagens de local via Google Places continuam sendo o alvo.
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 (seção de geocodificação atualizada em 2026-12-06 após a implementação da spec 0006; busca manual de local/distância/raio e PII em trânsito atualizados em 2026-12-07 após a implementação da spec 0008)

## Google Maps Platform

- **Propósito:** geocodificação de endereço (**implementado, spec 0006**, na criação/edição de partida — `IAddressGeocoder.GeocodeAsync`); busca manual de local via texto livre (**implementado, spec 0008**, `IAddressGeocoder.GeocodeFreeTextAsync`, usada quando a localização por GPS é negada/indisponível ou a qualquer momento, `POST /api/v1/matches/search-location`) e consultas de distância/raio (**implementado, spec 0008**, junto com PostGIS — `IsWithinDistance`/`.Distance` sobre `MatchLocation.Coordinates`, ver `DATA.md`/`ARCHITECTURE.md`). Imagens de local via Google Places para a capa da partida quando o organizador não envia uma própria continuam **alvo** (P1).
- **Autenticação:** chave de API na variável de ambiente `GOOGLE_MAPS_API_KEY`, enviada na **query string** da chamada ao Google (não num header) — o back lê a chave uma vez no startup (`GoogleMapsGeocodingOptions`, singleton) e a injeta no cliente. **Fora de `Development`, a ausência de `GOOGLE_MAPS_API_KEY` faz o host falhar ao subir** (fail-fast, mesmo padrão de `RESEND_API_KEY`/`JWT_SIGNING_KEY`) — nunca degrada silenciosamente para uma geocodificação que não funciona.
- **Limites:** ⚠ A DEFINIR: cota de requisições do plano gratuito/pago do Google Maps Platform — impacto: afeta o volume de criações/edições de partida e de buscas manuais de local suportado — dono: Bruno, a confirmar ao provisionar a chave. Mitigado parcialmente por rate limit próprio no nosso lado (`MatchMutations` para criação/edição, `LocationSearch` para busca manual de local, spec 0008 — ver `API.md`).
- **Timeout/retry (decidido, spec 0006, reaproveitado pela spec 0008):** timeout de **5 segundos** (`HttpClient.Timeout`), **sem retry automático** — geocodificação é uma consulta sem efeito colateral (idempotente), então uma falha simplesmente devolve um erro imediato (ver split 400/503 abaixo) em vez de reenfileirar; `GeocodeFreeTextAsync` (busca manual, 0008) reaproveita o mesmo helper privado de mapeamento `OK`/`ZERO_RESULTS`/exceção de `GeocodeAsync` em `GoogleMapsAddressGeocoder`, em vez de duplicar a lógica.
- **Idempotência:** geocodificação é uma consulta, sem efeito colateral — idempotente por natureza.
- **Falha e fallback (spec 0006, estendido pela spec 0008):** na criação/edição de partida **não há** fallback de busca manual (não se aplica — o endereço ali é o do evento, obrigatório). Na busca de partidas (`/explorar`, spec 0008), a busca manual por endereço **é** o próprio fallback quando a geolocalização do navegador é negada/indisponível (sempre disponível, não só nesse caso). Em ambos os casos, a chamada ao Google mapeia dois tipos de falha, nunca confundidos entre si: endereço sem resultado (`ZERO_RESULTS`) devolve `400 address-not-geocoded`, pedindo para revisar o endereço; falha do serviço (`REQUEST_DENIED`, `OVER_QUERY_LIMIT`, `UNKNOWN_ERROR`, erro 5xx ou timeout) devolve `503 geocoding-unavailable`. Em `Development`/testes, um `FakeAddressGeocoder` (coordenada fixa determinística, `FixedResult`, sem mudança de comportamento entre `GeocodeAsync`/`GeocodeFreeTextAsync`) substitui a chamada real, sem exigir `GOOGLE_MAPS_API_KEY` local — consequência aceita: o E2E de descoberta (spec 0008) não prova visualmente que o raio exclui partidas distantes nem que a ordenação por distância reflete distâncias diferentes (toda partida semeada via API cai no mesmo ponto fixo); essa prova geográfica é feita nos testes de integração, com coordenadas conhecidas inseridas diretamente via `DbContext`. Se não houver imagem do Google Places disponível (alvo, não implementado), usar imagem de fallback da marca (PRD §3.12) — já é o comportamento de capa desde a spec 0006 (sempre fallback, nunca Google Places ainda).
- **Dados trocados e PII:** endereço buscado (do organizador, ao criar/editar a partida) é enviado ao Google para geocodificação — não é PII do organizador (é o local do evento), mas ainda assim um dado trocado com terceiro. **Diferente é o endereço buscado manualmente na busca de partidas** (spec 0008, `POST /api/v1/matches/search-location`): pode ser o próprio endereço residencial do usuário que está procurando (PII dele, não do evento) — por isso esse endpoint é `POST` com corpo, nunca `GET`+query string; a coordenada resolvida **nunca é persistida** (vive só na sessão de busca do navegador, ver `SECURITY.md`), e o front a arredonda a 3 casas decimais (~110 m de imprecisão) antes de reusá-la nas chamadas seguintes a `GET /api/v1/matches` — mitiga vazamento de precisão em log de infraestrutura (Vercel/Render), não é um dado sensível armazenado. **Nunca logar** a URL completa de nenhuma das duas chamadas (contém endereço + chave na query string) nem o endereço em texto livre — falha de geocodificação só loga o nome da integração (`"Google Maps Geocoding"`) e o tipo de falha (`status` da resposta, ou `"timeout"`). Respeitar os termos do Google Maps Platform quanto a atribuição e políticas de armazenamento de imagem (PRD §3.12).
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
| Política de timeout/retry por integração | parcialmente decidido | Resend: `[AutomaticRetry(Attempts = 3)]` via Hangfire, decidido na spec `0002-user-registration-email-verification`. Google Maps (geocodificação): 5s, sem retry, decidido e implementado na spec `0006-match-creation`, reaproveitado pela spec `0008-location-discovery-filters`. Supabase Storage: A DEFINIR | Detalhar Supabase na spec de upload de imagens (P1) | Bruno |
| Busca manual de local, raio e distância via Google Maps + PostGIS | decidido e implementado | Spec `0008-location-discovery-filters`, 2026-12-07 | `POST /api/v1/matches/search-location` e os parâmetros de localização de `GET /api/v1/matches`; PII do endereço buscado manualmente nunca persistida | — |
