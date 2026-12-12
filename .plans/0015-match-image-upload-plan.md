# Plano — Match image upload

- **Status:** em revisão (aguardando o Advisor). Muda para "pronto para implementar" só depois da revisão e das decisões em aberto.
- **Slug:** match-image-upload
- **Spec:** `.specs/0015-match-image-upload.md`
- **Data:** 2026-12-12
- **Branch:** `feat/0015-match-image-upload` (a partir da `main` em `17b6497`)

## Contexto

`0006` entregou a capa como constante (`MatchCoverImage.FallbackUrl`), sem coluna. Todas as respostas (`listagem`, `detalhes`, `preview`, `/me/matches`) montam `coverImageUrl` a partir dela. O front renderiza `item.coverImageUrl` num `<img>` (`match-card.tsx`, `match-details-view.tsx`) e a página pública de preview monta `og:image` com `new URL(preview.coverImageUrl, siteUrl)` (bots exigem URL absoluta). O módulo `Media` existe só como esqueleto vazio (`AddMediaModule`).

## Objetivo

Dar ao organizador duas fontes reais de capa — **upload próprio** (Supabase Storage) e **foto do local via Google Places** (só referência, com atribuição) — mantendo o fallback da marca quando nenhuma é escolhida, e permitindo trocar ou remover a imagem depois (R1–R7 da spec).

## Não-objetivos

- Edição/recorte, galeria de várias imagens (spec §8).
- Copiar a foto do Google para o nosso storage (decidido: só referência, termos do Google).
- Cache de servidor da foto do Google (ver P-4).
- Imagem por ocorrência: a capa pertence à `Match`; numa série, vale para todas as ocorrências (D6).

## Usuários e permissões

| Papel | Pode |
|---|---|
| Organizador da partida, e-mail verificado | Enviar, trocar, remover imagem; buscar e confirmar foto do local |
| Outro usuário autenticado | `403` (nunca vaza se a partida existe para quem não é organizador, mesmo padrão de `UpdateMatch`) |
| Anônimo | `401` nos endpoints de gestão; **leitura** da capa do Google (`GET .../cover`) é pública, porque o `og:image` de bots não tem sessão |

## Fluxos e estados

- **Upload:** escolher arquivo → validação local (tipo/tamanho, mensagem imediata) → `POST` multipart com indicador de progresso → capa atualizada e preview trocado.
- **Foto do local:** "Usar imagem do local" → `POST .../image/place-lookup` → mostra a foto sugerida com atribuição → "Usar esta" confirma (`PUT .../image/place`) ou "Cancelar".
- **Sem correspondência (R4):** mensagem "Não encontramos foto para este local. Envie uma foto sua ou mantenha a imagem padrão."
- **Remover:** volta ao fallback da marca.
- **Criação (R1 "ao criar"):** a partida é criada primeiro (JSON, como hoje); com a partida criada, o formulário mostra o passo "Adicionar capa" (opcional, pulável). Falha da imagem **nunca** desfaz nem bloqueia a partida (R5).
- **Erros distintos:** formato/tamanho inválido (`400`), arquivo corrompido (`400`), storage indisponível (`503`), serviço de lugares indisponível (`503`), sem correspondência (`404`), excesso de tentativas (`429`).

## Requisitos

R1–R7 da spec, mais:

| ID | Requisito derivado | Critério |
|---|---|---|
| R8 | Metadados removidos | Given JPEG com EXIF/GPS, When upload, Then o arquivo salvo não contém EXIF (teste lê os bytes salvos) |
| R9 | Validação pelo conteúdo | Given arquivo cuja extensão/`Content-Type` mente (ex.: SVG ou texto como `.jpg`), Then `400`; SVG nunca é aceito |
| R10 | Sem partida fantasma | Given falha do storage, Then a partida mantém a capa anterior (a coluna só muda depois do sucesso do upload) |
| R11 | Atribuição | Given capa vinda do Google, Then toda resposta que expõe a capa traz o texto/link de atribuição e o front o exibe junto da imagem |
| R12 | Limpeza | Given troca ou remoção, Then o objeto antigo é apagado do storage (best-effort, falha só logada) |

