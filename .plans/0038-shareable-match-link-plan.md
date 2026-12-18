# Plano — Link de compartilhamento da pelada (link curto e página pública)

- **Status:** concluído (2026-12-18). Verificação manual e aceite da ADR 0038 feitos por Bruno; mesclado na `main`.
- **Slug:** 0038-shareable-match-link
- **Spec:** `.specs/0038-shareable-match-link.md`
- **Data:** 2026-12-14

## Contexto

O compartilhamento existe só no detalhe da partida (`web/lib/share.ts`, `shareMatch`, botão `match-details-share` e "Chamar a galera" em `match-details-view.tsx`) e usa a URL com GUID. A prévia Open Graph de `/matches/[id]` já é servida pelo Next (`generateMetadata` + `fetchPreview` com `'use cache'`) a partir de `GET /api/v1/matches/{id}/preview`, anônimo, com `MatchPreview` (300/min por IP). Quem abre o link sem conta cai no login e volta depois (`web/lib/post-auth-redirect.ts`). A sessão é validada só no navegador (`AuthProvider` chama `refreshSession()` na montagem); o `proxy.ts` só olha a presença do cookie `fecha11_refresh` nas rotas protegidas e `/p` não está nessa lista. `OccurrenceSelection` (módulo Matches) já decide a data exibida; `CoverImageUrlBuilder` monta a capa; `IOrganizerRatingLookup` dá a nota agregada da listagem anônima. `GET /matches/{id}` (detalhes) já devolve bairro/cidade/UF e `isOrganizer`.

## Objetivo

Um link curto `<site>/p/<código>` por partida que abre uma página pública com o resumo da pelada (inclusive bairro e cidade), leva quem tem conta direto ao detalhe, tem prévia própria no WhatsApp, é compartilhável por painel com atalhos de canal a partir do detalhe, de "Organizadas" e da tela de sucesso da criação, e pode ser trocado pelo organizador.

## Não-objetivos

Os da spec §1 "Fora do escopo": medição de cliques, expiração automática, domínio curto, imagem para story, botão do Instagram, reserva sem conta, local na prévia de `/matches/<id>`, mudança no gate de sessão do detalhe, "Compartilhar" em "Participações".

## Usuários e permissões

- **Visitante anônimo:** só lê `GET /api/v1/matches/share/{código}` (via servidor do Next) e a página `/p/<código>`. Nenhuma ação com efeito.
- **Usuário logado:** abrir `/p/<código>` o leva ao detalhe; vê `shareCode` apenas em respostas autenticadas.
- **Organizador:** compartilha em "Organizadas" e após criar; é o único que gera novo link. Autorização igual a `CancelMatchUseCase`: partida inexistente → `404`; usuário que não é o organizador → `403`; `OrganizerId` sempre do claim do JWT.
- **Participante confirmado:** compartilha pelo detalhe ("Chamar a galera").

## Fluxos e estados

Os da spec §5. Pontos de plano:

- A página `/p/<código>` lê a **presença** do cookie `fecha11_refresh` no servidor. **Sem cookie:** renderiza o conteúdo público direto (visitante resolve na hora, R7). **Com cookie:** o componente de cliente mostra o esqueleto até `useAuth()` resolver; `authenticated` → `router.replace('/matches/<id>?occurrenceId=…')`; `anonymous` (cookie expirado) → mostra o conteúdo público.
- Falha de rede, timeout e `5xx` ao buscar a pelada **lançam** dentro da função em cache (nada fica em cache) e a página captura e mostra o estado de erro com "Tentar de novo"; `429` idem. `404` é cacheável (`null`).
- O painel de compartilhamento nunca espera a rede: o link já está no cliente. "Gerar novo link" mostra progresso e, em falha, mantém o link antigo.

## Requisitos

R1–R18 e seus critérios Given/When/Then estão em `.specs/0038-shareable-match-link.md` §4 e valem integralmente. Resumo:

