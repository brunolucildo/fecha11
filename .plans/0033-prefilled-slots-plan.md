# Plano — Vagas já preenchidas ao criar a partida (completar rachão)

- **Status:** concluído (2026-12-18). Verificação manual na interface feita por Bruno.
- **Slug:** prefilled-slots
- **Spec:** `.specs/0033-prefilled-slots.md`
- **Data:** 2026-12-13

## Contexto

O Fecha11 serve para completar o time, mas toda ocorrência nasce com `ConfirmedCount = 1` (só o organizador). Quem já tem 8 de 15 jogadores não consegue anunciar "faltam 7". `ConfirmedCount` é igual ao número de reservas `Confirmed` (ADR 0013, teste R14) e tem `CHECK 0 <= ConfirmedCount <= TotalCapacity`, então a informação nova precisa de coluna própria. Hoje `TotalCapacity − ConfirmedCount` é calculado em vários pontos (listagem, detalhe, Minhas partidas, Minhas reservas, lista de espera, trava) e a capacidade é validada contra `ConfirmedCount` em três casos de uso de edição.

## Objetivo

O organizador informa o time real ao criar ou editar uma data (ex.: 15 vagas, 8 preenchidas → 7 abertas) e todas as telas e a trava de reserva respeitam `capacidade − confirmados − externos`, sem nunca exceder a capacidade.

## Não-objetivos

- Identificar, convidar ou cobrar os jogadores de fora (são só um número).
- Alterar o número de todas as datas de uma série de uma vez, depois de criada.
- Notificações, importação de lista, pagamento dessas vagas.

## Usuários e permissões

- **Organizador** da partida: informa na criação e edita por data (mesmas checagens `404 → 403 → 409` das edições atuais).
- **Demais usuários (logados ou anônimos):** só enxergam o efeito (`availableSlots`, "X de Y confirmados"). O campo `prefilledSlots` só vai ao organizador.
- Sem dado pessoal: o número é agregado.

## Fluxos e estados

- **Feliz:** criar partida com capacidade 15 e "Já confirmados (incluindo você)" = 8 → "7 vagas abertas" → criar → card "Faltam 7"; jogadores reservam até 7.
- **Vazio:** campo em branco ou 1 = comportamento atual.
- **Carregando:** como nos formulários atuais.
- **Erro:** valor fora de 1..capacidade → `400 prefilledSlots` com mensagem no campo; edição que excede → recusa com erro de campo e limite atual; capacidade abaixo de `Confirmed + External` → mensagem existente, com o novo mínimo.
- **Cancelamento/retry:** edição concorrente com reservas é serializada pela trava de linha; o cliente recebe erro e tenta de novo.

## Requisitos

Ver `.specs/0033-prefilled-slots.md`, seção 4 (R1–R13). Resumo: R1/R2 coluna e `CHECK`; R3 vagas em todos os pontos de leitura; R4 trava; R5 criação; R6 série (todas as datas); R7 edição por data e capacidade; R8 edição da série; R9 mínimo de jogadores; R10 visibilidade; R11 ocorrência cancelada; R12 formulário e escalação; R13 migration e ADR.

## Contratos de dados

- `MatchOccurrence.ExternalConfirmedCount` (`int NOT NULL DEFAULT 0`). `CHECK "CK_MatchOccurrences_Capacity"`: `ExternalConfirmedCount >= 0 AND ConfirmedCount >= 0 AND ConfirmedCount + ExternalConfirmedCount <= TotalCapacity` (substitui o `CK_MatchOccurrences_ConfirmedCount`).
- `ExternalConfirmedCount` fica com `SetAfterSaveBehavior(Ignore)` como `ConfirmedCount`, escrito só na criação e pela edição de ocorrência sob a trava.
- API: `prefilledSlots` (inteiro, total com o organizador; servidor grava `valor − 1`) em `POST /matches` e `PATCH /matches/{id}/occurrences/{occurrenceId}`; devolvido só ao organizador em `GET /matches/{id}` por ocorrência. Nenhum campo novo na listagem.
- Retenção/PII: não há dado pessoal.

## Integrações

Nenhuma integração externa. A trava de capacidade (`IOccurrenceSeatGate`, Postgres) é a única parte crítica: a `UPDATE` condicional passa a comparar `ConfirmedCount + ExternalConfirmedCount < TotalCapacity`; a falha de condição segue devolvendo `Full`.

