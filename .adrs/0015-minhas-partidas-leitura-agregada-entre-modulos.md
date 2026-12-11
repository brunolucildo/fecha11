# 0015 — Minhas Partidas: leitura agregada entre módulos, paginação em memória e classificação das reservas

- **Status:** proposto (aguarda decisão explícita de Bruno Silva; nunca `aceito` sem ela)
- **Data:** 2026-12-10

## Contexto

A spec `0012-my-matches` entrega as duas listas do usuário: **Minhas Participações** (`GET /api/v1/me/reservations`) e **Minhas Organizadas** (`GET /api/v1/me/matches`), mais a tela `/minhas-partidas`. É só leitura: nenhuma ação nova e nenhuma tabela, coluna, índice ou migration. O desafio é que cada lista mistura dados de dois módulos: as reservas moram em Reservations, e a data, o status e a capacidade da ocorrência moram em Matches. A classificação de uma reserva em seção (confirmada, pendente, histórico, cancelada) depende dos dois lados ao mesmo tempo, e o ADR 0003/0008 proíbe um módulo de referenciar entidades do outro.

Restrições herdadas: módulos só se falam por contratos em `src/Shared/Contracts` (ADR 0003); um único `DbContext` (ADR 0008); paginação `page`/`pageSize` sem `totalCount` (ADR 0011); `Pending` de partida cancelada ou passada permanece `Pending` (premissa P-B da 0011, ADR 0014), então a lista precisa decidir como mostrá-la; Postgres real em teste (ADR 0006).

## Decisão

1. **Unidade de listagem = ocorrência.** Cada item representa uma ocorrência (`occurrenceId`). Hoje há uma por partida, então o resultado é igual a "uma por partida"; a spec 0013 (recorrência) traz várias por série sem mudar o contrato.
2. **Dois contratos novos em `/Shared`, sem referência entre módulos** (Reservations não lê `MatchOccurrence`/`Match`; Matches não lê `MatchReservation`):
   - `IOccurrenceSummaryLookup.GetAsync(IReadOnlyCollection<Guid> occurrenceIds)` devolve um dicionário `OccurrenceSummary` (`matchId, name, sportCategoryId, startsAt, city, state, matchStatus, occurrenceStatus, totalCapacity, confirmedCount, organizerId`). Implementado em Matches (`OccurrenceSummaryLookup`) com **uma** consulta por lote (ocorrência + partida + localização, `Id = ANY(@ids)`), `AsNoTracking`. Só projeta cidade e UF do endereço. `OrganizerId` serve para calcular `isOrganizer` e nunca é serializado.
   - `IOccurrencePendingCountLookup.GetPendingCountsAsync(IReadOnlyCollection<Guid> occurrenceIds)` devolve id da ocorrência para contagem de reservas `Pending` (uma consulta agrupada). Implementado em Reservations (`OccurrencePendingCountLookup`).
   Registro de DI em `AddMatchesModule` e `AddReservationsModule`.
3. **`GET /me/matches` filtra e pagina no SQL (módulo Matches).** Junta ocorrência e partida com `Match.OrganizerId = @claim` (índice `Matches.OrganizerId`), aplica a seção, ordena e usa `Skip/Take(pageSize + 1)`. Só depois obtém as contagens de pendentes **da página** por `IOccurrencePendingCountLookup`. `active` = partida `Active`, ocorrência `Active`, `StartsAt > agora`, ordem `StartsAt` ascendente; `past` = partida `Cancelled` **ou** ocorrência `Cancelled` **ou** `StartsAt <= agora`, ordem `StartsAt` descendente; desempate por `OccurrenceId`.
4. **`GET /me/reservations` pagina em memória, com teto de 1.000 reservas (módulo Reservations).** O caso de uso lê só a projeção `(Id, OccurrenceId, Status, CreatedAt, UpdatedAt)` com `UserId = @claim AND Status <> 'Waitlisted'`, ordenada por `CreatedAt DESC, Id DESC` com `Take(1000 + 1)`; busca os resumos de ocorrência em lote (item 2), classifica, ordena e pagina em memória. Acima do teto: `LogWarning` **sem PII** (só o valor do teto) e o corte atinge apenas as reservas mais antigas. `now` é um único `TimeProvider.GetUtcNow()` por requisição, no caso de uso. Ocorrência ausente no lookup é descartada sem erro.
   - **Por que em memória:** a seção depende de dados de Matches (data, status da partida e da ocorrência). Paginar no SQL de Reservations exigiria join com tabelas de Matches (quebra a fronteira) ou um lookup por seção que devolvesse todos os ids antes (o mesmo custo em memória). Reservas por usuário são poucas na escala do MVP (`ARCHITECTURE.md`), então ler o conjunto do usuário e classificar em memória é barato e preserva as fronteiras.
   - **Por que 1.000:** teto de segurança para limitar memória e tempo por requisição; um usuário que o ultrapassa tem a lista truncada nas mais antigas (risco aceito e registrado em `QA.md`).
