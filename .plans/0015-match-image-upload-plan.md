# Plano — Match image upload

- **Status:** implementado (Fatias 1–6, 2026-12-12); aguardando só o provisionamento/verificação manual (Bruno) e o PR. Histórico: revisado (1ª revisão do Advisor: **REPROVADO**, 3 bloqueantes e 10 importantes; todos incorporados nesta versão, verificados no código; sem 2ª revisão). Decisões do Bruno de 2026-12-12 incorporadas.
- **Slug:** match-image-upload
- **Spec:** `.specs/0015-match-image-upload.md`
- **Data:** 2026-12-12
- **Branch:** `feat/0015-match-image-upload` (a partir da `main` em `17b6497`)

## Contexto

`0006` entregou a capa como constante (`MatchCoverImage.FallbackUrl`), sem coluna. `coverImageUrl` é montado em **quatro** pontos de `MatchesController`: preview (`:73`), `MatchResponse` usado no POST de criação e no PATCH (`:906`), listagem (`:934`) e detalhes (`:976`), cada um alimentado por um use case com projeção própria (`GetMatchPreviewUseCase` com tipo anônimo, `ListMatchesUseCase` com `RawListItem`, `GetMatchDetailsUseCase` com `DetailsRow`). `/me/matches` **não** tem capa e fica fora. O front renderiza `item.coverImageUrl` num `<img>` (`match-card.tsx`, `match-details-view.tsx`; o formulário de criar depende de `MatchResponse`), e a página pública de preview monta `og:image` com `new URL(preview.coverImageUrl, siteUrl)`. O módulo `Media` é um esqueleto vazio.

## Objetivo

Dar ao organizador duas fontes reais de capa — **upload próprio** (Supabase Storage) e **foto do local via Google Places** (só referência, com atribuição, só na tela de detalhes) — mantendo o fallback da marca quando nenhuma é escolhida, e permitindo trocar ou remover depois (R1–R7 da spec).

## Não-objetivos

- Edição/recorte, galeria de várias imagens (spec §8).
- Copiar a foto do Google para o nosso storage; cache de servidor da foto do Google.
- Foto do Google em cards, listagem ou `og:image` (D7).
- Imagem por ocorrência: a capa pertence à `Match` (D6).
- `/me/matches` não ganha capa.

## Usuários e permissões

| Papel                                     | Pode                                                                                                                        |
| ----------------------------------------- | --------------------------------------------------------------------------------------------------------------------------- |
| Organizador da partida, e-mail verificado | Enviar, trocar, remover imagem; buscar e confirmar foto do local                                                            |
| Outro usuário autenticado                 | `403` nos endpoints de gestão (ordem igual à de `UpdateMatch`: `404` → `403` → `409` → `400`)                               |
| Anônimo                                   | `401` em tudo (a classe tem `[Authorize(EmailVerified)]`); preview público continua anônimo e só devolve upload ou fallback |

## Fluxos e estados

- **Upload:** escolher arquivo → validação local (tipo/tamanho) → `POST` multipart com indicador de "enviando…" (sem barra de progresso: `apiFetch` usa `fetch`) → capa atualizada.
- **Foto do local:** "Usar imagem do local" → `POST .../image/place-lookup` → sugestão com foto e atribuição do autor → "Usar esta" confirma (`PUT .../image/place`, com o `selectionToken`) ou "Cancelar".
- **Sem correspondência (R4):** "Não encontramos foto para este local. Envie uma foto sua ou mantenha a imagem padrão."
- **Remover:** volta ao fallback.
- **Criação (R1 "ao criar"):** a partida é criada primeiro (JSON, como hoje); depois o passo opcional "Adicionar capa". Falha da imagem **nunca** desfaz nem bloqueia a partida (R5).
- **Detalhes com capa do Google:** a tela busca `GET .../place-image` depois de carregar; enquanto carrega ou se falhar, mostra o fallback, sem erro visível.
- **Erros:** `400 invalid-image`/`unsupported-image-type`, `413` acima do limite do corpo (mapeado também no front como "arquivo muito grande"), `409 match-cancelled`/`match-ended`/`cover-conflict`, `404`, `429`, `503 image-storage-unavailable`/`place-lookup-unavailable`.

## Requisitos

R1–R7 da spec, mais:

