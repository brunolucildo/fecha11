# Plano — Match Recurrence Creation

- **Status:** concluído — mesclado na `main` (PR #21); histórico anterior: em implementação (código e testes concluídos; revisão final do Advisor: APROVADO COM AJUSTES, aplicados; PR a abrir)
- **Slug:** match-recurrence-creation
- **Spec:** `.specs/0013-match-recurrence-creation.md`
- **Data:** 2026-12-10
- **Branch:** `feat/0013-match-recurrence-creation`, criada de `main` em `3838790` (0012 já mesclada, PR #20). PR com base `main`.
- **Iteração:** o responsável pediu "sem interrupções": o ciclo vai até o PR da spec, sem merge. Pendência bloqueante (`RULES.md` §8) continua parando tudo. Exceção a `RULES.md` §10/§2.8 registrada aqui, como nas specs 0010–0012.

## Contexto

Hoje `POST /api/v1/matches` cria um `Match` (que já é a "série": preço, aprovação, faixa etária, local) com **uma** `MatchOccurrence` (`StartsAt`, `EndsAt`, `TotalCapacity`, `MinimumPlayers`, `ConfirmedCount`, `Status`) e a reserva `Confirmed` do organizador (0010 R12, `IOrganizerReservationInitializer`, `ConfirmedCount = 1`). Reservas, listagem, `/me/*` já operam por ocorrência. Mas vários pontos assumem "1 ocorrência por partida" (levantamento do código, 2026-12-10):

- `GetMatchDetailsUseCase`/`GetMatchPreviewUseCase`: exibem sempre a ocorrência de menor `StartsAt` (sem filtro de status/futuro), sem aceitar `occurrenceId`; o front reserva/cancela com o `occurrenceId` do payload.
- `UpdateMatchUseCase` e `CancelMatchUseCase`: `FirstOrDefault(o => o.MatchId == id)` sem ordenação; cancelar deixaria as demais ocorrências `Active` sob um `Match` cancelado.
- `match-card.tsx`: o `data-testid` usa `occurrenceId`, mas o link vai para `/matches/{matchId}` (todas as datas da série levariam à mesma tela).
- `/me/reservations`: o organizador tem reserva `Confirmed` em **todas** as ocorrências (R5) e "Minhas Participações" encheria de itens dele (ADR 0015 item 10 / N5 da 0012).

## Objetivo

Permitir criar uma série recorrente (diária, semanal, quinzenal, mensal) com limite por data final **ou** por quantidade, gerando todas as ocorrências atomicamente, cada uma com o organizador confirmado, e deixar a série **utilizável de ponta a ponta** (ver, escolher a data e reservar cada ocorrência), sem permitir ainda operações que a 0014 precisa tratar (editar/cancelar série).

## Não-objetivos

Editar ocorrência/série e cancelar ocorrência/série (0014); estender série depois de criada; recorrência infinita; upload de imagem, mapa, lista de espera, notificações; agrupar a série nas listas de `/me/*` (ver premissa P-6).

## Usuários e permissões

Organizador autenticado com e-mail verificado (policy `EmailVerified`, rate limit `MatchMutations`, como a criação atual). `organizerId` sempre do claim. Detalhes/preview continuam públicos como hoje.

## Requisitos e regras desta implementação

**Contrato de criação** (`POST /api/v1/matches`, campos novos opcionais no `CreateMatchRequest`; ausentes = `Single`, comportamento atual idêntico):

| Campo | Regra |
|---|---|
| `recurrenceType` | string PascalCase exata `Single\|Daily\|Weekly\|Biweekly\|Monthly` [texto substituído pela seção "Revisão do Advisor" (A6)] (padrão `Single`; outro valor → 400; sem bind numérico) |
| `recurrenceEndDate` | `YYYY-MM-DD` (data local America/Sao_Paulo, inclusiva) |
| `recurrenceCount` | inteiro, **inclui a primeira ocorrência** |

Validações (todas `400` ValidationProblem por campo, mensagens em PT, em `MatchFieldValidation`, antes de geocoding):
- `Single`: `recurrenceEndDate` e `recurrenceCount` devem estar ausentes.
- Recorrente: exatamente **um** dos dois limites (nenhum ou ambos → recusado, R2).
- `recurrenceEndDate` < data local de `StartsAt` → recusado (R7).
- Número de ocorrências geradas entre **2 e 52** (R6; P-1: série de 1 ocorrência = usar `Single`); excedeu 52 → mensagem explica o limite; com `recurrenceEndDate`, a contagem é calculada antes de criar nada.
- A validação "`StartsAt` futuro" vale para a primeira (as demais são posteriores).

**Geração** (função pura `RecurrenceSchedule`, sem I/O, testável sem banco): ocorrência `k` (0-based) = início `StartsAt` deslocado por `k` × passo: `Daily` +1 dia, `Weekly` +7, `Biweekly` +14, `Monthly` `AddMonths(k)` **a partir do início original** (sem deriva; dia inexistente → último dia do mês, P-2), calculado em horário local America/Sao_Paulo (offset fixo −03:00, como `DATA.md`; hoje sem horário de verão) e convertido para UTC; `EndsAt` = início + duração do template. Gera enquanto (limite por data) data local do início ≤ `recurrenceEndDate`, ou (limite por contagem) k < `recurrenceCount`.

**Persistência:** mesma transação/`SaveChanges` único da criação atual (atomicidade R3): 1 `Match`, 1 `MatchLocation`, N `MatchOccurrence` (cada uma com `TotalCapacity`/`MinimumPlayers` do template, `ConfirmedCount = 1`, `Status = Active`) e N reservas `Confirmed` do organizador via `IOrganizerReservationInitializer.Add` por ocorrência (R4/R5). **Sem migration e sem coluna de recorrência** (P-3): a série é o `Match` com N ocorrências; o padrão não é persistido (a 0014 decide se precisa). Geocoding: 1 chamada por criação.

**Resposta 201:** `MatchResponse` mantém os campos atuais (da **primeira** ocorrência) e ganha `occurrenceCount` e `occurrences: [{ occurrenceId, startsAt, endsAt }]` (ordenadas por `StartsAt`).

**Detalhes/preview com várias ocorrências (R "reservável independentemente"):**
- `GET /api/v1/matches/{id}` e `/preview` aceitam `?occurrenceId=<guid>` (inválido → 400; de outra partida → 404 `match-not-found`, sem vazar existência).
- Sem parâmetro: ocorrência **ativa e futura mais próxima**; se não houver, a de maior `StartsAt` (assim partida única, passada ou cancelada continua exatamente como hoje).
- Payload ganha `occurrences: [{ occurrenceId, startsAt, status, availableSlots }]` (todas as ocorrências da partida, ordenadas por `StartsAt`, só quando houver mais de uma; sem dados de terceiros) e `occurrenceCount`.
- Front: seletor "Datas da partida" na tela de detalhes (links `?occurrence=<id>` [texto substituído pela seção "Revisão do Advisor" (A9): o parâmetro é `?occurrenceId=`]); card da listagem e cards de `/minhas-partidas` passam a linkar `/matches/{matchId}?occurrenceId={occurrenceId}`. Painel do organizador, reserva e cancelamento seguem usando o `occurrenceId` do payload (já por ocorrência).

**Proteção das operações que a 0014 tratará:** `PATCH /matches/{id}` e `POST /matches/{id}/cancel` em partida com **mais de uma** ocorrência respondem `409` problem type `series-not-supported` ("Edição e cancelamento de séries chegam na próxima entrega"; **nota 2026-12-11: o type foi substituído por `series-scope-required` pela spec 0014, ADR 0017**), checado dentro do fluxo existente (depois do lock da ocorrência, como o invariante do ADR 0014 exige; a contagem de ocorrências de um `Match` só muda na criação). Partida de uma ocorrência: comportamento idêntico ao atual. Participantes continuam cancelando a própria vaga e organizador aprovando/rejeitando/removendo por ocorrência (0011).

**Front de criação:** no fieldset "Data, horário e capacidade": select "Repetição" (Única, Diária, Semanal, Quinzenal, Mensal; `data-testid="criar-partida-recurrence-type"`); quando ≠ Única aparecem o seletor "Terminar por" (Data final | Quantidade) e o campo correspondente; erros por campo via `FieldError`; prévia textual "N ocorrências: primeira em …, última em …" calculada no cliente (função equivalente à do back, só para exibição; o back é a fonte de verdade); estado "carregando" no envio; confirmação de sucesso mostra "Série criada com N datas" e as datas.

## Contratos de dados

Sem migration/entidade nova. Novos tipos: `RecurrenceType` (enum de domínio/aplicação em Matches), `RecurrenceSchedule` (função pura), campos novos em `CreateMatchRequest`/`CreateMatchInput`/`CreateMatchResult` (lista de ocorrências), `MatchResponse`/detalhes/preview com `occurrences`/`occurrenceCount`, problem type `series-not-supported`.

## Decisões e premissas

| Item | Estado | Observação |
|---|---|---|
| Série = `Match` com N `MatchOccurrence`, sem coluna de recorrência | decidido | Já é o modelo (ADR 0010, comentários do domínio); evita migration |
| P-1: série precisa de 2 a 52 ocorrências; 1 ocorrência = usar `Single` | premissa não confirmada, vetável | Spec fixa o máximo 52 (premissa dela) e não fala do mínimo; reversível |
| P-2: mensal em dia inexistente → último dia do mês, sem deriva | premissa não confirmada, vetável | Spec não cobre; alternativa: pular o mês |
| P-3: padrão da recorrência não é persistido | premissa não confirmada, vetável | A 0014 pode precisar; adicionar coluna depois é aditivo |
| P-4: limite por data final é inclusivo, em data local America/Sao_Paulo | premissa não confirmada, vetável | |
| P-5: editar/cancelar partida com >1 ocorrência retorna 409 até a 0014 | premissa não confirmada, vetável | Alternativas: operar só na "primeira" (silenciosamente errado) ou implementar já (escopo da 0014). Conservador e reversível |
| P-6: `/me/reservations` não muda: organizador verá sua reserva `Confirmed` em cada ocorrência (selo "Você organiza") [substituído pela seção "Revisão do Advisor": ocultar em memória; as reservas ainda ocupam o `ReadCap` de 1.000 (dívida, ADR 0015 item 4)] | premissa não confirmada, vetável | Agrupar por série fica para depois; registrar no ADR e QA como dívida. Alternativa barata: ocultar a reserva do organizador nas próprias ocorrências |
| P-7: detalhes sem `occurrenceId` mostram a próxima ocorrência ativa futura (fallback: a de maior `StartsAt`) | premissa não confirmada, vetável | Partida única inalterada |
| Concorrência/capacidade | sem mudança de invariante | Criação não usa o gate (ocorrências novas, sem reservas de terceiros); `ConfirmedCount=1` com CHECK por ocorrência; Update/Cancel continuam lock-first |

## Abordagem

1. `RecurrenceType` + `RecurrenceSchedule` (puro) + validação em `MatchFieldValidation`/`CreateMatchUseCase` (gera N ocorrências e N reservas do organizador no mesmo `SaveChanges`); resposta com lista de ocorrências.
2. Detalhes/preview por `occurrenceId` + seleção padrão + lista de ocorrências; guarda `series-not-supported` em Update/Cancel.
3. Front: formulário, confirmação, seletor de datas na tela de detalhes, links dos cards com `occurrenceId`.
4. Docs, ADR 0016, mapa do épico P1, revisão final do Advisor.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Back: criação de série (`RecurrenceSchedule`, validações, N ocorrências + N reservas do organizador, resposta) | R1–R7 (back) | Unitário da função pura (cada tipo, mensal 29/30/31 e fevereiro, contagem/data final, fuso); integração: cada tipo, 8 semanais com datas corretas e organizador confirmado em todas, sem limite/ambos → 400, >52 → 400, data final < início → 400, `Single` com campos de limite → 400, valor inválido de tipo → 400, atomicidade (falha no meio não deixa nada), independência (reservar numa não muda as outras), cada ocorrência `ConfirmedCount=1` | concluída — 622 testes verdes (63 novos), format só os 5 WHITESPACE pré-existentes de Program.cs, banco de teste vazio; Dev: `recurrenceType` por nome (TryParse aceitaria "Daily,Weekly"); PATCH ignora campos de recorrência (tipo base) |
| 2 | Back: detalhes/preview por ocorrência + guarda 409 em Update/Cancel | R4 (reservável independente) | Integração: `occurrenceId` válido/inválido/de outra partida, padrão (próxima futura, fallback), lista `occurrences` sem dados de terceiros, partida única inalterada (regressão), `409 series-not-supported` em PATCH e cancel de série e comportamento atual em partida única, reservar em ocorrência da série e independência | concluída — 652 testes verdes (30 novos em MatchSeriesTests + ajustes justificados em MyReservationsTests/MatchDetailsTests), 1 ciclo de correção (occurrenceId vazio → 404), format só 5 WHITESPACE pré-existentes, banco vazio; Vitest 328 verdes |
| 3 | Front: formulário + sucesso + seletor de datas + links com `occurrenceId` | R1, R2, UI | Vitest (campos condicionais, erros por campo, prévia, envio do corpo, sucesso, seletor, links dos cards); E2E Playwright: criar série semanal pela UI, ver N cards na listagem, abrir a 2ª data e solicitar vaga só nela | concluída — Vitest 387 verdes (59 novos + ajustes justificados), lint+tsc+build ok; E2E por arquivo 14/14 + match-series 8/8 (Postgres temporário 5440); anônimo em `?occurrenceId=` inexistente vai ao login antes do 404 (comportamento existente, E2E ajustado) |
| 4 | Docs + ADR 0016 + mapa P1 + revisão do Advisor | — | revisão final do Advisor; gates completos | documentação concluída (ADR 0016 `proposto` e `.adrs/README.md`; `API.md`, `DATA.md`, `ARCHITECTURE.md`, `SECURITY.md`, `QA.md`, `TESTING.md`, `DESIGN_SYSTEM.md`; ADR 0015 item 10 resolvido; notas na spec/plano 0012; mapa `p1-mvp-completion-breakdown.md`; spec 0013 em implementação). revisão final do Advisor: APROVADO COM AJUSTES, aplicados |

## Arquivos previstos

`src/Modules/Matches/Application/{RecurrenceSchedule,CreateMatchUseCase,MatchFieldValidation,GetMatchDetailsUseCase,GetMatchPreviewUseCase,UpdateMatchUseCase,CancelMatchUseCase}.cs`, `Presentation/Controllers/MatchesController.cs`; testes em `src/Tests/Fecha11.Api.Tests/Matches/`; `web/app/partidas/criar/page.tsx`, `web/app/matches/[id]/*`, `web/components/match-card.tsx`, `web/app/minhas-partidas/my-matches-section.tsx`, `web/lib/*`; `web/tests`, `web/e2e`; `.docs/{API,DATA,BUSINESS,QA,TESTING,ARCHITECTURE}.md`, `.adrs/0016-*.md`, `.plans/p1-mvp-completion-breakdown.md`, `.specs/0013-*.md`.

## Testes

Integração com Postgres real em banco vazio dedicado (`fecha11_test0008`; nunca `fecha11_dev`; se a 5432 estiver ocupada por container alheio, Postgres temporário em outra porta + `ConnectionStrings__Fecha11Db` e `FECHA11_TEST_DB_CONNECTION`); Vitest; Playwright (E2E por arquivo de spec por causa do flake documentado de `confirmar-email`). Regressão obrigatória das suítes de listagem, detalhes, edição, cancelamento, reservas e `/me/*`.

## Riscos e rollback

- Contrato de detalhes/preview ganha campos e um parâmetro novo: aditivo, partida única inalterada (regressão cobre). Rollback = reverter o commit (sem migration, sem dados a desfazer; séries já criadas continuam como partidas válidas com N ocorrências).
- Operação mais pesada (até 52 inserts + 52 reservas): 1 `SaveChanges`, volume do MVP aceito pela spec.
- Edição/cancelamento de série bloqueados até a 0014: organizador que errar a série não consegue cancelá-la; mitigação = participantes e organizador ainda gerenciam reservas; dívida explícita e prioridade da 0014.

## Critério de pronto

Acceptance Criteria da spec (seção 6) atendidos e testados; regressões verdes; ADR 0016 `proposto`; docs atualizados; revisão final do Advisor; PR aberto (sem merge).

## Perguntas abertas

Nenhuma bloqueante (RULES §8): sem migration, sem dado destrutivo, sem mudança no invariante de capacidade; P-1 a P-7 só alteram comportamento reversível por código.

## Revisão do Advisor (2026-12-10) — APROVADO COM AJUSTES, incorporados

Sem pendência bloqueante (RULES §8): sem migration, sem mudança de esquema de capacidade, invariante do ADR 0014 intacto (criação só insere linhas novas; o conjunto de ocorrências de um `Match` é imutável após o commit). P-5 (409) e P-3 são reversíveis e conservadores.

- **A1 — guarda `series-not-supported` ANTES de validar e geocodificar:** em `UpdateMatchUseCase` e `CancelMatchUseCase`, um `Take(2)` `AsNoTracking` logo após o 403 (antes da transação, validação e geocoder). Ordem: 404 → 403 → 409 `series-not-supported` → resto. Testes: PATCH de série com corpo inválido → 409 (não 400); PATCH de série com endereço novo → 409 e o geocoder fake não é chamado. Registrar a ordem em `API.md` e no ADR 0016 ("se alguma spec passar a adicionar ocorrências a um `Match` existente, rever a guarda").
- **A2 — contratos separados do PATCH:** tipo próprio para o POST (`CreateMatchRequest : MatchFieldsRequest`, ou equivalente) para o PATCH não aceitar campos de recorrência em silêncio (se mantiver o record único: recorrência não nula no PATCH → 400, testado). `occurrenceCount`/`occurrences` também saem no 200 do PATCH de partida única (`occurrenceCount=1`, lista com 1 item), testado.
- **A3 — front de detalhes fixa a ocorrência:** `page.tsx` lê `searchParams.occurrenceId` e renderiza `<MatchDetailsView key={occurrenceId} occurrenceId=…/>`; `buildDetailsPath`/recargas silenciosas/pós-ação (reservar, cancelar) sempre com `occurrenceId`; ao trocar de data resetar estado (feedback, `confirmingCancel`, `pedidosScrolledRef`, `panelReloadToken`); `OrganizerReservationsPanel` com `key={occurrenceId}`; redirects de login e link de compartilhar preservam `?occurrenceId=`.
- **A4 — preview anônimo:** aceita só `occurrenceId` e devolve o `startsAt` da ocorrência escolhida, **sem** lista nem contagens (R7 da 0009). `generateMetadata`/`fetchPreview` em `web/app/matches/[id]/page.tsx` leem `searchParams.occurrenceId` (entra na chave do `'use cache'` e no `og:url`); ajustar `web/tests/match-preview-metadata.test.ts`.
- **A5:** parâmetro sempre `occurrenceId` (nunca `occurrence`); link de pedidos de `/minhas-partidas`: `/matches/{id}?occurrenceId={occ}#pedidos`.
- **A6 — validação de recorrência só no Create:** `RecurrenceValidation`/`RecurrenceSchedule.TryBuild` chamado só pelo Create depois de `MatchFieldValidation` (não alterar a assinatura compartilhada com o Update). `recurrenceType`: `Enum.TryParse` + `IsDefined` como o `approvalMode` (sem texto numérico; caixa não importa, **substitui** o "PascalCase exata" acima). `recurrenceEndDate` recebido como `string?` e `DateOnly.TryParseExact("yyyy-MM-dd")` com mensagem em PT. Geração limitada a 53 (53ª → recusa por exceder 52; evita estouro/`AddMonths` em ano 9999). Converter `StartsAt` com `ToOffset(-03:00)` antes de `AddMonths` e de calcular a data local. Testes: `Z` perto da meia-noite (`2026-12-11T01:00Z` = dia 10 local); data final = data local da 1ª → 1 ocorrência → 400 com mensagem específica (P-1); data final = data da k-ésima inclusiva; mensal a partir de 31/01 (fevereiro bissexto e não, sem deriva: 31/01, 28/02, 31/03).
- **A7:** reescrever `DATA.md:38` ("série = `Match` com N `MatchOccurrence`; padrão de recorrência não persistido, ADR 0016") e listar como resolução de divergência no ADR 0016.
- **A8 — listagem:** `ListMatchesUseCase` nas ordenações `Recent` e `Distance` acrescenta `.ThenBy(x => x.occurrence.StartsAt)` antes do desempate por `Id` (séries têm o mesmo `CreatedAt` e local). Teste com série nessas ordenações.
- **A9 — detalhes:** `GetMatchDetailsUseCase` injeta `TimeProvider` (próxima ocorrência `Active` com `StartsAt > now`; fallback maior `StartsAt`). `occurrenceId` recebido como `string?`; inválido, inexistente ou de outra partida → **404 `match-not-found`** (convenção de leitura do projeto: nunca 400; ignorar seria pior, pois reservaria a data errada). Vale também para o preview.
- **P-6 DECIDIDO pelo Advisor (vetável):** ocultar, em `/me/reservations`, as reservas do organizador nas próprias ocorrências (filtro em memória `summary.OrganizerId == userId → descartar`, antes de paginar/contar, em `ListMyReservationsUseCase`); campo `isOrganizer` permanece (sempre `false`, documentar). O ADR 0015 item 10 delegava a escolha à 0013; ocultar melhora "Confirmadas", mas o descarte é em memória após o `Take(ReadCap+1)`, então as reservas ainda ocupam o teto de 1.000 (cerca de 20 séries de 52 datas empurram participações reais antigas e disparam o `LogWarning`): dívida ligada ao ADR 0015 item 4 (evolução: filtro no SQL por `OccurrenceId` via contrato em `Shared`). O Tester inverte, com justificativa, `Organizer_sees_own_match_as_isOrganizer_true…` (`MyReservationsTests.cs:668`) e o teste do selo em `web/tests/minhas-partidas.test.tsx:523`; ADR 0015 item 10 → "resolvido na 0013". Entra na fatia 2.
- **O1:** teste de atomicidade com `DbCommandInterceptor` ou `IOrganizerReservationInitializer` falso que lança no k-ésimo insert; conferir que não sobra `Match`, `MatchLocation`, ocorrência nem reserva.
- **O2:** `occurrences` nos detalhes sempre presente (1 item na partida única); `StartsAt > now` coerente com a listagem.
- **O3:** duração ≥ passo (ex.: diária com ≥ 24h) gera ocorrências sobrepostas: recusar com 400 em `EndsAt` ("a duração deve ser menor que o intervalo da recorrência"; mensal usa 28 dias como piso conservador), testado.
- **O4:** prévia do front no fuso America/Sao_Paulo via `Intl`; `recurrenceEndDate` enviado cru (`YYYY-MM-DD`, nunca `toISOString()`); E2E novo com `test.use({ timezoneId: "America/Sao_Paulo" })`.
- **O5:** a tela de sucesso lista cada data como link `/matches/{id}?occurrenceId=…`; o E2E obtém os ids dali (ou da resposta 201) e localiza `match-card-{occurrenceId}` (listagem global é paginada e compartilhada).
- **O6:** helpers de série dos testes não reaproveitam `SingleAsync(o => o.MatchId == …)`; `web/tests/match-card-link.test.tsx` reflete o novo `href` (Tester).
- **O7:** não há UI de edição/cancelamento de partida no `web`; a guarda 409 é só de back/API. ADR 0016 anota que cada ocorrência é alvo independente de notificações (0018).
- **O8:** na fatia 2, "reservar na ocorrência k não muda as outras" cobre `ConfirmedCount` e `availableSlots` das outras N−1 e o cancelamento pelo participante. Critério de pronto: `API.md` com ordem de checagens do PATCH/cancel e o parâmetro `occurrenceId`.