## Contratos de dados

**Coluna nova em `Matches`** (migration): `CoverImageSource` (`None`/`Upload`/`GooglePlace`, default `None`), `CoverImageKey` (caminho no bucket, só `Upload`), `CoverPlaceId` e `CoverAttribution` (texto exibível, só `GooglePlace`; o `place_id` pode ser guardado indefinidamente pelos termos do Google). Nada de foto do Google persistida.

**Respostas** (listagem, detalhes, preview, `/me/matches`): `coverImageUrl` continua string; passa a ser (a) `https://<projeto>.supabase.co/storage/v1/object/public/<bucket>/<chave>` para `Upload`, (b) `/api/v1/matches/{id}/cover` para `GooglePlace`, (c) o fallback atual para `None`. Campo novo `coverImageAttribution: { text, url } | null` (só `GooglePlace`).

**Endpoints** (`MatchesController`, autenticados exceto onde dito):

| Verbo e rota | Corpo | Sucesso | Erros |
|---|---|---|---|
| `POST /api/v1/matches/{id}/image` | `multipart/form-data`, campo `file` | `200` com a capa nova | `400 invalid-image`/`image-too-large`/`unsupported-image-type`, `401`, `403`, `404`, `429`, `503 image-storage-unavailable` |
| `DELETE /api/v1/matches/{id}/image` | — | `204` | `401`, `403`, `404` |
| `POST /api/v1/matches/{id}/image/place-lookup` | — (usa o endereço da própria partida) | `200 { displayName, attribution, previewUrl }` | `404 place-image-not-found`, `503 place-lookup-unavailable`, `429`, `401`, `403`, `404` |
| `PUT /api/v1/matches/{id}/image/place` | `{ placeId }` (precisa ser o devolvido pelo lookup recente) | `200` com a capa nova | `400`, `404 place-image-not-found`, `503`, `401`, `403`, `404` |
| `GET /api/v1/matches/{id}/cover` | — | `302` para a foto do Google (URL temporária) ou `404` | `404`, `503` |

`previewUrl` do lookup é uma URL temporária do Google, usada só para mostrar a sugestão; não é gravada.

## Integrações

- **Supabase Storage (REST, sem SDK):** `POST {SUPABASE_URL}/storage/v1/object/{bucket}/{chave}` e `DELETE`, com a chave de serviço (`SUPABASE_STORAGE_KEY`) no cabeçalho `Authorization`; bucket público de leitura, escrita só pelo back. Timeout 10 s, **sem retry** automático (o organizador tenta de novo na UI; R5). Fail-closed fora de `Development` (variáveis `SUPABASE_URL`, `SUPABASE_STORAGE_KEY`, `SUPABASE_STORAGE_BUCKET` ausentes impedem o host de subir). Em `Development`/testes: `FakeImageStorage` (em memória) como já se faz com `FakeAddressGeocoder`.
- **Google Places (API "New"):** `places:searchText` (nome + endereço da partida, máscara `places.id,places.displayName,places.photos`) e `GET /v1/{photo.name}/media?maxWidthPx=800&skipHttpRedirect=true` para obter a URL temporária. Mesma chave `GOOGLE_MAPS_API_KEY` já existente (a API Places precisa estar habilitada no projeto Google). Timeout 5 s, sem retry. `FakePlaceImageProvider` em Development/testes.
- **Biblioteca de imagem:** decodificar e **regravar** o arquivo (remove EXIF, valida de verdade, limita dimensão). Recomendação: **SkiaSharp** (licença MIT; precisa do pacote nativo Linux). `ImageSharp` tem licença comercial paga acima de um faturamento, por isso não é a recomendação (P-1).

## Decisões e premissas