| ID  | Requisito derivado      | Critério                                                                                                                                   |
| --- | ----------------------- | ------------------------------------------------------------------------------------------------------------------------------------------ |
| R8  | Metadados removidos     | JPEG com EXIF/GPS enviado → o arquivo salvo não contém EXIF (teste lê os bytes salvos)                                                     |
| R9  | Validação pelo conteúdo | Extensão/`Content-Type` mentindo (SVG, texto, GIF, WebP animado) → `400`; SVG nunca é aceito                                               |
| R10 | Sem estado quebrado     | Falha do storage ou do banco → a partida mantém a capa anterior e nenhum objeto novo fica órfão (best-effort)                              |
| R11 | Atribuição              | Capa do Google só aparece com a atribuição do autor da **mesma foto** exibida                                                              |
| R12 | Limpeza                 | Troca/remoção apaga o objeto antigo **depois** do commit (best-effort, falha só logada)                                                    |
| R13 | Estados da partida      | Partida cancelada → `409 match-cancelled`; encerrada → `409 match-ended`; com participantes confirmados **pode** trocar (decisão do Bruno) |
| R14 | Preview público seguro  | `GET .../preview` com capa do Google devolve o fallback (nunca a foto sem atribuição)                                                      |

## Contratos de dados

**Colunas novas em `Matches`** (migration; substitui a entidade `MatchImage` prevista em `DATA.md`/`ARCHITECTURE.md`, ver ADR 0023): `CoverImageSource` (`None`/`Upload`/`GooglePlace`, default `None`), `CoverImageKey` (caminho no bucket, só `Upload`), `CoverPlaceId` (só `GooglePlace`; o `place_id` pode ser guardado indefinidamente pelos termos do Google). Nada de foto, `photo.name` ou atribuição do Google persistidos (o nome da foto expira e a atribuição é por foto).

**Respostas.** `coverImageUrl` segue string em `MatchResponse`, listagem, detalhes e preview: `Upload` → URL pública do objeto (`{SUPABASE_URL}/storage/v1/object/public/{bucket}/{chave}`); `None` e `GooglePlace` → fallback atual. Os records `MatchResponse`, `MatchListItem`, `MatchDetails` e `MatchPreview` (e as projeções dos três use cases) carregam `CoverImageSource`/`CoverImageKey` e passam por `CoverImageUrlBuilder`, serviço injetável com a URL base vinda de configuração (não mais constante estática). **Só `MatchDetails`** ganha `coverImageSource` (para o front saber que deve buscar `place-image`).

**Endpoints** (`MatchesController`):

| Verbo e rota                                   | Corpo                               | Sucesso                                                                  | Erros                                                                                                                                                                  |
| ---------------------------------------------- | ----------------------------------- | ------------------------------------------------------------------------ | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `POST /api/v1/matches/{id}/image`              | `multipart/form-data`, campo `file` | `200` com a capa nova (`coverImageUrl`)                                  | `400 invalid-image`/`unsupported-image-type`, `413`, `401`, `403`, `404`, `409 match-cancelled`/`match-ended`/`cover-conflict`, `429`, `503 image-storage-unavailable` |
| `DELETE /api/v1/matches/{id}/image`            | —                                   | `204`                                                                    | `401`, `403`, `404`, `409 match-cancelled`/`match-ended`/`cover-conflict`                                                                                              |
| `POST /api/v1/matches/{id}/image/place-lookup` | — (usa o endereço da partida)       | `200 { photoUri, attributions: [{ displayName, uri }], selectionToken }` | `404 place-image-not-found`, `503 place-lookup-unavailable`, `429`, `401`, `403`, `404`, `409`                                                                         |
| `PUT /api/v1/matches/{id}/image/place`         | `{ selectionToken }`                | `200`                                                                    | `400 invalid-selection` (token de outra partida/usuário ou expirado), `401`, `403`, `404`, `409`, `503`                                                                |
| `GET /api/v1/matches/{id}/place-image`         | —                                   | `200 { photoUri, attributions }`, `Cache-Control: private, max-age=120`  | `404`, `503`, `429`, `401`                                                                                                                                             |

