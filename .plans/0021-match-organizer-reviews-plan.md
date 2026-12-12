# Plano — Avaliações da partida/organizador

- **Status:** concluído (fatias 1–5; falta aceite do ADR 0025 e push/PR, a pedido de Bruno); Bruno aprovou em 2026-12-12 e autorizou seguir sem pausas; A2 confirmada na opção (d)
- **Slug:** match-organizer-reviews
- **Spec:** `.specs/0021-match-organizer-reviews.md`
- **Data:** 2026-12-12
- **Branch:** `feat/0021-match-organizer-reviews` (a partir da `main` em `a7085bc`)
- **Iteração:** `não` (política do projeto): parar ao fim de cada fatia e perguntar. Pendência bloqueante continua parando tudo.

## Contexto

- `0010`/`0011` dão a reserva `Confirmed` (o organizador também tem uma, `0010` R12); `0006`/`0013` dão a ocorrência (`StartsAt`, `EndsAt`, `Status`) e o organizador. `IOccurrenceSummaryLookup` (`MatchId`, `Name`, `StartsAt`, `MatchStatus`, `OccurrenceStatus`, `OrganizerId`) e `IReservationStatusLookup.GetMyReservationAsync` já são os contratos cross-module para ler isso; `OccurrenceSummary` ainda não traz `EndsAt`.
- Os detalhes da partida (`GetMatchDetailsUseCase`) já listam todas as ocorrências (inclusive passadas) e aceitam `?occurrenceId=`; hoje devolvem só `OrganizerDisplayName` (nunca o `OrganizerId`, decisão de privacidade das specs 0008/0009). Não existe perfil público de organizador.
- **Decisões do Bruno (2026-12-12, quiz):** (1) reputação exibida **só como agregado na partida** (cards e detalhes), sem perfil público e sem expor `OrganizerId`; o organizador vê as próprias avaliações em `/perfil`; (2) o **comentário é privado**: só o organizador avaliado (sem nome do autor) e o próprio autor o leem; a nota entra na média pública. Por isso o `GET /api/v1/organizers/{id}/reviews` da spec vira `GET /api/v1/me/reviews/received`.

## Objetivo

Quem jogou (reserva `Confirmed`, exceto o próprio organizador) avalia a ocorrência depois que ela termina, com nota 1–5 e comentário opcional; a média do organizador aparece nos cards e detalhes das partidas dele; a avaliação é editável por 7 dias.

## Não-objetivos

Avaliação entre jogadores; organizador avaliar participantes; resposta pública do organizador; perfil público; comentário público; moderação/denúncia (o modelo não impede adicionar depois); notificação ao organizador sobre avaliação nova; ordenação/filtro por nota na busca.

## Requisitos (da spec)

R1 avaliar após o término; R2 só quem participou, nunca o organizador; R3 uma por participante por ocorrência (reenviar atualiza); R4 média do organizador; R5 editar até 7 dias; R6 recusar antes do término. Acrescentados por este plano: R7 comentário privado (decisão do Bruno); R8 ocorrência/partida cancelada não é avaliável.

## Fluxos e estados

- **Avaliar:** `/matches/{id}?occurrenceId=…` de uma ocorrência encerrada em que o usuário tem reserva `Confirmed` (e não é o organizador) mostra "Avaliar esta partida": estrelas 1–5 (grupo de rádio acessível) + comentário opcional (≤ 500) → enviar → "Avaliação enviada". Com avaliação existente: mostra a nota/comentário e "Editar" enquanto a janela estiver aberta; depois, só leitura com aviso.
- **Vazio:** organizador sem avaliações → "Sem avaliações ainda" (nunca "0 estrelas").
- **Erro:** mensagens específicas por código (não participou, é o organizador, ainda não terminou, cancelada, janela fechada, rede).
- **Organizador:** `/perfil` mostra "Avaliações recebidas": média, total e lista (partida, nota, comentário, data), sem autor.

## Dados

`Reviews`: `Id`, `OccurrenceId`, `AuthorId`, `OrganizerId` (desnormalizado do momento da avaliação; evita junção cross-module nas médias), `Rating smallint` (check 1–5), `Comment varchar(500) null`, `CreatedAt`, `UpdatedAt`. Índice único `(OccurrenceId, AuthorId)`; índice `(OrganizerId)`. FKs (`AuthorId`, `OrganizerId` → `AspNetUsers`; `OccurrenceId` → `MatchOccurrences`) só no host (`CrossModuleRelationships`), `Restrict` (usuários são anonimizados, nunca apagados; ocorrência não é apagada). Média calculada na consulta (agregação por `OrganizerId`, em lote), sem coluna desnormalizada. Retenção: a avaliação (nota + comentário) permanece enquanto a conta existir; na anonimização, o comentário do autor deve ser apagado e a nota mantida sem vínculo ao autor (registrar em `DATA.md`/`SECURITY.md`; rotina futura).