5. **Sem migration e sem índice novo.** A consulta por `UserId` de `/me/reservations` não tem índice dedicado (o índice único parcial `(UserId, OccurrenceId)` só cobre `Pending`/`Confirmed`, não as reservas terminais): é scan sequencial, aceito no MVP. **Evolução (não feita):** `IX_MatchReservations_UserId` e paginar em SQL com a classificação feita por Matches, quando houver tráfego real que justifique.
6. **Tabela de classificação de `/me/reservations` (I1).** Ordem de prioridade; cada reserva cai em exatamente uma seção; cada linha tem teste.

   | # | Condição | Seção | `reason` |
   |---|---|---|---|
   | 1 | `Waitlisted` | excluída na consulta | — |
   | 2 | reserva `Rejected` / `Cancelled` / `Removed` (o status da reserva vence) | `cancelled` | o próprio status |
   | 3 | `Pending` ou `Confirmed` com partida **ou** ocorrência `Cancelled` | `cancelled` | `MatchCancelled` |
   | 4 | `Confirmed` e ocorrência aberta (partida e ocorrência `Active`, `StartsAt > agora`) | `confirmed` | — |
   | 4 | `Confirmed` com `StartsAt <= agora` (partida e ocorrência não canceladas) | `history` | — |
   | 5 | `Pending` e ocorrência aberta | `pending` | — |
   | 5 | `Pending` com ocorrência passada | `cancelled` | `Expired` |

   Ordenação: `confirmed` e `pending` por `StartsAt` ascendente; `history` e `cancelled` por `StartsAt` descendente; desempate por `ReservationId`. Fronteira `StartsAt == agora` conta como passada (não aberta).
7. **Premissas vetáveis** (decidem só em que seção um item aparece; nada apaga ou altera dado; reversível só com código):
   - **P-A:** reserva `Pending`/`Confirmed` de partida ou ocorrência cancelada aparece em `cancelled` com `reason: MatchCancelled` (a spec não cobre a combinação).
   - **P-B:** `Pending` de ocorrência já passada aparece em `cancelled` com `reason: Expired` (fecha a lacuna deixada pela P-B da 0011).
   - **P-C (I2):** `Confirmed` passada de partida cancelada vai para `cancelled`/`MatchCancelled`, não para `history` (a spec R3 diz histórico só com partida não cancelada).
   - **P-F (I3):** em `cancelled`, só a reserva **terminal mais recente** de cada ocorrência (por `UpdatedAt`, desempate por `Id`), e nenhuma se o usuário tem reserva ativa (`Pending`/`Confirmed`) nessa ocorrência (mesma lógica de `myLastOutcome` da 0011). Evita mostrar "cancelada" para quem cancelou, pediu de novo e foi confirmado.
   - **N8:** a "lista de participantes confirmados" por partida, citada no escopo textual da spec, fica como **contagem** no card (`confirmedCount`, que inclui o organizador); a lista nominal já existe no painel do organizador da 0011, para onde o card navega.
