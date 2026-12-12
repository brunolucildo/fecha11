# Plano — Avaliações da partida/organizador

- **Status:** rascunho (aguardando validação do Advisor e aprovação do Bruno)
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
| `POST /api/v1/occurrences/{occurrenceId}/reviews` (`EmailVerified`) | `{ rating: 1–5, comment?: string ≤ 500 }` | `201` (criou) ou `200` (atualizou) `{ rating, comment, createdAt, canEditUntil }`; `400 invalid-review`; `404`; `403 review-not-participant`; `403 review-own-match`; `409 review-occurrence-not-ended`; `409 review-occurrence-cancelled`; `409 review-edit-window-closed`; `429` |
| `GET /api/v1/occurrences/{occurrenceId}/reviews/mine` | — | `200` `{ canReview, reason?, review? }` (`reason` = código acima quando `canReview` é falso; `review` com `canEdit`) |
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
| 1 | Módulo `Reviews`: entidade, configuração, FKs no host, migration `AddReviews`, `OccurrenceSummary.EndsAt`, `IOrganizerRatingLookup`, ADR 0025 | base | Integração: migration aplica; unicidade (ocorrência, autor); check 1–5; FKs | pendente |
| 2 | API de avaliar e consultar (`POST`, `GET mine`): regras, upsert, janela, rate limit | R1, R2, R3, R5, R6, R7, R8 | Integração: avaliação válida; sem reserva; organizador; antes do término; cancelada; reenviar atualiza; edição dentro/fora da janela; validações; concorrência; 401/403 | pendente |
| 3 | Agregado e recebidas: `IOrganizerRatingLookup`, `organizerRating` em detalhes e listagem, `GET /me/reviews/received` | R4, R7 | Integração: média correta, sem avaliações → `null`, isolamento do comentário (nunca autor; só o organizador), paginação, sem N+1 | pendente |
| 4 | Front: `lib/reviews.ts`, `ReviewForm`, nota nos cards/detalhes, "Avaliações recebidas" em `/perfil` | R1–R7 | Vitest dos estados (formulário, janela, vazio, erro) | pendente |
| 5 | E2E Playwright, docs (`API`, `DATA`, `SECURITY`, `ARCHITECTURE`, `TESTING`, `QA`, `BUSINESS` se preciso), gates finais | todos | E2E: jogar → ocorrência passada → avaliar → média na partida → organizador vê em `/perfil` | pendente |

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