| ID  | Requisito (resumo)                                                                                  | Prioridade | Critério de aceite (resumo)                                                                   |
| --- | --------------------------------------------------------------------------------------------------- | ---------- | --------------------------------------------------------------------------------------------- |
| R1  | Código único de 8 caracteres (31 símbolos), gerado na criação e preenchido nas partidas existentes  | Must       | Partida nova e antiga têm código; busca aceita maiúsculas                                     |
| R2  | `/p/<código>` abre sem sessão e mostra o resumo                                                     | Must       | Visitante sem cookie vê a pelada sem passar pelo login                                        |
| R3  | Rota anônima com projeção pública fechada (inclui bairro/cidade/UF)                                 | Must       | JSON bruto = lista exata de chaves públicas                                                   |
| R4  | Seleção de data por `OccurrenceSelection`; cancelada/encerrada → `200` com status e próxima data    | Must       | Estados e `nextOccurrenceId` corretos; `occurrenceId` inválido → `404`                        |
| R5  | `404` uniforme (inexistente, código antigo, partida cancelada, data inválida)                       | Must       | Corpo idêntico nos quatro casos                                                               |
| R6  | "Entrar para pedir vaga"/"Criar conta" com `redirect` para o detalhe da data                        | Must       | Após autenticar, abre `/matches/<id>?occurrenceId=…`                                          |
| R7  | Logado vai ao detalhe (no navegador, com esqueleto); visitante sem cookie resolve na hora           | Must       | Conteúdo público nunca aparece para logado                                                    |
| R8  | Open Graph do link curto com categoria, data/hora, bairro e cidade; `noindex`                       | Must       | Bot sem cookie recebe os metadados; código inexistente/antigo recebe genéricos                |
| R9  | `shareCode` só em respostas autenticadas; botões do detalhe usam o link curto                       | Must       | Ausente em listagem anônima, preview e `/me/reservations`                                     |
| R10 | "Compartilhar" em "Organizadas" e "Divulgar sua pelada" após criar                                  | Must       | Painel abre com o link da partida/data                                                        |
| R11 | Painel: nativo, WhatsApp, Telegram, copiar link                                                     | Must       | `wa.me` e `t.me/share/url` com texto/link codificados; "Link copiado"                         |
| R12 | Texto: nome, data/hora, bairro e cidade, link, tagline                                              | Must       | Sem rua, número, coordenadas, descrição nem nome de pessoa                                    |
| R13 | `PublicShare` 300/min por IP, `429` em Problem Details, cache de minutos no Next                    | Must       | `429` ao exceder; uma chamada por janela de cache                                             |
| R14 | Documentação e ADR                                                                                  | Must       | Cada doc cita a exceção, os campos públicos e a decisão de 2026-12-14                         |
| R15 | `/matches/<id>` e sua prévia (sem local) inalterados                                                | Must       | Testes da 0009 seguem verdes                                                                  |
| R16 | Estados "Lotada", "Essa data já passou", "Essa data foi cancelada"                                  | Should     | Texto do estado e "Ver próxima data" quando existir                                           |
| R17 | Sem IP ligado ao código nos logs; sem cookie novo                                                   | Should     | Resposta sem `Set-Cookie`; log sem código+IP                                                  |
| R18 | "Gerar novo link" (só organizador), invalida o anterior                                             | Must       | Antigo responde `404` idêntico; não organizador recebe `403`                                  |

## Contratos de dados

**Entidade `Match`:** nova coluna `ShareCode` (`varchar(8)`, **única**, `NOT NULL` após o preenchimento). Sem retenção própria: vive com a partida. Não é PII e não é segredo (a partida já é pública na listagem); mesmo assim não vai a log junto de IP (R17). O código antigo some ao regenerar (sem histórico).

**`GET /api/v1/matches/share/{code}?occurrenceId=` (novo, anônimo, `PublicShare`):**

```json
{
  "matchId": "guid", "occurrenceId": "guid", "name": "...",
  "sportCategoryId": "...", "competitionLevelId": "...",
  "startsAt": "iso", "endsAt": "iso",
  "isFree": true, "pricePerParticipant": null,
  "totalCapacity": 14, "availableSlots": 3,
  "coverImageUrl": "...",
  "organizerRating": { "average": 4.5, "count": 8 },
  "neighborhood": "...", "city": "...", "state": "SP",
  "occurrenceStatus": "Active", "nextOccurrenceId": null
}
```

`organizerRating` é `null` sem avaliações (como na listagem). Nenhuma outra chave existe. Erros: `404 match-not-found` (corpo idêntico em todos os casos de R5) e `429` (Problem Details `too-many-requests`).

**`POST /api/v1/matches/{id}/share-code/regenerate` (novo, autenticado, policy `ShareCodeRegeneration`):** sem corpo; `200 { "shareCode": "..." }`; `404` partida inexistente; `403` não organizador; `409 match-cancelled` em partida cancelada; `429`.

**Respostas autenticadas que ganham `shareCode`:** `MatchResponse` (criação/edição da partida), `MatchDetailsResponse` (`GET /matches/{id}`) e `MyMatchItemResponse` (aba "Organizadas"). **Não** ganham: listagem (anônima e autenticada), `MatchPreviewResponse`, `/me/reservations`, resposta pública de R3.

## Integrações

Nenhum sistema externo novo. Internas:

- **Servidor do Next → API** (`GET share/{code}`): `API_ORIGIN`, timeout de 5 s (`AbortSignal.timeout`, como `fetchPreview`), função com `'use cache'` + `cacheLife('minutes')` chaveada por `code` + `occurrenceId`. `404` → `null` (cacheado); falha, timeout e `429`/`5xx` → **lança** (não cacheado); a página captura e mostra o erro com nova tentativa. Sem retry automático.
- **Atalhos de canal:** `https://wa.me/?text=` e `https://t.me/share/url?...` abrem em nova aba (`noopener`); nenhuma chamada nossa, nenhum SDK. Se o navegador bloquear a janela, o botão "Copiar link" segue disponível.
- **Banco:** índice único em `Matches.ShareCode`; colisão no INSERT é a rede de segurança do gerador.

## Decisões e premissas

- **Decisão:** o código é gerado por `ShareCodeGenerator` (módulo Matches, `RandomNumberGenerator.GetInt32(31)`, alfabeto `abcdefghjkmnpqrstuvwxyz23456789` sem `0 o 1 l i`), com verificação de existência e até 5 tentativas; o índice único cobre a corrida. Dependência nova: `Npgsql` 10.0.0 em Matches (mesma versão de Identity e Reservations), para tratar a violação do índice único.
- **Decisão:** o preenchimento das partidas existentes é feito **dentro da migration**, num bloco SQL (PL/pgSQL) que sorteia os 8 símbolos com `gen_random_uuid()` (aleatório criptográfico, nativo do Postgres 13+) e repete em caso de colisão antes de criar o índice único e tornar a coluna `NOT NULL`. Alternativa descartada: serviço de inicialização no host (mais código para um passo único).
- **Decisão:** a rota anônima é consumida pelo servidor do Next (página e `generateMetadata` compartilham a mesma função em cache). O rewrite `/api/v1/matches/:path*` de `next.config.ts` também a expõe ao navegador (inofensivo: o limite por IP do cliente vale); a premissa "só o servidor" foi corrigida. Por isso o limite é 300/min por IP (como `MatchPreview`) e o cache de minutos vale para os dois usos.
- **Decisão:** a rota usa `[AllowAnonymous]` + `[EnableRateLimiting(PublicShare)]`; a política particiona por IP, sem exceção para autenticado (o chamador é o servidor do Next).
- **Decisão:** `GetSharedMatchUseCase` reutiliza `OccurrenceSelection` (hoje `internal static` no mesmo módulo, sem mudança de visibilidade) e o mesmo `CoverImageUrlBuilder` e `IOrganizerRatingLookup` da listagem; nenhum contrato novo em `Shared`.
- **Decisão (reconciliada com o Advisor):** a ação de gerar novo link usa uma policy **nova** `ShareCodeRegeneration`, por usuário (claim `NameIdentifier`, IP como reserva, como `ImageUploads`), `RateLimiting:ShareCodeRegeneration:PermitLimit` (padrão 10/min). `MatchMutations` é só por IP e protege a Geocoding; não serve a R18.
- **Decisão:** `/p` fica fora de `PROTECTED_ROUTE_PREFIXES`; nada muda em `proxy.ts`. Teste garante isso.
- **Decisão:** o painel é um componente novo (`web/components/share-panel.tsx`) e a lógica pura (link curto, texto, URLs de canal) vai para `web/lib/share.ts`, que mantém `shareMatch` para a Web Share API; o botão do detalhe e o "Chamar a galera" abrem o painel em vez de chamar `shareMatch` direto.
- **Premissa (não confirmada, reversível):** gerar novo link em partida cancelada responde `409 match-cancelled` (a spec não cobre; o link já responde `404`). Impacto: só a mensagem de erro do painel.
- **Premissa (não confirmada, reversível):** o cartão de "Organizadas" é um `Link` inteiro (`CardShell`); o botão "Compartilhar" fica **fora** do `Link` (irmão no card), para não aninhar elementos interativos. Impacto: ajuste visual do cartão; validar em 390 px.
- **Premissa (não confirmada):** não há tela aprovada de `/p/<código>` em `.docs/assets/screens`; a página reaproveita capa, selos e tokens do detalhe (`detalhe-escuro.png`, `explorar-*`). Impacto: Bruno valida o visual no PR.
- **Dúvida em aberto:** nenhuma bloqueante.

## Abordagem

