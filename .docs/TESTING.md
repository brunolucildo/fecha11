# Testes — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** parcialmente implementado — fundação do projeto (spec `0001-project-foundation`, testes ainda mínimos); pirâmide completa ainda é alvo
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04

## Princípio

Quanto mais alto o teste (unitário → integração → E2E), mais componentes reais ele exercita e mais caro/lento ele é. Por isso: regras de negócio puras (cálculo, validação) em teste unitário; interação com banco/transação em teste de integração; jornada completa do usuário em E2E — só nas jornadas críticas, não em cada tela (decidido).

## Pirâmide e o que cada nível prova

| Nível | Ferramenta | O que prova | Obrigatoriedade |
|---|---|---|---|
| Unitário (back) | xUnit | Regras de domínio isoladas: cálculo de vagas, validação de idade, transição de estado de reserva | Obrigatório para toda regra de negócio crítica |
| Integração (back) | xUnit + banco real/containerizado | Concorrência de capacidade (duas aprovações simultâneas não consomem a mesma última vaga), persistência correta, contrato entre módulos | Obrigatório para reservas, capacidade, waitlist, aprovação |
| Unitário (front) | Vitest | Componentes e lógica de UI isolados | Recomendado, sem meta de cobertura rígida |
| E2E | Playwright | Jornadas críticas de ponta a ponta (cadastro → login → descoberta → reserva → aprovação) | Obrigatório nas jornadas críticas; não é exigido cobrir cada tela |
| Verificação de arquitetura | NetArchTest | Regra de dependência entre módulos (só contratos públicos) | Obrigatório, roda junto com os testes de back-end |

**Sem meta percentual de cobertura** (decidido) — o critério é "toda regra de negócio crítica tem teste", não um número.

**TDD não é obrigatório** (decidido) — testes acompanham a implementação, sem exigir que sejam escritos antes do código.

## Como o ambiente de teste é montado

- **Banco:** testes de integração usam um banco PostgreSQL real (local ou containerizado), nunca mock do EF Core — a regra mais crítica do sistema (capacidade/concorrência) só é provada contra o banco real.
- **Rede (integrações externas):** Google Maps, Resend e Supabase Storage são substituídos por fakes/stubs em teste automatizado — nenhum teste deve depender de rede real ou consumir cota de free tier.
- **Relógio:** testes que dependem de data/hora (ex.: "partida já começou", "lembrete X horas antes") usam um relógio controlável (injeção de `TimeProvider`/equivalente), nunca `DateTime.Now` direto no teste.
- **E2E:** roda contra uma instância real da aplicação (ambiente local ou de preview), com banco de teste próprio.

## Anatomia de um teste de cada nível

**Unitário (exemplo conceitual):** dado um `MatchOccurrence` com capacidade 10 e 9 confirmadas, ao confirmar a 10ª reserva, a ocorrência fica com 0 vagas — sem acessar banco ou rede.

**Integração (exemplo conceitual):** dado um `MatchOccurrence` com 1 vaga, disparar duas aprovações concorrentes para reservas diferentes — exatamente uma deve ser confirmada e a outra deve falhar com erro de capacidade, nunca as duas confirmadas.

**E2E (exemplo conceitual):** usuário se cadastra, verifica e-mail (via fake/test inbox), faz login, encontra uma partida, solicita reserva, organizador aprova, usuário vê a partida em "Minhas participações".

## Testes de contrato

**Concorrência de capacidade (implementado, spec 0010):** `RequestReservationConcurrencyTests` dispara solicitações simultâneas reais contra o Postgres, com barreira de largada, repetidas (50 repetições com 2 usuários na última vaga; 20 usuários para 5 vagas; mesmo usuário 5x), sempre conferindo linhas de `MatchReservations` e `ConfirmedCount` no banco. As ocorrências são inseridas direto no banco (padrão `InsertFixtureAsync`, já com a reserva do organizador e `ConfirmedCount = 1`) e os usuários são criados uma vez, para não bater nos rate limits de cadastro/criação. O `CHECK` do banco é a última barreira (ADR 0013). Lista dos arquivos em `QA.md`.