`photoUri` é sempre uma URL temporária do Google, usada só para exibir; nunca gravada. O `selectionToken` é gerado com `ITimeLimitedDataProtector` (chaves de Data Protection já ficam no banco), payload `{matchId, userId, placeId}`, validade de 10 minutos; o `PUT` aceita **só** o token, sem `placeId` vindo do cliente.

## Integrações

- **Contratos em `/Shared`:** `IImageStorage` (`PutAsync`, `DeleteAsync`, `PublicUrl`) e `IImageSanitizer` (valida, reduz e regrava). `Media` implementa; o host registra. `Matches` só enxerga os contratos (ADR 0003: nenhum `ProjectReference` entre módulos).
- **Supabase Storage (REST, sem SDK):** `POST {SUPABASE_URL}/storage/v1/object/{bucket}/{chave}` e `DELETE`, chave de serviço em `Authorization`; bucket público de leitura. Objeto gravado com `cache-control: public, max-age=31536000, immutable` (chave nova a cada upload). Timeout 10 s, **sem retry**. Fail-closed fora de `Development` (`SUPABASE_URL`, `SUPABASE_STORAGE_KEY`, `SUPABASE_STORAGE_BUCKET`). `FakeImageStorage` (em memória) em `Development`/testes, **servido por um endpoint só de Development** `GET /api/v1/dev/images/{*chave}` (mesmo padrão de `/api/v1/dev/last-email`), para a `<img>` carregar no E2E.
- **Google Places (API "New"):** `places:searchText` só com o **endereço** da partida (rua, bairro, cidade, UF; o nome da partida não é nome de estabelecimento), máscara `places.id`; `places/{id}` com `photos` para obter `photos[0]` **e** `authorAttributions` na mesma resposta; `GET /v1/{photo.name}/media?maxWidthPx=800&skipHttpRedirect=true` para a URL temporária. Mesma `GOOGLE_MAPS_API_KEY`. Timeout 5 s, sem retry, `HttpClient` sem seguir redirects, `photoUri` validado (https, host do Google) antes de devolver. O texto do endereço vai para o Google (registrar em `SECURITY.md`). `FakePlaceImageProvider` em `Development`/testes.
- **Imagem (SkiaSharp, decidido):** decodificar já reduzido (`SKCodec` com escala), rejeitar WebP animado/vários frames, limites de dimensão no cabeçalho **antes** de decodificar, regravar em **JPEG** (qualidade 85, lado maior até 1600 px), o que remove o EXIF. `SemaphoreSlim` global (2 concorrentes) e teto de 16 megapixels, por causa dos 512 MB do Render free tier.

## Decisões e premissas

- **D1** — Contratos de imagem em `/Shared`; implementações em `Media`; regra de capa e Places em `Matches`. ADR 0023 registra também a troca da entidade `MatchImage` por colunas em `Matches`.
- **D2** — Criação continua JSON; a imagem é um segundo passo (R5).
- **D3** — Upload: **5 MB**, JPEG/PNG/WebP (Bruno, 2026-12-12). Corpo limitado por `[RequestSizeLimit]`/`[RequestFormLimits]` (~5,5 MB); o `Request.Form` é lido **depois** de `404`/`403`/`409`, não por binding de `IFormFile` antes das checagens. Antiforgery não se aplica (autenticação Bearer).
- **D4** — EXIF removido pela regravação (Bruno, 2026-12-12). Saída **JPEG** (Bruno, 2026-12-12; compatível com preview de link).
- **D5** — Chave `matches/{matchId}/{guid}.jpg`; nome do arquivo do usuário nunca usado nem logado; nunca sobrescreve.
- **D6** — Capa é da `Match` (série inteira). Edição de série/ocorrência não toca nas colunas de capa; teste prova que o `PATCH` as preserva.
- **D7** — Foto do Google **só nos detalhes** (Bruno, 2026-12-12): cards, listagem, preview e `og:image` usam o fallback; a atribuição do autor é exibida junto da foto.
- **D8** — Concorrência: upload → `UPDATE ... WHERE CoverImageKey IS NOT DISTINCT FROM @anterior`; 0 linhas → apaga o objeto novo e `409 cover-conflict`; falha de banco → apaga o objeto novo; objeto antigo só é apagado depois do commit. Não usa o lock de ocorrências (ADR 0017).
- **D9** — Estados (R13): `409 match-cancelled` e `409 match-ended`; confirmados não bloqueiam (Bruno, 2026-12-12).
- **D10** — Rate limit por usuário: `ImageUploads` (10/min), `PlaceLookups` (10/min), `PlaceImage` (60/min), no molde de `RateLimiterPolicyNames`.
- **D11** — Rewrite `/api/v1/matches/:path*` já cobre os novos endpoints. Limite de corpo e timeout do rewrite no Vercel com 5 MB **não verificados**: validar num preview deploy; plano B: upload direto para `API_ORIGIN` com CORS.
- **P-2** — Bucket público e `SUPABASE_*` no Render: passo manual do Bruno (`INFRASTRUCTURE.md`).
- **P-3** — Custo do Google: uma busca + uma leitura de lugar + uma de foto por confirmação, e uma leitura de lugar + uma de foto por abertura de detalhes de partida com capa do Google; sem cache de servidor, `private, max-age=120` na resposta.
- **P-4 (só produção)** — Teto de gasto e cota diária da Places API no Google Cloud: Bruno, antes de ligar em produção.