## Módulo e contratos

Novo módulo `src/Modules/Reviews` (`Domain`, `Application`, `Infrastructure`, `Presentation`), sem referência a outro módulo (ADR 0003/0007/0008). Contratos em `Shared`: `OccurrenceSummary` ganha `EndsAt`; novo `IOrganizerRatingLookup.GetAsync(organizerIds)` → `OrganizerRating(Average, Count)` (implementado em Reviews, consumido por Matches para os cards e detalhes). Reviews consome `IOccurrenceSummaryLookup` e `IReservationStatusLookup`.

## API

| Rota | Corpo | Resposta |
|---|---|---|
| `POST /api/v1/matches/{id}/occurrences/{occurrenceId}/reviews` (`EmailVerified`) | `{ rating: 1–5, comment?: string ≤ 500 }` | `201` (criou) ou `200` (atualizou) `{ rating, comment, createdAt, canEditUntil }`; `400 invalid-review`; `404`; `403 review-not-participant`; `403 review-own-match`; `409 review-occurrence-not-ended`; `409 review-occurrence-cancelled`; `409 review-edit-window-closed`; `429` |
| `GET /api/v1/matches/{id}/occurrences/{occurrenceId}/reviews/mine` | — | `200` `{ canReview, reason?, review? }` (`reason` = código acima quando `canReview` é falso; `review` com `canEdit`) |
| `GET /api/v1/me/reviews/received?page&pageSize` | — | `200` `{ average, count, items[{ occurrenceId, matchId, matchName, rating, comment, createdAt }], page, pageSize, hasNextPage }`, sem autor |
| Detalhes e listagem de partidas | — | ganham `organizerRating: { average, count } \| null` |

Ocorrência inexistente ou de outra pessoa não vaza nada: `404` uniforme quando a ocorrência não existe; quem não participou recebe `403` sem dado da partida.

## Decisões e premissas

- **D1** — Módulo novo `Reviews` (em vez de pôr em Reservations/Matches): evita acoplar duas fatias e segue o padrão por módulo. ADR 0025.
- **D2** — Janela de 7 dias conta a partir do **primeiro envio** (`CreatedAt`), não do último edit (premissa da spec, não confirmada).
- **D3** — Sem prazo máximo para avaliar após o término (premissa não confirmada).
- **D4** — Média exibida com 1 casa decimal (`4,6`) e total ("12 avaliações"); aparece desde a primeira avaliação (sem mínimo; premissa não confirmada, risco de nota enviesada com n pequeno aceito).
- **D5** — Ocorrência cancelada (ou partida cancelada) não é avaliável (R8, premissa).
- **D6** — Upsert por SQL (`INSERT … ON CONFLICT (OccurrenceId, AuthorId) DO NOTHING` + `UPDATE` guardado pela janela), sem corrida entre dois envios.
- **D7** — Comentário higienizado (caracteres de controle viram espaço, espaços normalizados, trim; vazio vira `null`).
- **D8** — A nota do organizador não é filtro nem ordenação na busca (fora do escopo).

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Módulo `Reviews`: entidade, configuração, FKs no host, migration `AddReviews`, `OccurrenceSummary.EndsAt`, `IOrganizerRatingLookup`, ADR 0025 | base | Integração: migration aplica; unicidade (ocorrência, autor); check 1–5; FKs | **concluída** — módulo `Reviews` registrado (csproj, slnx, Api, `AddApplicationPart`, `AddReviewsModule`, DbContext, 3 FKs Restrict, rate limiter `ReviewMutations`), migration `AddReviews`, `OccurrenceSummary.EndsAt`, `IOrganizerRatingLookup`, ADR 0025 `proposto`; `ReviewsFoundationTests` 6/6; desvio: índice por organizador sem `INCLUDE (Rating)` (exigiria o provider Npgsql nos módulos); `CleanupAsync` de teste apaga `Reviews` antes |
| 2 | API de avaliar e consultar (`POST`, `GET mine`): regras, upsert, janela, rate limit | R1, R2, R3, R5, R6, R7, R8 | Integração: avaliação válida; sem reserva; organizador; antes do término; cancelada; reenviar atualiza; edição dentro/fora da janela; validações; concorrência; 401/403 | concluída — `ReviewsApiTests` 31/31; filtro Reviews+Matches 575/575; `dotnet format` ok; endpoint dev `move-to-past` testado (404 em Production) |
| 3 | Agregado e recebidas: `IOrganizerRatingLookup`, `organizerRating` em detalhes e listagem, `GET /me/reviews/received` | R4, R7 | Integração: média correta, sem avaliações → `null`, isolamento do comentário (nunca autor; só o organizador), paginação, sem N+1 | concluída — `ReviewsAggregateTests` 3/3; Reviews+Matches 578/578; `dotnet format` ok; campo `organizerRating` adicionado às listas de campos esperados de `MatchDetailsTests`/`MatchSeriesTests` |
| 4 | Front: `lib/reviews.ts`, `ReviewForm`, nota nos cards/detalhes, "Avaliações recebidas" em `/perfil` | R1–R7 | Vitest dos estados (formulário, janela, vazio, erro) | concluída — Vitest 803/803 (3 arquivos novos); lint, tsc e build ok. Desvio: o CTA "Avaliar" em /minhas-partidas não foi criado — o card do histórico já leva à tela de detalhes, onde o formulário aparece (A11) |
| 5 | E2E Playwright, docs (`API`, `DATA`, `SECURITY`, `ARCHITECTURE`, `TESTING`, `QA`, `BUSINESS` se preciso), gates finais | todos | E2E: jogar → ocorrência passada → avaliar → média na partida → organizador vê em `/perfil` | concluída — E2E `match-reviews.spec.ts` 5/5; regressão E2E (detalhes, listagem, minhas partidas, perfil) verde; backend completo 1105/1105; Vitest 803/803; lint, tsc, build e `dotnet format` ok; docs atualizadas |