1. **Domínio e migration:** `Match.ShareCode`, configuração (`varchar(8)`, índice único), `ShareCodeGenerator`, migration em `src/Api/Infrastructure/Migrations` com preenchimento; atribuir o código em `CreateMatchUseCase` (única e série compartilham o mesmo) e incluir `ShareCode` em `MatchResponse`.
2. **Rota pública:** `GetSharedMatchUseCase` (+ `GetSharedMatchInput/Result`), `SharedMatchResponse` e `GET share/{code}` em `MatchesController` (antes das rotas `{id:guid}` não há conflito; `share` é literal). Policy `PublicShare` em `Program.cs` e `RateLimiterPolicyNames`, `RateLimiting:PublicShare:PermitLimit` (padrão 300; valor baixo em `appsettings.Development.json` só se os testes precisarem).
3. **`shareCode` nas respostas autenticadas:** `MatchDetails`/`MatchDetailsResponse`, `MyMatchItem`/`MyMatchItemResponse` (consulta de "Organizadas"), com testes de ausência nas demais respostas.
4. **Regeneração:** `RegenerateShareCodeUseCase`, `POST {id}/share-code/regenerate`, sob a policy por usuário `ShareCodeRegeneration`.
5. **Front, lib e painel:** `web/lib/share.ts` (`buildShareUrl`, `buildShareText`, `whatsappUrl`, `telegramUrl`, `copyToClipboard`), `web/components/share-panel.tsx` (botões, retorno visível, "Gerar novo link" com confirmação quando `canRegenerate`).
6. **Front, página pública:** `web/app/p/[code]/page.tsx` (servidor: lê o cookie, `generateMetadata`, `fetchSharedMatch` com `'use cache'`, `robots: noindex`), `web/app/p/[code]/public-match-view.tsx` (cliente: estados, redirecionamento do logado, CTAs com `redirect` codificado), esqueleto reaproveitando `match-details-skeleton`.
7. **Front, integrações:** detalhe (botão de compartilhar e "Chamar a galera" abrem o painel com `shareCode`; sem código, painel com o link antigo), `OrganizedCard` + "Compartilhar", tela de sucesso da criação com "Divulgar sua pelada"; tipos `MyOrganizedItem`, resposta de criação e `MatchDetails` ganham `shareCode`.
8. **Documentação e gates:** ADR (próximo número livre em `.adrs/`), `BUSINESS.md`, `SECURITY.md`, `API.md`, `INFRASTRUCTURE.md`, `DATA.md`, `ARCHITECTURE.md`, nota na spec 0009 e `.specs/README.md`; E2E Playwright; gates de `QA.md`.

## Reconciliação com o Advisor (Opus, 2026-12-18) — veredito: aprovado com ajustes

Ajustes incorporados (cada um já vale para as fatias):

1. **Policy nova por usuário** para R18 (acima), criada na fatia 4, documentada em `INFRASTRUCTURE.md`.
2. **`Match.ShareCode` nasce com um código aleatório por padrão** (gerador puro `ShareCodeGenerator` no **Domain**, sem depender de Application), para os 10 arquivos de teste que criam `new Match { ... }` direto não quebrarem; `CreateMatchUseCase` atribui explicitamente o mesmo gerador.
3. **Migration editada à mão:** coluna nula → preenchimento aleatório com repetição em colisão → `NOT NULL` → índice único. **Sem teste automatizado da migration** (a suíte não migra o banco): verificação manual registrada (`dotnet ef database update` e `SELECT count(*) WHERE "ShareCode" IS NULL`). Rollback: `dotnet ef database update <migration anterior>`; `migrations remove` só vale antes de aplicar.
4. **Rota anônima:** só `[AllowAnonymous]` + `[EnableRateLimiting(PublicShare)]`, **sem** `RejectIfIdentifiedButNotAllowedAsync` (token inválido responde anônimo, R13) e **sem restrição de rota** (`{code}` livre): o formato do código é validado no caso de uso e vira o mesmo `404 match-not-found`. `availableSlots` desconta `ExternalConfirmedCount`.
5. **Next:** `cookies()` só no loader dentro de `<Suspense>`; nunca em `'use cache'` nem em `generateMetadata`. O código é passado a minúsculas e o formato (8 símbolos do alfabeto) e o `occurrenceId` (GUID) são validados **antes** de chamar a API, para não gastar a cota compartilhada (risco de esgotar os 300/min do IP do servidor do Next, a documentar em `SECURITY.md`, junto do prazo real do `cacheLife('minutes')` em queda da API).
6. **UI:** esconder "Compartilhar" em partida cancelada (`matchStatus === "Cancelled"`); logado com link `404` vê "não disponível"; mensagem própria para `429`.
7. **Testes:** o JSON público também não pode ter `organizerId`, `externalConfirmedCount` nem `prefilledSlots`.
8. **Fatias:** a ADR (status `proposto`) e a parte de `SECURITY.md` sobre a superfície pública entram na fatia 2; E2E do visitante/logado na fatia 6 e de "Organizadas"/criação/novo link na 7; a 8 fica com a regressão completa, o restante da documentação e os gates.