## Abordagem

(1) dados e contrato de resposta sem biblioteca; (2) `Media`; (3) upload/remoção; (4) Places; (5) front; (6) E2E, docs e QA. Cada `coverImageUrl` sai de `CoverImageUrlBuilder`, não de constante.

## Fatias de implementação

1. **Dados e contrato:** migration das colunas, `CoverImageUrlBuilder`, `CoverImageSource`/`CoverImageKey` nas projeções e records dos quatro pontos, `coverImageSource` em `MatchDetails`, R14. Sem biblioteca de imagem nem storage.
2. **`Media`:** `IImageStorage`/`IImageSanitizer` em `/Shared`, `SkiaSharp`, `ImageSanitizer`, `SupabaseImageStorage`, `FakeImageStorage` + endpoint de dev, fail-closed, registro no host, ADR 0023.
3. **Upload e remoção:** `POST`/`DELETE .../image`, autorização, estados, concorrência, limites do corpo, rate limit, limpeza.
4. **Google Places:** `IPlaceImageProvider` (Google + fake), `place-lookup`, `PUT place` com token, `GET place-image`.
5. **Front:** `CoverImagePicker`, passo pós-criação, edição, `place-image` nos detalhes com atribuição.
6. **E2E, docs e QA:** Playwright, `API.md`, `DATA.md`, `ARCHITECTURE.md`, `INTEGRATIONS.md`, `INFRASTRUCTURE.md`, `SECURITY.md`, `TESTING.md`, `QA.md`.

## Arquivos previstos

Shared: `Contracts/{IImageStorage,IImageSanitizer}.cs`. Media: `Application/ImageSanitizer.cs`, `Infrastructure/{SupabaseImageStorage,FakeImageStorage}.cs`, `MediaModuleExtensions.cs`, `Fecha11.Modules.Media.csproj` (SkiaSharp). Matches: `Application/{CoverImageUrlBuilder,UploadMatchImageUseCase,RemoveMatchImageUseCase,LookupPlaceImageUseCase,SelectPlaceImageUseCase,GetPlaceImageUseCase,IPlaceImageProvider}.cs`, `Infrastructure/{GooglePlacesImageProvider,FakePlaceImageProvider}.cs`, `Domain/Match.cs`, `MatchConfiguration.cs`, migration, use cases de preview/listagem/detalhes, `MatchesController.cs`, `RateLimiterPolicyNames.cs`; `Api/Program.cs`. Front: `components/cover-image-picker.tsx`, `app/partidas/criar/page.tsx`, `app/matches/[id]/editar/*`, `match-details-view.tsx`.

## Testes