**Concorrência do ciclo de vida da reserva (implementado, spec 0011):** `ReviewReservationConcurrencyTests` e `CancelRemoveConcurrencyTests` repetem (20 vezes) as corridas entre aprovar, rejeitar, cancelar, remover e novo pedido, sempre conferindo as linhas de `MatchReservations` e `ConfirmedCount` e o invariante "contador = contagem de `Confirmed`". Cada arquivo traz também testes **determinísticos**: uma conexão externa segura o lock da ocorrência (`FOR NO KEY UPDATE`), as duas operações entram na fila e só depois o lock é solto, o que prova a serialização sem depender de sorte; é esse o teste que sustenta a trava, porque a rodada negativa ("sem a trava a corrida aparece") não foi executada. A divergência de contador é forçada gravando `ConfirmedCount = 0` com uma linha `Confirmed` na fixture (esperado: `500` e estado intacto). Banco de teste sempre vazio e nunca `fecha11_dev`; E2E do painel é sequencial e não cobre disputa concorrente pela UI.

**Leituras "Minhas Partidas" (implementado, spec 0012):** `src/Tests/Fecha11.Api.Tests/Reservations/MyReservationsTests.cs` (38 testes: cada linha da tabela de classificação do ADR 0015 com todos os estados e combinações de P-A/P-B/P-C/P-F, ordem, paginação, vazio, `400` para seção inválida, `401`/`403` inclusive com seção inválida, isolamento entre dois usuários e JSON bruto sem dado de terceiros) e `src/Tests/Fecha11.Api.Tests/Matches/MyMatchesTests.cs` (26 testes: `Active`/`Past`, `pendingCount`/`confirmedCount` após aprovar/rejeitar/cancelar, `pendingCount` `0` em `Past`, ordem, paginação, vazio, isolamento do organizador, partida cancelada em `Past`). Fixtures de passado são inseridas já com `Past()` (`StartsAt` no passado), sem `FakeTimeProvider`; `ExecuteUpdateAsync` só ajusta `ConfirmedCount`. **Não cobertos:** fronteira `StartsAt == agora` e o teto de 1.000 reservas. Front: `web/tests/minhas-partidas.test.tsx` (abas, subseções, skeleton, vazio, erro/retry, "Carregar mais"), `web/tests/minhas-partidas-entradas.test.tsx` (links de entrada em `/perfil` e `/explorar`); o redirect de anônimo para `/login?redirect=/minhas-partidas` está em `web/tests/minhas-partidas.test.tsx` e `web/tests/match-details-pedidos-hash.test.tsx` (`#pedidos` rola até o painel do organizador). E2E: `web/e2e/my-matches.spec.ts` (Playwright), rodado com `E2E_WEB_PORT` quando a 3000 está ocupada.

**Recorrência (implementado, spec 0013, ADR 0016):** `src/Tests/Fecha11.Api.Tests/Matches/RecurrenceScheduleTests.cs` (função pura `RecurrenceSchedule`, sem banco: cada tipo, mensal a partir de 31/01 em ano bissexto e não, sem deriva, limite por quantidade e por data final inclusiva em data local, `Z` perto da meia-noite, fuso -03:00), `MatchRecurrenceCreationTests.cs` (POST: cada tipo, série semanal de 8 com o organizador `Confirmed` em todas, todas as recusas `400` por campo sem persistir nada, 2 a 52, duração menor que o passo, ano 9999, geocoder chamado uma vez e só depois da validação, atomicidade com falha por tabela, PATCH ignora campos de recorrência e devolve `occurrenceCount: 1`, `401`/`403`) e `MatchSeriesTests.cs` (detalhes/preview por `occurrenceId`: padrão, fallback, `404` para inválido/vazio/de outra partida, `occurrences` sem dados de terceiros, regressão de partida única, independência entre ocorrências, `409 series-scope-required` (antes `series-not-supported`, renomeado pela 0014) em PATCH/cancel com a ordem `404` → `403` → `409`, geocoder não chamado, ordenação por `StartsAt` na listagem, reservas do organizador ocultas em `/me/reservations`). Front: Vitest `web/tests/recurrence.test.ts` (prévia), `criar-partida-recorrencia.test.tsx` (campos condicionais, erros por campo, corpo enviado, sucesso) e `match-details-occurrences.test.tsx` (seletor "Datas da partida", `occurrenceId` nos links); Playwright `web/e2e/match-series.spec.ts` (criar série pela UI, um card por data, solicitar vaga só na 2ª data, recarregar mantendo `?occurrenceId=`, `occurrenceId` inexistente; com `timezoneId: "America/Sao_Paulo"`). **Não cobrem:** a falha no k-ésimo insert da série (só por tabela), mensal com duração de 28 dias, o reset de estado por `key` ao trocar de data fora do E2E e a equivalência entre a prévia do front e o cálculo do back. Dívidas em `QA.md`.