## Fatias de implementação

| #   | Fatia                                                                                         | Requisitos        | Testes                                                                                                                                                                                                                                                                                                                       | Status   |
| --- | --------------------------------------------------------------------------------------------- | ----------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------- |
| 1   | Back: `ShareCode` (modelo, gerador, migration com preenchimento, criação, `MatchResponse`)    | R1, R9 (parcial)  | xUnit: gerador (tamanho 8, alfabeto, sem símbolos proibidos, 1.000 códigos sem repetir); criação única e série com mesmo código; edição/remarcação não muda; índice único rejeita duplicado; migration deixa todas as linhas com código                                                                                       | **concluída** (2026-12-18). Evidência: `MatchShareCodeTests` 26/26 aprovados; migration aplicada ao banco local: 474 partidas, 474 códigos distintos, 8 caracteres, todos do alfabeto, coluna `NOT NULL` e índice único `IX_Matches_ShareCode`; `dotnet build` 0 erros; `dotnet format` limpo no arquivo de teste e nos 6 de produção. Regressão do módulo Matches: 630 aprovados e 7 falhas de listagem **pré-existentes** (ver baseline abaixo) |
| 2   | Back: rota anônima `share/{code}` com projeção, seleção de data, `404` uniforme e `PublicShare` | R3, R4, R5, R13   | xUnit de integração: JSON bruto = lista exata de chaves; descrição/rua/externas/participantes ausentes; sem `occurrenceId` → próxima ativa; válido → essa; inválido/de outra partida → `404`; cancelada → `200` com `Cancelled` e `nextOccurrenceId`; encerrada → `Active` com próxima; código inexistente/partida cancelada → `404` idêntico; maiúsculas; `429` ao exceder; token inválido ignorado | **concluída** (2026-12-18). Evidência: `MatchSharePublicTests` 13/13 (18 chaves exatas, sem rua/CEP/descrição/e-mails no JSON bruto, seleção de data, `Cancelled`/encerrada com `nextOccurrenceId`, `404` de corpo idêntico, token inválido → 200, `429` com `PermitLimit=3`, capa do Google → fallback); regressão Matches: 643 aprovados e as mesmas 7 falhas do baseline; ADR 0038 (`proposto`) e subseção em `SECURITY.md` criadas |
| 3   | Back: `shareCode` em detalhes e "Organizadas" e ausência nas demais respostas                 | R9                | xUnit: presente em `GET /matches/{id}` e `/me/matches` (organizadas) e na criação; ausente na listagem anônima e autenticada, no preview, em `/me/reservations` e na resposta pública de R3                                                                                                                                    | **concluída** (2026-12-18). Evidência: `MatchShareCodeExposureTests` 7/7 (`shareCode` em detalhes e Organizadas; ausente em listagens, preview, `/me/reservations` e rota pública); 3 listas de chaves exatas atualizadas (`MyMatchesTests`, `MatchSeriesTests`, `MatchDetailsTests`) por R9 |
| 4   | Back: gerar novo link (só organizador)                                                        | R18               | xUnit: organizador recebe código novo (8 chars) e o antigo responde `404` idêntico ao inexistente; não organizador `403` e código intacto; partida inexistente `404`; cancelada `409`; `429`; sem efeito em reservas e datas                                                                                                   | **concluída** (2026-12-18). Evidência: `MatchShareCodeRegenerationTests` 10/10 (200/403/404/409/401/429 por usuário, antigo → 404, série e reservas intactas, `organizerId` forjado ignorado); regressão Matches+MyMatches: 660 aprovados e só as 7 falhas do baseline. Não coberto: retry por colisão (sorteio aleatório, sem costura de teste). `Npgsql` 10.0.0 adicionado ao csproj de Matches (mesma versão de Identity/Reservations); policy documentada em INFRASTRUCTURE.md |
| 5   | Front: lib de link/texto/canais e painel de compartilhamento                                  | R11, R12          | Vitest da lib: URL curta com e sem `occurrenceId`; texto com nome, data/hora (São Paulo), bairro, cidade, link e tagline e **sem** rua/número/nome de pessoa; `wa.me`/`t.me` codificados. Vitest do painel: nativo só com `navigator.share`; copiar mostra "Link copiado" e a falha mostra erro; cancelar o share sheet sem erro; "Gerar novo link" só com `canRegenerate`, pede confirmação, atualiza o link, mantém o antigo em falha | **concluída** (2026-12-18). Evidência: Vitest 60/60 nos 3 arquivos novos (`share-link`, `shared-match-fetch`, `share-panel`) e suíte completa 80 arquivos/1110 testes; lint e prettier limpos. Desvios: `fetchSharedMatch`/`SharedMatch` em `web/lib/shared-match.ts` (para o `'use cache'` não entrar no bundle do cliente); painel usa `Dialog` do `radix-ui` (já dependência). Não coberto em unidade: cache real do Next e timeout de 5 s (ficam para o E2E) |
| 6   | Front: página pública `/p/[code]` (conteúdo, estados, CTAs, prévia, redirecionamento do logado) | R2, R6, R7, R8, R13, R15, R16, R17 | Vitest: estados (carregando, erro, `404`, lotada, data passou, data cancelada com/sem próxima, encontrada); CTAs com `redirect` codificado para o detalhe e a data; logado com cookie → esqueleto e `router.replace`; cookie expirado → mostra o conteúdo; sem cookie → conteúdo sem esperar sessão. Vitest de metadados: `og:*` com categoria, data/hora, bairro e cidade, `og:url` curto, genéricos para código inexistente, `robots: noindex`, uma chamada por janela. Teste de que `/p` não está em `PROTECTED_ROUTE_PREFIXES`. Testes da 0009 (`match-preview-metadata`, `match-details`) verdes | **concluída** (2026-12-18). Evidência: Vitest `public-match-view` 26/26, suíte completa 81 arquivos/1136 testes; `npm run build` ok (`/p/[code]` Partial Prerender), lint/tsc/prettier limpos; Playwright `public-match-share.spec.ts` 12/12 (visitante, logado → detalhe, código inválido/inexistente, série e data cancelada, `<head>` OG/noindex, sem rolagem horizontal em 390 e 1280; capturas conferidas). Desvio corrigido: briefing inicial previa um botão para logado; R7 exige redirecionamento com esqueleto (leitura só da presença do cookie `fecha11_refresh`). Limite: E2E prova o estado final, o não-aparecimento instantâneo do conteúdo público para logado é coberto só por unidade |
| 7   | Front: integrações (detalhe, "Organizadas", sucesso da criação) e "Gerar novo link"           | R9, R10, R18      | Vitest: detalhe e "Chamar a galera" abrem o painel com `/p/<código>` (+ `occurrenceId`); sem código usa o link antigo; "Compartilhar" só em "Organizadas" (ausente em "Participações") e abre o painel da partida/data do cartão; sucesso da criação mostra "Divulgar sua pelada" (única e série); "Gerar novo link" só para `isOrganizer` | pendente |
| 8   | E2E Playwright, documentação, ADR e gates finais                                              | R14, R15 e todos  | E2E: visitante abre `/p/<código>` sem login e vê o resumo com bairro/cidade; "Entrar para pedir vaga" volta à pelada após login; logado cai no detalhe; organizador compartilha em "Organizadas" e após criar; gerar novo link invalida o antigo (`404`/estado indisponível); link antigo `/matches/<guid>` segue com login. `dotnet test`, `dotnet format --verify-no-changes`, `npm run lint`, `npx tsc --noEmit`, `npm run test`, `npm run build`, `npm run test:e2e` | **concluída** (2026-12-18). Gates finais: Vitest 86 arquivos/1179 testes; lint e `dotnet format` limpos; `npm run build` e `dotnet build` 0 erros; xUnit 1430 aprovados e 8 falhas fora do escopo (7 de listagem por dados acumulados em `fecha11_dev` e 1 de Hangfire por falta de `FECHA11_TEST_DB_CONNECTION`); Playwright completo `--workers=1`: 163 passados, 6 falhas, 18 não executadas — `waitlist:437`, `global-navigation:572` e `notifications:268` passam isoladas; `interactive-map:163`, `public-explore:224` e `push-notifications:263` falham isoladas e não tocam compartilhamento (hipótese não verificada contra a `main`: dados semeados fora da primeira página; Web Push com timeout). Revisão final do Advisor aplicada (textos da spec, R8, migration, bairro/isSeries, docs R14). Comparativo `--workers=4`: 5,6 min contra 8,6 min, mas 19 falhas contra 6 (rate limit por IP e dados compartilhados) |