## Decisões e premissas

- Decisão (Bruno, 2026-12-13): o número inclui o organizador (P1); em série vale para todas as datas na criação (P2).
- Decisão: coluna separada (não somar em `ConfirmedCount`, para preservar a invariante "contador = reservas Confirmed").
- Decisão (Bruno, 2026-12-13, confirmadas no quiz): `MinimumPlayers` conta `Confirmed + External` (P3); edição permitida com reservas existentes (P4); público vê só "Faltam N" (P5); cancelar a própria reserva só reduz `ConfirmedCount` (P6).
- Dúvida em aberto: nenhuma bloqueante.

## Abordagem

1. ADR nova (próximo número livre, `proposto`): coluna separada e `CHECK` da soma.
2. Domínio e migration: coluna, `CHECK`, configuração (`SetAfterSaveBehavior(Ignore)`), `Down` que remove `CHECK` e coluna.
3. Criação (`CreateMatchUseCase`, validação em `MatchFieldValidation`): `prefilledSlots` opcional, 1..capacidade, aplicado a todas as ocorrências da série.
4. Trava: `OccurrenceSeatGate.TryConsumeAsync` e a distinção `Full`/`Closed`; `JoinWaitlistUseCase` usa "lotada" pela soma.
5. Leituras: `ListMatchesUseCase` (campo, filtro, ordenação), `GetMatchDetailsUseCase` (campo `AvailableSlots`, `ConfirmedCount` exibido como `Confirmed + External`, `prefilledSlots` só ao organizador), `ListMyMatchesUseCase`, `ListMyReservationsUseCase`, `OccurrenceSummaryLookup`, mapa.
6. Edição: `UpdateOccurrenceUseCase` (aceita `prefilledSlots`, valida sob a trava, capacidade ≥ `Confirmed + External`), `UpdateMatchUseCase` e `UpdateSeriesUseCase` (só a validação de capacidade).
7. Front: campo no formulário de criar (seção "Data, horário e capacidade") com "N vagas abertas" ao vivo; aba "Esta data" da edição com o mesmo campo; card, detalhe e escalação ("8 de 15 · faltam 7", ocupadas sem rosto); Minhas partidas.
8. Docs: `BUSINESS.md` (regra 2 e glossário), `DATA.md`, `API.md`, `DESIGN_SYSTEM.md`.

## Fatias de implementação

| #   | Fatia                                                                                                                                                                                                              | Requisitos       | Testes                                                                                                                                                                                                                                                                                                                                                                                                                              | Status                                                                                                                                                                                                                                                                                                                                                                                                                      |
| --- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ---------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1   | ADR 0036 + coluna `ExternalConfirmedCount`, `CHECK` da soma, migration (com `Down`), trava de reserva (`OccurrenceSeatGate`), contrato `OccurrenceInfo`/`OccurrenceInfoProvider` e `JoinWaitlistUseCase` pela soma | R1, R2, R4, R13  | Integração Postgres: `CHECK` recusa soma > capacidade (testes que citam o nome do `CHECK` atualizados); 15/8 preparado por SQL → 10 solicitações simultâneas confirmam exatamente 7, sem 500; aprovar pendente e convidar da lista de espera respeitam a soma; lista de espera aceita só quando lotada pela soma; "contador = contagem real" segue verde; verificação manual `database update` para a migration anterior e de volta | concluída (2026-12-13): `ExternalSlotsSeatGateTests` (4) e `MatchReservationPersistenceTests` verdes; Matches/Reservations/Groups 810 de 817, as 7 falhas são de listagem (`MatchListingTests`/`MatchListingAnonymousTests`) por 467 ocorrências futuras acumuladas no banco de dev compartilhado (o teste não acha a partida na 1ª página), não tocam esta fatia; migration aplicada e `Down` verificados em `fecha11_dev` |
| 2   | Criação com `prefilledSlots` (única e série, todas as datas)                                                                                                                                                       | R5, R6           | Unidade da validação (faixa 1..capacidade, 0 → `400`); integração: 15/8 → `ExternalConfirmedCount = 7` em todas as datas; campo ausente → 0                                                                                                                                                                                                                                                                                         | pendente                                                                                                                                                                                                                                                                                                                                                                                                                    |
| 3   | Vagas pela soma em listagem (campo, filtro, ordenação, mapa), detalhe, Minhas partidas, Minhas reservas (`OccurrenceSummary`) e `prefilledSlots` ao organizador                                                    | R3, R9, R10, R11 | Integração por endpoint (15/8 → `availableSlots 7`; 15/15 → 0 e fora do filtro "com vaga"); `confirmedCount` continua = reservas Confirmed; JSON anônimo sem chave nova; `prefilledSlots` `null` para não organizador                                                                                                                                                                                                               | pendente                                                                                                                                                                                                                                                                                                                                                                                                                    |
| 4   | Edição por data e validação de capacidade (data, partida, série)                                                                                                                                                   | R7, R8           | Integração: 15/8 com 3 confirmadas → 14 recusa (`409 prefilled-slots-exceed-capacity` com `maxPrefilledSlots`), 5 aceita; capacidade 9 recusa, 10 aceita; PATCH concorrente com reservas nunca passa da capacidade; série pula a data afetada (`skipped`) e não muda externos; ocorrência cancelada recusa; `prefilledSlots` ausente mantém o valor                                                                                 | pendente                                                                                                                                                                                                                                                                                                                                                                                                                    |
| 5   | Front: campo no criar e no editar, "N vagas abertas" ao vivo                                                                                                                                                       | R12              | Vitest dos formulários (cálculo, erro de faixa, corpo enviado); E2E Playwright: criar 15/8 e ver "Faltam 7" no card                                                                                                                                                                                                                                                                                                                 | pendente                                                                                                                                                                                                                                                                                                                                                                                                                    |
| 6   | Front: card, detalhe e escalação com externos; docs                                                                                                                                                                | R3, R12          | Vitest de card/escalação; E2E Playwright: detalhe mostra "8 de 15 · faltam 7" e 7 vagas tracejadas                                                                                                                                                                                                                                                                                                                                  | pendente                                                                                                                                                                                                                                                                                                                                                                                                                    |