## Testes

Integração com Postgres real (relógio fixo via `TimeProvider` para "ocorrência encerrada" e janela de 7 dias; ocorrências passadas inseridas por fixture). Vitest dos estados da UI. E2E Playwright (ocorrência passada criada por fixture de teste/endpoint de dev ou semeada no banco do E2E; confirmar na fatia 5 como as specs anteriores semeiam passado).

## Riscos e rollback

- Migration aditiva (nova tabela), rollback = reverter código; `Down` destrutivo após uso real.
- `OccurrenceSummary` muda de forma (campo novo): um único construtor no código; contrato interno, sem versão externa.
- N+1 no agregado: `IOrganizerRatingLookup` em lote por página de listagem.
- Aplicar a migration em produção antes do deploy.

## Critério de pronto

Gates de `QA.md` verdes (back, front, E2E); ADR 0025 `proposto`; docs atualizadas; spec e plano com status final.

## Perguntas abertas

Nenhuma bloqueante. Premissas D2–D5 aguardam confirmação (registradas acima).

## Revisão do Advisor (prevalece sobre o texto acima)

Veredito: APROVADO COM AJUSTES; nenhuma pendência bloqueante, desde que A1 entre antes da fatia 1 e A2 seja confirmada pelo Bruno.

- **A1 — Spec × plano:** a spec é atualizada (R4/AC de vazio falam da partida e de `/perfil` do organizador; §7 troca a rota pública por `GET /me/reviews/received`; entram R7 e R8; aviso ⚠ removido; §12 registra as decisões de 2026-12-12). Feito antes da fatia 1.
- **A2 — Cancelar depois do término:** `CancelOccurrenceUseCase`/`CancelMatchUseCase` permitem cancelar após o início; com D5 o organizador poderia impedir novas avaliações. **Premissa vetável (opção d):** cancelada não é avaliável nem editável, mas as avaliações já feitas continuam na média e em "recebidas". Risco registrado em `SECURITY.md`. Alternativa (muda a 0014): proibir cancelar depois de `EndsAt`. Teste: avaliar → cancelar → nota na média e `POST` = `409 review-occurrence-cancelled`.
- **A3 — Rotas:** `POST`/`GET mine` em `/api/v1/matches/{id}/occurrences/{occurrenceId}/reviews[/mine]` (segue a convenção de reservas e o rewrite `/api/v1/matches/*` existente); ocorrência de outra partida = mesmo `404`; `[Authorize(Policy = EmailVerified)]` na classe toda.
- **A4 — Upsert:** um único `INSERT … ON CONFLICT ("OccurrenceId","AuthorId") DO UPDATE … WHERE "CreatedAt" > @now - interval '7 days' RETURNING (xmax = 0) AS inserted, "CreatedAt"`; zero linhas = `409 review-edit-window-closed`; `inserted` decide 201/200; `CreatedAt` nunca é sobrescrito; `@now` sempre do `TimeProvider`; índice único não parcial. Fronteiras: elegível com `EndsAt <= now`; editável com `now < CreatedAt + 7d`; `canEditUntil = CreatedAt + 7d`. Ordem fixa de erros: `400` → `404` → `403 own-match` → `403 not-participant` → `409 cancelled` → `409 not-ended` → `409 window-closed`. Sem trava de ocorrência (não escreve reserva nem contador); registrado no ADR 0025.
- **A5 — LGPD:** autor anonimizado: `Comment = NULL` (`AuthorId` fica apontando para a conta anonimizada); organizador anonimizado: `Comment = NULL` nas linhas dele. Comentário nunca em log nem em erro (o `400` não ecoa o texto); a UI não promete anonimato ("o organizador lê o comentário sem o seu nome"); risco de reidentificação em ocorrência pequena documentado; "recebidas" mostra só a data.
- **A6 — E2E com passado:** endpoint só de `Development` `POST /api/v1/dev/occurrences/{id}/move-to-past` (desloca `StartsAt`/`EndsAt`), `404` fora de `Development` com teste. Entra na fatia 2.
- **A7 — Registro do módulo (fatia 1):** csproj no molde de Notifications (sem Hangfire/WebPush), `Fecha11.slnx`, `ProjectReference` em `Fecha11.Api.csproj`, `AddApplicationPart` e `AddReviewsModule()` em `Program.cs`, `ApplyConfigurationsFromAssembly` em `Fecha11DbContext`, três FKs `Restrict` em `CrossModuleRelationships`, `RateLimiterPolicyNames.ReviewMutations` (`RateLimiting:ReviewMutations:PermitLimit`, padrão 10, por `NameIdentifier`, só no `POST`, teste de 429), `ARCHITECTURE.md` e ADR 0007 (9º módulo), contratos em `src/Shared/Contracts/Reviews/`, `EndsAt` no fim de `OccurrenceSummary` com `<param>`.
- **A8 — Agregado:** `IOrganizerRatingLookup.GetAsync(IReadOnlyCollection<Guid>)` → `IReadOnlyDictionary<Guid, OrganizerRating>`; lista vazia não consulta; uma consulta `GROUP BY "OrganizerId"`; ausente = `organizerRating: null`; média arredondada no back (1 casa, `AwayFromZero`); índice `(OrganizerId) INCLUDE (Rating)`; o preview anônimo **não** recebe `organizerRating`; `/me/matches` e `/me/reservations` não mudam; `received` filtra pelo claim, pagina em SQL (`pageSize` até 50, `ORDER BY CreatedAt DESC, Id DESC`), `matchName` por chamada em lote.
- **A9 — Testes extras:** fatia 2: reserva `Pending/Waitlisted/Cancelled/Removed/Rejected` → `403 not-participant`; ocorrência de outra partida → `404`; fronteiras exatas (`now == EndsAt` aceita, `EndsAt - 1s` recusa, `CreatedAt + 7d` recusa); editar não altera `CreatedAt`; dois `POST` iniciais em paralelo = 1 linha (um 201, um 200); comentário de espaços/controles = `null`, > 500 = `400`, `rating` 0/6/decimal = `400`; `401`; `403 email-not-verified`; `429`; `mine` nunca devolve a de outro. Fatia 3: página com vários organizadores (um sem avaliações), série agregada, JSON bruto sem `organizerId`/`authorId`/nome do autor, outro participante nunca vê o comentário, nº de consultas por página constante. Fatia 4: estrelas navegáveis por teclado.
- **A10 — Status por texto:** `MatchStatus`/`OccurrenceStatus` são strings; comparar com constantes nomeadas num único ponto, com teste.
- **A11 — Front:** só chamar `GET …/reviews/mine` quando `endsAt <= now`, `myReservationStatus == "Confirmed"` e `!isOrganizer`; CTA "Avaliar" no histórico de `/minhas-partidas` (o link com `occurrenceId` já existe).
- **A12 — Higienização:** validar o tamanho **depois** de higienizar (≤ 500); remover também caracteres de formato invisíveis (bidi, zero-width).