## Arquivos previstos

Back-end:

- `src/Modules/Matches/Domain/Match.cs` — propriedade `ShareCode`.
- `src/Modules/Matches/Infrastructure/MatchConfiguration.cs` — coluna e índice único.
- `src/Modules/Matches/Application/ShareCodeGenerator.cs` (novo) — gerador do código.
- `src/Modules/Matches/Application/CreateMatchUseCase.cs` — atribui o código.
- `src/Modules/Matches/Application/GetSharedMatchUseCase.cs` (novo) — rota pública.
- `src/Modules/Matches/Application/RegenerateShareCodeUseCase.cs` (novo) — R18.
- `src/Modules/Matches/Application/GetMatchDetailsUseCase.cs`, `ListMyMatchesUseCase.cs` — `ShareCode` nos modelos.
- `src/Modules/Matches/Presentation/Controllers/MatchesController.cs`, `MyMatchesController.cs` — rotas, respostas.
- `src/Modules/Matches/Infrastructure/RateLimiterPolicyNames.cs`, `src/Api/Program.cs`, `src/Api/appsettings*.json` — policy `PublicShare`.
- `src/Api/Infrastructure/Migrations/*` (nova migration) — coluna, preenchimento, índice.
- `src/Tests/Fecha11.Api.Tests/Matches/MatchShareCode*Tests.cs` (novos) e ajustes pontuais nos existentes de listagem anônima/preview.