- **D1** — `Media` fica com o armazenamento e o processamento genéricos de imagem (`IImageStorage`, `ImageSanitizer`, `SupabaseImageStorage`, `FakeImageStorage`); `Matches` fica com a regra de capa e com o `IPlaceImageProvider` (usa o endereço da partida). `Matches` depende da interface de `Media`, nunca o contrário.
- **D2** — Criação continua JSON; a imagem é um segundo passo (R5: falha de imagem não perde o formulário nem a partida).
- **D3** — Upload: **5 MB**, JPEG/PNG/WebP (decidido pelo Bruno em 2026-12-12). Validação por assinatura de bytes + decodificação real; dimensões máximas 8000×8000 e 25 megapixels, verificadas no cabeçalho **antes** de decodificar (anti decompression bomb). Saída: **WebP** com lado maior até 1600 px.
- **D4** — **EXIF removido** pela regravação (decidido pelo Bruno em 2026-12-12).
- **D5** — Chave do objeto `matches/{matchId}/{guid}.webp`: nome do arquivo do usuário nunca é usado nem logado; cada upload gera chave nova (não sobrescreve, mesma idempotência de `INTEGRATIONS.md`).
- **D6** — A capa é da `Match` (vale para a série inteira); editar por ocorrência não a altera.
- **D7** — Google Places **só referência** (decidido pelo Bruno em 2026-12-12, pago): guardamos `place_id` + atribuição; a foto é obtida na hora e entregue por `302`. Nunca copiamos para o Supabase.
- **D8** — Limite de tentativas: política nova `ImageUploads` (10 por minuto por usuário) e `PlaceLookups` (10 por minuto por usuário), mesma mecânica do `RateLimiterPolicyNames`.
- **D9** — O front ganha `remotePatterns` no `next.config.ts` só se usar `next/image`; hoje é `<img>`, então nada muda, e `/api/v1/matches/:path*` já tem rewrite para o back (cobre `/cover`).
- **P-1 (bloqueante, ver quiz)** — Biblioteca de imagem: SkiaSharp (recomendado) × ImageSharp.
- **P-2** — O bucket do Supabase precisa existir e ser público de leitura; `SUPABASE_*` configuradas no Render. Passo manual do Bruno (registrado em `INFRASTRUCTURE.md`).
- **P-3** — A foto do Google custa por requisição. Mitigação mínima prevista: `Cache-Control: public, max-age=600` no `302` (cache HTTP padrão de navegador/CDN) e orçamento/alerta no Google Cloud. **Sem cache de servidor** da foto ou da URL (termos do Google). O Bruno define o teto de gasto (P-4).
- **P-4 (bloqueante só para produção, não para o código)** — Teto de gasto e cota diária da Places API no Google Cloud, configurados pelo Bruno antes de ligar em produção.
- **P-5** — Sem correspondência: busca por nome + endereço; se a primeira resposta não tem `photos`, é `404 place-image-not-found` (não tentamos a segunda).

## Abordagem

Quatro camadas, cada uma testável sozinha: (1) `Media`: armazenamento + sanitização; (2) `Matches`: coluna, regra de capa e endpoints de upload/remoção; (3) `Matches`: provedor do Google, lookup/seleção e o endpoint público `cover`; (4) front: seletor de capa, atribuição e integração nas telas de criar/editar. Cada `coverImageUrl` passa a sair de um único ponto (`MatchCoverImage.Resolve(match)`), em vez de seis `MatchCoverImage.FallbackUrl` espalhados.

## Fatias de implementação

1. **Back — fundação:** migration das colunas, `MatchCoverImage.Resolve`, `coverImageUrl`/`coverImageAttribution` em todas as respostas (sem endpoint novo ainda), `IImageStorage` + `FakeImageStorage` + `SupabaseImageStorage`, fail-closed, `ImageSanitizer`. Testes de unidade do sanitizador e do resolvedor.
2. **Back — upload e remoção:** `POST`/`DELETE .../image`, autorização, rate limit, limpeza do objeto antigo. Testes de integração.
3. **Back — Google Places:** `IPlaceImageProvider` (Google + fake), `place-lookup`, `PUT place`, `GET cover`. Testes de integração com o fake.
4. **Front:** `CoverImagePicker` (upload com validação local, foto do local, remover, preview, estados), passo "Adicionar capa" depois de criar, seção na edição, atribuição no card/detalhes. Vitest.
5. **E2E, docs e QA:** Playwright (upload real de um arquivo, com `FakeImageStorage`), `API.md`, `DATA.md`, `INTEGRATIONS.md`, `INFRASTRUCTURE.md`, `SECURITY.md`, `TESTING.md`, `QA.md`, ADR da biblioteca de imagem.