8. **`pendingCount` só em `active`.** Calculado e exposto apenas na seção `active` de `/me/matches`; em `past` vem `0` e o front não oferece `#pedidos`. Evita contar pendentes de partida encerrada (P-B da 0011).
9. **Resposta sem dados de terceiros.** Records de resposta separados dos internos; sem `organizerId`, `userId`, nome de outros usuários, rua, CEP, bairro nem coordenadas. Só cidade e UF. `userId` e `OrganizerId` vêm sempre do claim; nenhum parâmetro de usuário. `section` em PascalCase exato (`Confirmed|Pending|History|Cancelled`; `Active|Past`), valor inválido `400`, ausente/vazio usa o padrão. Sem `totalCount`.
10. **Recorrência (spec 0013) — resolvido na 0013 (P-6, ADR 0016): as reservas do organizador nas próprias ocorrências são ocultas de `/me/reservations` e `isOrganizer` passou a ser sempre `false`.** Registro original:  Com várias ocorrências por série, o organizador tem reserva `Confirmed` em todas, e "Minhas Participações" ficaria cheia de itens dele mesmo. Opções a decidir na 0013: agrupar por série (um item por partida) ou ocultar da lista de participações as reservas do organizador sobre as próprias ocorrências (ele já as vê em "Minhas Organizadas"). Hoje o item traz `isOrganizer` e o card mostra o selo "Você organiza".
11. **E2E em porta configurável e CORS por `FRONTEND_URL` (configuração, não produto).** `web/playwright.config.ts` passa a ler `E2E_WEB_PORT` (padrão `3000`) e a propagá-la em `baseURL`, `webServer.url`, `next dev -p`, `FRONTEND_URL`/`SITE_URL`/`NEXT_PUBLIC_API_URL` do `webServer` e nos specs. Motivo: com `reuseExistingServer`, uma porta 3000 ocupada por processo alheio faria a suíte rodar contra um servidor que não é o Fecha11 e o resultado não valeria. Para isso, `src/Api/Program.cs` passou a usar `FRONTEND_URL` (padrão `http://localhost:3000`) na política de CORS de desenvolvimento (valor normalizado com `TrimEnd('/')`; vazio ou `*` caem no padrão); comportamento padrão inalterado. `/minhas-partidas` entra em `PROTECTED_ROUTE_PREFIXES`/`matcher` de `web/proxy.ts` (ADR 0009). Processo alheio nunca é encerrado.

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| Contratos em `/Shared` com lookup em lote e paginação em memória no `/me/reservations` (escolhida) | Respeita as fronteiras de módulo; duas consultas por requisição, sem N+1; sem migration | Teto de 1.000 reservas; scan sequencial por `UserId` | — |
| Join direto entre `MatchReservation` e `MatchOccurrence`/`Match` em Reservations | Paginação em SQL, uma consulta | Reservations passaria a referenciar entidades de Matches (quebra ADR 0003/0008) | Acopla os módulos justamente onde a regra é fixar a fronteira |
| View ou projeção de leitura no banco juntando os dois módulos | Paginação e ordenação em SQL | Objeto de banco novo (migration), dono ambíguo, esquema acoplado entre módulos | Fora do escopo "sem migration"; revisitar com tráfego real |
| Endpoint único `/me/matches` com as duas visões | Uma chamada | Mistura unidades diferentes (reserva x partida), paginação e ordenação distintas, `pendingCount` só faz sentido para organizador | Duas listas com contratos próprios são mais simples e testáveis |
| Paginar `/me/reservations` com `LIMIT/OFFSET` no SQL antes de classificar | Sem teto | A classificação depende de Matches: a página de SQL não corresponde à página da seção | Resultado incorreto (seções com buracos) |
| Criar `IX_MatchReservations_UserId` já na 0012 | Consulta por `UserId` indexada | Migration e índice sem dado de tráfego que o justifique; a spec é só leitura | Evolução registrada (item 5) |
| Mostrar `Pending` de partida cancelada/passada em `pending` | Sem regra extra | O usuário veria "aguardando" uma partida encerrada, e aprovar/rejeitar já devolve `409 occurrence-closed` (ADR 0014) | Enganoso; vai para `cancelled` (`MatchCancelled`/`Expired`) |
| `totalCount` nas listas | Contador de páginas | Segundo `COUNT` por requisição; em `/me/reservations` exigiria classificar tudo de qualquer jeito | Mesmo padrão da 0011 e da listagem de partidas (ADR 0011): `hasNextPage` basta |