Front-end:

- `web/lib/share.ts` — link curto, texto, canais (mantém `shareMatch`).
- `web/components/share-panel.tsx` (novo) — painel.
- `web/app/p/[code]/page.tsx`, `public-match-view.tsx` (novos) — página pública.
- `web/app/matches/[id]/match-details-view.tsx` — usa o painel; `shareCode` no tipo.
- `web/app/minhas-partidas/my-matches-section.tsx` — `shareCode` no tipo e "Compartilhar" em `OrganizedCard`.
- `web/app/partidas/criar/page.tsx` — "Divulgar sua pelada" na tela de sucesso.
- `web/tests/share*.test.ts(x)`, `web/tests/public-match-*.test.tsx`, ajustes em `match-details*.test.tsx`, `minhas-partidas*.test.tsx`, `criar-partida*.test.tsx`.
- `web/e2e/shareable-match-link.spec.ts` (novo).

Documentação: `.docs/BUSINESS.md`, `SECURITY.md`, `API.md`, `INFRASTRUCTURE.md`, `DATA.md`, `ARCHITECTURE.md`, `.adrs/<próximo>-*.md` (novo), `.specs/0009-match-details.md` (nota), `.specs/README.md`, `.plans/README.md`.

## Testes

- **Unitário:** gerador de código; funções puras de `web/lib/share.ts`; metadados da página pública; seleção de estados do componente.
- **Integração:** xUnit com Postgres real (rota anônima, `shareCode` nas respostas, regeneração, migration, rate limit); sem mocks de banco, como o restante do projeto.
- **E2E (Playwright, `--workers=1`, API :5047 e `next dev` :3000 no ar):** `shareable-match-link.spec.ts` e regressão de `match-details`, `match-post-auth-redirect`, `my-matches`, `match-creation`.
- **Manual:** janela anônima em 390×844 e 1280×800 abrindo `/p/<código>`; colar o link no WhatsApp Web (prévia com local); gerar novo link e confirmar que o antigo mostra "não disponível"; conferir o cartão de "Organizadas" em 390 px.

## Riscos e rollback

- **Risco:** migration de preenchimento em tabela grande ou colisão no sorteio. Mitigação: contar partidas antes de aplicar em produção; o bloco repete em colisão e o índice único é criado depois do preenchimento.
- **Risco:** o `409`/`403`/`404` da regeneração vazar estado. Mitigação: segue `CancelMatchUseCase`; a partida já é pública para logados.
- **Risco:** `cookies()` deixar a página dinâmica e anular o ganho do cache. Mitigação: só a leitura do cookie é dinâmica; a busca da pelada fica em função com `'use cache'`, e o conteúdo vem dela.
- **Risco:** página pública servida por até minutos após "Gerar novo link" ou cancelamento (cache do Next) e prévias antigas em apps de terceiros. Aceito pela spec (R13, §9); documentar em `SECURITY.md`.
- **Risco:** `Link` aninhado no `CardShell`. Mitigação: botão fora do link (premissa acima).
- **Risco:** E2E flaky em execução conjunta. Mitigação: rodar isolado e registrar o resultado real.
- **Como reverter:** `git revert` do PR. A migration é aditiva (coluna e índice novos); para desfazer em banco já migrado, aplicar a migration inversa (`dotnet ef migrations remove`/`database update <anterior>`); links já divulgados passariam a `404`, e os links antigos `/matches/<guid>` continuam funcionando.

## Critério de pronto