- **Unidade:** sanitizador (JPEG/PNG/WebP válidos; SVG, texto, GIF, WebP animado, corrompido, > 5 MB, dimensão/megapixel excessivos; EXIF com GPS removido; saída JPEG ≤ 1600 px; teto de concorrência); `CoverImageUrlBuilder` nas três fontes.
- **Integração (Postgres real, fakes):** upload válido muda `coverImageUrl` na listagem, nos detalhes, no preview e em `MatchResponse`; inválidos devolvem o código certo e não mudam a capa; `413` acima do limite; `401`/`403`/`404`; ordem `404 → 403 → 409 → 400`; cancelada e encerrada `409`; com confirmados **pode**; storage fora do ar `503` com capa intacta; falha de banco após o upload apaga o objeto novo; dois uploads simultâneos (um `409 cover-conflict`, um objeto restante); troca apaga o antigo depois do commit; remoção volta ao fallback; `PATCH` da partida e de série preservam as colunas de capa; lookup achado/não achado/indisponível; `PUT place` com token de outra partida, de outro usuário ou expirado → `400`; `place-image` com e sem foto; preview com `GooglePlace` devolve o fallback; `429` de cada política; fail-closed das variáveis `SUPABASE_*`.
- **Vitest:** picker (validação local, estados, retry sem perder o formulário), atribuição visível junto da foto do Google, detalhes com fallback enquanto `place-image` carrega/falha, passo pós-criação.
- **Playwright:** criar partida → enviar foto de verdade (servida pelo endpoint de dev) → ver nos cards e nos detalhes; arquivo inválido → mensagem; falha do upload depois de criar não perde a partida (R5); remover → fallback. O Google é coberto por integração com o fake.
- **Manual (Bruno):** upload real no Supabase e foto real do Google com atribuição; upload de 5 MB passando pelo rewrite do Vercel (preview deploy).

## Riscos e rollback

| Risco                                     | Mitigação                                                                                       |
| ----------------------------------------- | ----------------------------------------------------------------------------------------------- |
| Custo da Places API                       | Só nos detalhes, `max-age=120`, teto de gasto (P-4); desligável sem migration                   |
| Bomba de descompressão / memória (512 MB) | Limites no cabeçalho, decodificação reduzida, 2 concorrentes, 16 MP                             |
| Objetos órfãos                            | Limpeza best-effort e compare-and-set; falha só logada                                          |
| Dependência nativa (SkiaSharp) no Render  | `NativeAssets.Linux.NoDependencies`; validar no CI antes do merge                               |
| Termos do Google                          | Sem cópia, sem cache de servidor, atribuição do autor junto da foto, preview sem foto do Google |
| Rewrite do Vercel com 5 MB                | Validar em preview deploy; plano B upload direto com CORS                                       |
| Rollback                                  | Migration só adiciona colunas com default; reverter o código devolve o fallback                 |

## Critério de pronto

- [x] P-1, escopo do Google, formato e regra de estado decididos pelo Bruno (2026-12-12)
- [x] Plano revisado pelo Advisor (1ª revisão: REPROVADO; ajustes incorporados; sem 2ª revisão)
- [x] R1–R14 com teste passando
- [x] Nenhum EXIF no arquivo salvo (teste lê os bytes)
- [x] Gates 1–6 de `QA.md` verdes
- [x] Verificação manual com Supabase, Google e Vercel marcada como pendente (Bruno), em `QA.md`
- [x] `.docs/` atualizados e ADR 0023 criado
- [x] Commits com autor `brunolucildo`, sem atribuição de IA; PR só a pedido

## Atualização de 2026-12-18 (custo da Places API, ADR 0039)

Por decisão de Bruno: (1) a foto do Google só pode ser usada **uma vez por partida** (por partida, não por pessoa), e só consome o direito quando vira capa; falha, timeout, teto mensal ou local sem foto não consomem (R15); (2) o servidor limita as chamadas à Places API a um teto mensal por tipo, sempre abaixo da franquia gratuita (R16). Desvios do plano original: coluna `Matches.PlaceImageUsed`, tabela `PlacesApiUsages` e a migration `AddPlacesCallBudgetAndPlaceImageUsed`; `placeImageUsed` nos detalhes; R7 deixa de permitir nova seleção do Google. Opt-in `PlaceImages:Provider=Google` em Development (PR #57).

## Perguntas abertas

| Pergunta                                                         | Impacto           | Bloqueante?            | Quem decide              |
| ---------------------------------------------------------------- | ----------------- | ---------------------- | ------------------------ |
| P-2 — Criar o bucket público e configurar `SUPABASE_*` no Render | Produção          | Não (dev usa fake)     | Bruno                    |
| P-4 — Teto de gasto/cota da Places API                           | Custo             | Só produção            | Bruno                    |
| D11 — Limite do rewrite do Vercel com 5 MB                       | Caminho do upload | Não (plano B definido) | Bruno, em preview deploy |
