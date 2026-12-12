# 0025 — Avaliações da partida/organizador: módulo Reviews, comentário privado e agregado sem perfil público

- **Status:** proposto (decisões de produto do Bruno, 2026-12-12: reputação só como agregado na partida, comentário privado, cancelada não avalia mas notas já feitas ficam; ADR passa a `aceito` com a aprovação dele)
- **Data:** 2026-12-12

## Contexto

A spec `0021-match-organizer-reviews` deixa quem jogou avaliar (nota 1–5 + comentário opcional) a ocorrência depois que termina, e mostra a nota do organizador. Hoje não existe perfil público de organizador e o `OrganizerId` nunca aparece em listagem/detalhes (specs 0008/0009).

## Decisão

1. **Novo módulo `Fecha11.Modules.Reviews`** (9º módulo; o ADR 0007 falava em 8), só com `Shared` como dependência. Lê ocorrência por `IOccurrenceSummaryLookup` (que ganhou `EndsAt`) e reserva por `IReservationStatusLookup`; expõe `IOrganizerRatingLookup` (em `Shared/Contracts/Reviews`) para cards e detalhes (Matches).
2. **Tabela `Reviews`** com `OrganizerId` desnormalizado (o organizador nunca muda), `Rating smallint` com check 1–5, `Comment varchar(500)`, índice **único não parcial** `(OccurrenceId, AuthorId)` (alvo do `ON CONFLICT`) e FKs `Restrict` só no host. Média calculada em uma consulta `GROUP BY OrganizerId`, arredondada a 1 casa (`AwayFromZero`), sem coluna desnormalizada.
3. **Upsert atômico** (`INSERT … ON CONFLICT DO UPDATE … WHERE CreatedAt > now - 7 dias … RETURNING (xmax = 0)`), com `@now` do `TimeProvider`; `CreatedAt` nunca é sobrescrito (a janela de 7 dias conta do primeiro envio). Não usa a trava de ocorrência do ADR 0014: não escreve reserva nem contador, e a reserva `Confirmed` não muda depois do início.
4. **Reputação só como agregado na partida** (cards e detalhes), sem perfil público e sem expor `OrganizerId`; o organizador lê as avaliações recebidas em `/perfil` por `GET /me/reviews/received`. O preview anônimo não recebe a nota.
5. **Comentário privado:** só o organizador avaliado (sem o autor) e o próprio autor o leem; a nota entra na média pública. Nunca em log nem em mensagem de erro. Sem moderação nesta spec (não há exposição pública de texto livre).
6. **Ocorrência ou partida cancelada não aceita avaliar nem editar**, mas as avaliações já feitas continuam na média e em "recebidas" (risco: o organizador cancelar uma ocorrência já jogada para travar novas avaliações; aceito, registrado em `SECURITY.md`; a alternativa de proibir cancelar após o término mudaria a 0014).

## Alternativas consideradas

| Alternativa | Por que não |
|---|---|
| Pôr em Reservations ou Matches | Acopla duas fatias que não precisam se conhecer |
| Perfil público do organizador | Expõe `OrganizerId`, reverte a decisão de privacidade e amplia muito o escopo |
| Comentários públicos | Exige moderação/denúncia e traz risco de assédio e LGPD |
| Média em coluna desnormalizada | Divergência por edição/anonimização; a agregação é barata com o índice |
| `INCLUDE (Rating)` no índice por organizador | Exige o provider Npgsql, que os módulos não referenciam (ADR 0007/0008) |

## Consequências

- Nova tabela (migration aditiva `AddReviews`); `OccurrenceSummary` ganha `EndsAt` (contrato interno, um construtor).
- Anonimização futura: autor anonimizado → `Comment = NULL` (o `AuthorId` já aponta para a conta anonimizada); organizador anonimizado → `Comment = NULL` nas linhas dele.
- Em ocorrência pequena, o autor pode ser deduzido pelo organizador (a UI não promete anonimato).
- Aplicar a migration em produção antes do deploy.