## Reconciliação com o Advisor (2026-12-13)

Validação do plano (Opus, sem edição): **aprovar com ajustes**, aplicados abaixo.

- **Ordem:** a trava e o contrato `OccurrenceInfo` entram junto com a coluna (fatia 1); criar com externos só vem depois (senão a trava antiga bate no `CHECK` e vira 500 por `23514`).
- **Sem `SetAfterSaveBehavior(Ignore)`** em `ExternalConfirmedCount`: capacidade e externos vão no mesmo `UPDATE` do `SaveChanges`, para nunca violar o `CHECK` por ordem de comandos. Só o `ConfirmedCount` continua com `Ignore`. A trava de reserva não toca os externos. Registrar na ADR 0036.
- **`confirmedCount` no JSON não muda** (continua = reservas `Confirmed`); o "X de Y confirmados" sai no front como `totalCapacity − availableSlots`.
- **Edição por data:** `prefilledSlots` opcional no `PATCH` (ausente mantém o valor); fora de `changesFrozenFields` (P4); a checagem de capacidade usa os valores finais (`capacidade >= Confirmed + externo`); faixa inválida → `400` em `ValidateOccurrence`; excesso lido sob a trava → `409 prefilled-slots-exceed-capacity` com `maxPrefilledSlots`; `OccurrenceResponse` do PATCH devolve `prefilledSlots`.
- **`prefilledSlots` em `GET /matches/{id}`:** `null` para quem não é organizador (padrão do projeto), na ocorrência selecionada e na lista de ocorrências.
- **Série:** `UpdateSeriesUseCase` continua pulando a data (`skipped`, motivo capacidade abaixo dos confirmados), só a condição passa a `Confirmed + External`; o endpoint é `PATCH /matches/{id}/series`, e `PATCH /matches/{id}` é `UpdateMatchUseCase`.
- **Contratos e arquivos extras:** `Shared/Contracts/Matches/{OccurrenceInfo,OccurrenceSummary}.cs`, `OccurrenceInfoProvider`, `OccurrenceSummaryLookup`, DTOs de `MyMatchesController` e `MyReservationsController`, comentários de `IOccurrenceSeatGate` e `MatchOccurrence`, testes `MatchReservationPersistenceTests` (nome do `CHECK`).
- **Migration:** gerar com `dotnet ef migrations add` (snapshot incluso); `Up` remove o `CHECK` antigo, adiciona a coluna (default 0) e o `CHECK` novo; `Down` inverte. Aplicar a migration **antes** do deploy do código (código novo sem a coluna dá 500; código antigo com a coluna funciona). Anotar em `INFRASTRUCTURE.md`.
- **R9:** não existe "mínimo atingido" no servidor nem no front; a R9 fica sem mudança de código (só `MinimumPlayers` continua informativo).
- **Front:** o campo de capacidade fica em `web/app/partidas/criar/page.tsx`; incluir esse arquivo, mais `edit-occurrence-form.tsx`, `match-details-view.tsx` e `my-matches-section.tsx`.
- **Testes extras de concorrência:** PATCH de `prefilledSlots` com reservas automáticas; aprovar pendente quando a soma lota; convidar da lista de espera quando a soma lota.
- ADR número **0036**.