**Edição e cancelamento por ocorrência e série (implementado, spec 0014, ADR 0017):** `src/Tests/Fecha11.Api.Tests/Matches/MatchOccurrenceEditCancelTests.cs` (só a ocorrência alvo muda, com "vazamento zero" comparando irmãs, `MatchLocation` e reservas/`ConfirmedCount`; `400` por campo; `404` para partida/ocorrência inexistente ou de outra partida, `403`, `401`, `403 email-not-verified`; `match-cancelled`, `occurrence-cancelled`, `occurrence-already-started`, `capacity-below-confirmed`, `match-frozen` com terceiro confirmado; partida única aceita a rota de ocorrência; cancelar uma data mantém as outras e o `Match` ativos, última data ativa cancela o `Match`, data realizada ativa o mantém `Active`, idempotência, cancelar depois do início; reservas e `ConfirmedCount` intactos; leituras `/me/*`, listagem e detalhes refletem a data cancelada), `MatchSeriesEditCancelTests.cs` (série sem terceiros, série mista com data de fora e motivo, `HasConfirmedParticipants`/`CapacityBelowConfirmed`/`WouldStartInPast`/`MinimumAboveCapacity`, passadas e canceladas nunca mudam, `match-frozen` atômico com `blockingOccurrences` e cada campo congelado, `description`/instruções livres, reenvio do mesmo corpo sem `skipped`, `400` por campo, `404`/`403`/`401`, `no-future-occurrences`, `match-cancelled`, série de 1 data, geocoder 0 ou 1 vez e `503`, `dryRun` de PATCH e de cancelamento com o mesmo formato sem persistir, cancelar série só as futuras, idempotência, `Match` `Cancelled` só quando todas cancelam, reservas intactas), `MatchOccurrenceConcurrencyTests.cs` e `MatchSeriesConcurrencyTests.cs` (lock externo e `Task.WhenAll` contra o Postgres: reservar × editar/cancelar a mesma ocorrência, cancelar as duas últimas datas em paralelo termina `Cancelled`, dois `PATCH` de série simultâneos com reservas em datas diferentes sem deadlock, cancelar série × aprovar, editar capacidade × reservar, `PATCH` de série × cancelar uma data) e `MatchSeriesTests.cs` (os 5 testes da guarda reescritos para `series-scope-required` com corpo inválido, geocoder não chamado). Front: Vitest `organizer-match-actions.test.tsx`, `match-details-organizer-actions.test.tsx`, `edit-occurrence-form.test.tsx`, `edit-series-form.test.tsx`, `editar-partida-view.test.tsx`, `match-series-edit.test.ts` e `match-schedule.test.ts`, mais regressão de `criar-partida*.test.tsx` (campos extraídos para `match-form-fields.tsx`); Playwright `web/e2e/match-occurrence-edit.spec.ts` (editar só a 2ª data, editar a série pelo resumo do `dryRun`, série mista com `match-frozen`, cancelar só uma data, cancelar a série). **Não cobrem:** `concurrent-modification` de forma determinística, mudança de categoria/nível congelados de ponta a ponta, o teto de 52 ocorrências sob o lock em lote, edição de data isolada contra as irmãs (não há checagem), persistência de "ficou de fora" e notificações (0018). Dívidas em `QA.md`.