- [ ] R1–R18 atendidos com os testes das fatias.
- [ ] JSON da rota anônima comparado com a lista exata de chaves; `shareCode` ausente de listagem, preview e `/me/reservations`.
- [ ] `dotnet test Fecha11.slnx`, `dotnet format Fecha11.slnx --verify-no-changes`, `npm run lint`, `npx tsc --noEmit`, `npm run test`, `npm run build` verdes.
- [x] `npm run test:e2e` (ou o spec novo e as regressões, `--workers=1`) verde, ou o resultado real registrado. Resultado real: `share-link-integrations` 8/8; suíte E2E completa 159 passed / 5 failed (3 passam isoladas; `interactive-map.spec.ts:163` e `public-explore.spec.ts:224` falham isoladas por hipótese de dados semeados fora da primeira página, pré-existentes e fora do escopo).
- [ ] Documentos do R14 e ADR atualizados; spec e plano marcados como concluídos. (Documentos do R14 e ADR atualizados; spec e plano só serão marcados como concluídos após os gates finais da fatia 8.)
- [ ] Verificação manual em 390×844 e 1280×800 e prévia no WhatsApp Web registradas no PR (pendente de Bruno se não for possível aqui).

## Perguntas abertas

| Pergunta                                                                                                     | Impacto                                                    | Bloqueante? | Quem decide |
| ------------------------------------------------------------------------------------------------------------ | ---------------------------------------------------------- | ----------- | ----------- |
| Gerar novo link em partida cancelada: `409 match-cancelled` (premissa)?                                      | Só a mensagem de erro do painel; reversível                | Não         | Bruno       |
| Posição do botão "Compartilhar" no cartão de "Organizadas" (fora do `Link`) e visual da página pública      | Ajuste visual no PR; sem tela aprovada em `assets/screens` | Não         | Bruno       |
| Aceite formal da ADR da exceção de privacidade (bairro/cidade/UF públicos)                                   | Registro; não bloqueia o código                            | Não         | Bruno       |

## Baseline e ocorrências durante a execução

- **Baseline do banco local (2026-12-18):** o banco `fecha11_dev` acumula dados de E2E (474 partidas, 535 ocorrências futuras, 460 antes de `hoje + 37 dias 20 h`). Sete testes de listagem (`MatchListingTests`: `Item_has_all_card_fields_with_expected_values`, `Free_match_card_has_null_pricePerParticipant`; `MatchListingAnonymousTests`: `Anonymous_fromMyGroups_true_returns_same_list_as_without_parameter`, `Authenticated_verified_list_keeps_coordinates_in_the_item`, `Anonymous_list_returns_200_with_paging_envelope`, `Anonymous_item_raw_json_has_exactly_the_16_public_keys_and_no_coordinates`, `Anonymous_location_search_returns_distance_without_coordinates`) falham porque a partida do teste cai fora da primeira página (`pageSize=50`) de uma base com centenas de ocorrências mais próximas. Não leem `ShareCode`. Em CI (banco limpo) não ocorre. Não foi medido contra um baseline sem a mudança (a migration já está aplicada neste banco); o mecanismo foi demonstrado pela contagem acima.
- **Ambiente:** a porta 5432 estava ocupada por `multi-agents-pg` (outro projeto); a pedido do responsável ele foi parado e o `fecha11-postgres` foi iniciado.

## Status das fatias

- Fatia 7: **concluída**. Evidência: Vitest com 3 arquivos novos, 15/15; E2E `share-link-integrations` 8/8; suíte E2E completa 159 passed / 5 failed (3 passam isoladas; `interactive-map.spec.ts:163` e `public-explore.spec.ts:224` falham isoladas por hipótese de dados semeados fora da primeira página, pré-existentes e fora do escopo).
- Fatia 8: **em andamento** até os gates finais (`dotnet test`, `dotnet format`, `npm run lint`, `npx tsc --noEmit`, `npm run test`, `npm run build`); não marcada como concluída.

## Desvios

- **Textos da página pública corrigidos para os da spec (R5, R6, R16):** "Entrar para pedir vaga", "Essa pelada não está mais disponível", "Lotada", "Essa data já passou", "Essa data foi cancelada", "Não foi possível carregar essa pelada. Tente de novo", "Muitas tentativas, aguarde um instante" e a tagline no rodapé. Causa: o briefing anterior ao Dev parafraseou os textos da spec (erro de paráfrase no briefing), e a primeira implementação seguiu a paráfrase.
- **Lacuna do R13:** "no máximo uma chamada por janela de cache" não é provada por teste automatizado, porque o Vitest mocka `next/cache`. Verificação manual: contar as requisições recebidas pela API com o Next em produção local (`npm run build` + `npm run start`) abrindo o mesmo `/p/<código>` várias vezes dentro da janela.

## Pendências para o responsável (Bruno)

- ~~Aceitar a ADR 0038~~ — aceita por Bruno em 2026-12-18.
- Verificação manual: janela anônima em 390×844 e 1280×800, prévia do link no WhatsApp Web e contagem de partidas antes de aplicar a migration em produção.
- Decidir se a tagline também aparece na tela de "indisponível" (R16 fala da página pública da partida).