## Arquivos previstos

Back: `Media/Application/{IImageStorage,ImageSanitizer}.cs`, `Media/Infrastructure/{SupabaseImageStorage,FakeImageStorage}.cs`, `Matches/Application/{MatchCoverImage,UploadMatchImageUseCase,RemoveMatchImageUseCase,LookupPlaceImageUseCase,SelectPlaceImageUseCase,IPlaceImageProvider}.cs`, `Matches/Infrastructure/{GooglePlacesImageProvider,FakePlaceImageProvider}.cs`, `Matches/Domain/Match.cs`, `MatchConfiguration.cs`, migration, `MatchesController.cs`, `Program.cs`, `RateLimiterPolicyNames.cs`. Front: `components/cover-image-picker.tsx`, `app/partidas/criar/page.tsx`, `app/matches/[id]/editar/*`, `match-card.tsx`, `match-details-view.tsx`.

## Testes

- **xUnit unitário:** sanitizador (JPEG/PNG/WebP válidos; SVG, texto, GIF, corrompido, > 5 MB, dimensão/megapixel excessivos; EXIF com GPS removido; saída em WebP ≤ 1600 px); resolvedor de capa nas três fontes.
- **xUnit integração (Postgres real, fakes):** upload válido muda `coverImageUrl` na listagem/detalhes/preview/`/me/matches`; inválidos devolvem o código certo e **não** mudam a capa; não organizador `403`, anônimo `401`, partida inexistente `404`; storage fora do ar `503` com capa anterior intacta (R10); troca apaga o objeto antigo; remoção volta ao fallback; lookup achado/não achado/indisponível; `PUT place` só com `placeId` válido; `cover` `302`/`404`; atribuição presente só com Google; rate limit `429`.
- **Vitest:** picker (validação local, estados, retry sem perder o formulário), atribuição visível, passo pós-criação.
- **Playwright:** criar partida → enviar uma foto de verdade → ver no card e nos detalhes; arquivo inválido → mensagem; remover → fallback. O fluxo do Google é coberto por integração com o fake (sem chamada real, custo e termos).
- **Manual (Bruno):** upload real no Supabase e foto real do Google com atribuição, depois de provisionar bucket e API.

## Riscos e rollback

| Risco | Mitigação |
|---|---|
| Custo da Places API | `max-age` no `302`, sem polling, teto de gasto (P-4); a opção pode ser desligada sem migration (basta o endpoint de lookup devolver `503`) |
| Bomba de descompressão / arquivo malicioso | Limites verificados no cabeçalho antes de decodificar, regravação, nunca servir o arquivo original |
| Objetos órfãos no storage | Limpeza best-effort; falha só logada; revisão futura se o volume importar |
| Dependência nativa (SkiaSharp) no Render | Pacote `NativeAssets.Linux.NoDependencies`; validado no CI antes do merge |
| Termos do Google | Sem cópia, atribuição sempre junto, sem cache de servidor |
| Rollback | Migration só adiciona colunas com default; reverter o código devolve o fallback em tudo |

## Critério de pronto

- [ ] P-1 decidido pelo Bruno; plano revisado pelo Advisor
- [ ] R1–R12 com teste passando
- [ ] Nenhum EXIF no arquivo salvo (teste lê os bytes)
- [ ] Gates 1–6 de `QA.md` verdes
- [ ] Verificação manual com Supabase e Google reais registrada (Bruno) ou marcada como pendente
- [ ] `.docs/` atualizados e ADR da biblioteca de imagem criado
- [ ] Commits com autor `brunolucildo`, sem atribuição de IA; PR só a pedido

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| P-1 — SkiaSharp (MIT) × ImageSharp (licença comercial acima de um faturamento) | Dependência e licença | Sim, para a Fatia 1 | Bruno |
| P-2 — Criar o bucket público e configurar `SUPABASE_*` no Render | Produção | Não (código usa fake em dev) | Bruno |
| P-4 — Teto de gasto/cota da Places API | Custo | Só para produção | Bruno |