## Consequências

- **Positivas:** fronteiras de módulo intactas (nenhum módulo lê entidade do outro); `/me/matches` pagina no banco e usa o índice `Matches.OrganizerId`; cada requisição faz poucas consultas fixas (reservas do usuário, resumos em lote, contagens em lote da página), sem N+1; isolamento garantido por filtrar sempre pelo claim, coberto por testes com duas contas de organizador e duas de jogador (o inverso nas contagens em `MyMatchesTests`) e por inspeção do JSON bruto; sem migration (rollback é reverter o código).
- **Negativas e riscos:**
  - **Teto de 1.000 reservas lidas por usuário:** quem o ultrapassa perde as mais antigas das listas (com `LogWarning` sem PII). A fronteira do teto **não** foi coberta por teste automatizado.
  - **Scan sequencial por `UserId`** em `MatchReservations` na leitura de `/me/reservations`: aceito na escala do MVP; evolução é `IX_MatchReservations_UserId` mais paginação em SQL.
  - **Sem snapshot entre consultas:** a lista lê reservas e resumos em consultas separadas (sem trava, sem transação); entre elas o estado pode mudar. O efeito é um item na seção de um instante anterior; a próxima leitura corrige.
  - **Fronteira `StartsAt == agora`** tratada como passada, sem teste dedicado.
  - **`isOrganizer` nas participações e recorrência (0013):** resolvido na 0013 (item 10, ADR 0016, P-6).
  - **E2E:** a fatia 3 rodou 47/47 por arquivo com Postgres temporário em outra porta (a 5432 estava com container alheio); a suíte completa em paralelo/serial ainda mostra só o flake pré-existente de `confirmar-email` (`QA.md`).
- **Impacto em código, operação e time:** novos `ListMyReservationsUseCase`, `MyReservationsController`, `OccurrencePendingCountLookup` (Reservations) e `ListMyMatchesUseCase`, `MyMatchesController`, `OccurrenceSummaryLookup` (Matches); contratos novos em `src/Shared/Contracts/{Matches,Reservations}`; página `/minhas-partidas` e links de entrada em `/perfil` e `/explorar`; `#pedidos` no painel do organizador; `FRONTEND_URL` no CORS de desenvolvimento e `E2E_WEB_PORT` no Playwright; **sem migration**.

## Decisões vetáveis para o Bruno

Cada uma reverte mudando só a fatia indicada; nenhuma apaga ou altera dado.

1. **P-A:** reserva ativa de partida/ocorrência cancelada em `cancelled`/`MatchCancelled`. Reverter: ajustar a linha 3 da tabela em `ListMyReservationsUseCase.Classify`.
2. **P-B:** `Pending` de ocorrência passada em `cancelled`/`Expired`. Reverter: linha 5 da tabela.
3. **P-C (I2):** `Confirmed` passada de partida cancelada em `cancelled`, e não em `history`. Reverter: inverter a ordem das linhas 3 e 4 para `Confirmed`.
4. **P-F (I3):** só a reserva terminal mais recente por ocorrência, e nenhuma quando há reserva ativa. Reverter: remover o filtro de `latestTerminalPerOccurrence`/`occurrencesWithActiveReservation`.
5. **N8:** participantes só como contagem no card; a lista nominal fica no painel da 0011. Alternativa: expandir o card com nomes (exigiria contrato novo e revisão de PII).
6. **Recorrência (0013):** resolvido na 0013 (P-6, ADR 0016): reservas do organizador sobre as próprias ocorrências ficam ocultas em `/me/reservations`; vetável no ADR 0016.
7. **Teto de 1.000 reservas e ausência de índice por `UserId`:** aceitos como risco do MVP; revisitar com tráfego real.
8. **Copy da tela** (títulos, vazios, selos "Pedido sem resposta", "Partida cancelada", "Você organiza") foi escrita pelo Dev e deve ser conferida contra o `BRAND.md` antes de aceitar.