## Arquivos previstos

- `.adrs/0036-vagas-externas-na-ocorrencia.md` — decisão da coluna separada.
- `src/Modules/Matches/Domain/MatchOccurrence.cs`, `Infrastructure/MatchOccurrenceConfiguration.cs` — coluna e `CHECK`.
- `src/Api/Infrastructure/Migrations/` — migration `AddExternalConfirmedCount`.
- `src/Modules/Matches/Application/{CreateMatchUseCase,MatchFieldValidation,OccurrenceSeatGate,ListMatchesUseCase,GetMatchDetailsUseCase,ListMyMatchesUseCase,OccurrenceSummaryLookup,UpdateOccurrenceUseCase,UpdateMatchUseCase,UpdateSeriesUseCase}.cs` — regras e leituras.
- `src/Modules/Reservations/Application/{JoinWaitlistUseCase,ListMyReservationsUseCase}.cs` — "lotada" e vagas.
- `src/Modules/Matches/Presentation/Controllers/MatchesController.cs` — corpos de `POST` e `PATCH` de ocorrência.
- `src/Tests/**` — testes de integração e concorrência.
- `web/lib/match-form.ts`, `web/components/match-form-fields.tsx`, `web/components/edit-occurrence-form.tsx`, `web/components/match-card.tsx`, `web/app/matches/[id]/match-details-view.tsx`, `web/app/minhas-partidas/*` — interface.
- `web/tests/*`, `web/e2e/*` — testes.
- `.docs/{BUSINESS,DATA,API,DESIGN_SYSTEM}.md` — documentação.

## Testes

- Unitário: validação de `prefilledSlots`; cálculo de vagas no front; formulários.
- Integração: Postgres real (`dotnet test Fecha11.slnx`) para `CHECK`, trava concorrente, leituras e edições; contrato JSON bruto anônimo.
- E2E: Playwright, criação 15/8 e detalhe com escalação.
- Manual: criar a partida 15/8 na interface e conferir card, detalhe e reserva pelo usuário de teste.

## Riscos e rollback

- Risco: esquecer um ponto que calcula vagas só com `ConfirmedCount`; mitigação: teste por endpoint e busca por todos os usos de `ConfirmedCount` na fatia 4.
- Risco: migration em produção sem backup definido (`INFRASTRUCTURE.md`); mitigação: só adiciona coluna com default 0 e troca o `CHECK` por um equivalente mais amplo.
- Como reverter: `dotnet ef database update <migration anterior>` (o `Down` remove o `CHECK` novo, recria o antigo e apaga a coluna); só com confirmação de Bruno se já houver partidas com externos, pois o número se perde.

## Critério de pronto

- [x] Todos os `Must` da spec com teste passando.
- [x] `dotnet test Fecha11.slnx`, `dotnet format --verify-no-changes`, `npm run lint`, `npm run test` e os E2E afetados verdes.
- [x] 15/8 mostra "Faltam 7" no card e "8 de 15 · faltam 7" no detalhe, e a 8ª solicitação concorrente é recusada.
- [x] ADR criada; docs atualizados; spec marcada como concluída.

## Perguntas abertas

| Pergunta                                                                                                            | Impacto                                | Bloqueante? | Quem decide |
| ------------------------------------------------------------------------------------------------------------------- | -------------------------------------- | ----------- | ----------- |
| P3 a P6 da spec são premissas (mínimo de jogadores, edição com reservas, visibilidade, organizador cancelando a si) | Só ajustes pontuais de cálculo e texto | Não         | Bruno       |