**Lista de espera (implementado, spec 0017, ADR 0018):** `src/Tests/Fecha11.Api.Tests/Reservations/WaitlistTests.cs` (integração, Postgres real: entrar em automático e manual lotados sem tocar `ConfirmedCount`; fila FIFO sem `userId`/PII, paginação e vazio; `403`/`400` na lista; `404` de ids trocados; ordem das checagens de entrar (`occurrence-closed`, `already-reserved`, `already-waitlisted`, `422` idade/nascimento, `seats-available`); `Request` por quem está na fila (`already-waitlisted`), `occurrence-full` do automático e `Pending` do manual lotado inalterados; detalhes com `myReservationStatus: Waitlisted` sem `address` nem `lastOutcome`; convite com e sem vaga, do segundo da fila, por não organizador, de reserva inexistente/fora da fila, `422` mantendo na fila e o contador, com ocorrência fechada; sair (contador intacto, aparece em Canceladas de `/me/reservations`, reentrar, ocorrência fechada, de outro usuário, de `Confirmed` sem devolver a vaga, idempotência, `cancel` de `Waitlisted` = `409 reservation-not-active`; `Waitlisted` ativa fora das seções) e `WaitlistConcurrencyTests.cs` (entrar x entrar do mesmo usuário em repetições; dois convites pela última vaga e convite x sair nas duas ordens com conexão externa segurando o lock; convite x aprovar e convite x solicitar nunca excedem a capacidade; cancelar ocorrência x entrar/convidar sem deadlock; entrar x solicitar do mesmo usuário). **Não cobrem:** o índice sem `Waitlisted` por escritor fora do lock, notificação, limite/posição da fila, e-mail verificado do convidado, e a rodada negativa (sem a trava) das corridas livres. Front: Vitest e E2E Playwright da lista de espera (ver `QA.md`).

Entre módulos: o teste de integração de um módulo que consome o contrato público de outro (ex.: `Reservations` lendo a capacidade de `Matches`) deve testar contra a interface pública, nunca contra a implementação interna — garante que o contrato não quebra silenciosamente.

## Como testar partes não determinísticas

- **Tempo:** relógio controlável (acima).
- **Rede/integrações externas:** fakes/stubs (acima); nenhum teste real deve depender de Google Maps, Resend ou Supabase Storage estarem no ar.
- **Concorrência:** testes de integração disparam chamadas concorrentes de propósito para provar a trava transacional de capacidade.

Não há componente de IA no Fecha11; esta seção não se aplica.

## Como escrever um teste novo (checklist)

- [ ] O nível (unitário/integração/E2E) é o mais baixo que ainda prova a regra?
- [ ] Se envolve banco: roda contra banco real, não mock do EF Core.
- [ ] Se envolve integração externa: usa fake/stub, nunca rede real.
- [ ] Se envolve data/hora: usa relógio controlável.
- [ ] Se é regra de negócio crítica (reserva, capacidade, waitlist, aprovação): tem teste obrigatório.
- [ ] O teste falha quando a regra está errada e passa quando está certa (não é um teste que sempre passa).

## Gates e CI

Ver `QA.md` para a lista e a ordem exata dos gates obrigatórios. Resumo: todo PR roda lint/build/testes unitários/integração/verificação de arquitetura; Playwright roda nas jornadas críticas antes do deploy em produção.

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| Pirâmide (unitário/integração/E2E) e obrigatoriedade por tipo de regra | decidido | Rodada de qualidade/operação, 2026-12-04 | Define o que cada spec precisa testar | — |
| TDD não obrigatório | decidido | Rodada de qualidade/operação, 2026-12-04 | Testes acompanham a implementação | — |
| Banco real em teste de integração (nunca mock) | decidido (derivado da criticidade da regra de capacidade) | Regra de negócio mais crítica do produto | Define a infraestrutura de teste | — |
| Provas da 0014: concorrência por lock externo e `Task.WhenAll` (cancelar as duas últimas datas, dois `PATCH` de série), "vazamento zero" por comparação de todas as colunas das irmãs | decidido e implementado | Spec `0014-match-occurrence-independent-editing`, 2026-12-11 | Cobre o lock em lote do ADR 0017; limites listados acima | — |
