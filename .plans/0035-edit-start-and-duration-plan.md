# Plano — Edição de partida com data, hora de início e duração

- **Status:** concluído
- **Slug:** 0035-edit-start-and-duration
- **Spec:** `.specs/0035-edit-start-and-duration.md`
- **Data:** 2026-12-14

## Contexto

A criação de partida já pede data, hora de início e duração (seletor `<select>` de 0:30 a 8:00, de 15 em 15 minutos) e calcula o término (`web/lib/match-duration.ts`). A edição de uma data (`web/components/edit-occurrence-form.tsx`) ainda usa dois `datetime-local` (início e término) e a edição da série (`web/components/edit-series-form.tsx`) usa um campo numérico de minutos, opcional e válido só junto com o "Novo horário de início". O back-end valida só `endsAt > startsAt` na data e 1–1440 minutos na série, então existem partidas com duração fora da lista da criação.

## Objetivo

Os dois formulários de edição usam o mesmo modelo da criação (data, hora de início, duração, término calculado), sem alterar API, banco nem regras de bloqueio.

## Não-objetivos

- Mudar API, contratos, banco ou o formulário de criação.
- Mudar as regras de edição por estado (cancelada, já iniciada, `match-frozen`).
- Permitir escolher durações acima de 8 h (só se preserva a já salva).
- Redesenhar a tela de edição.

## Usuários e permissões

Só o organizador edita (regras existentes na tela de edição e no back-end); nada muda. Horários continuam lidos e escritos em São Paulo (`lib/match-schedule.ts`).

## Fluxos e estados

- **Caminho feliz:** abrir a edição de uma data → data, hora, duração e "Termina às HH:mm" preenchidos → alterar → Salvar habilitado → salvar → sucesso.
- **Série:** horário e duração vazios = não alterar; com os dois, envia `startTime` e `durationMinutes`; com só um, erro atual junto ao horário.
- **Carregando/erro/cancelamento:** inalterados (`400` mapeado: `startsAt` → data/hora, `endsAt` → duração; `409` e bloqueios como hoje).
- **Vazio:** não se aplica na data; na série é o estado padrão.

## Requisitos

Os requisitos R1–R8, com prioridades e critérios Given/When/Then, estão em `.specs/0035-edit-start-and-duration.md` §4 e valem integralmente para este plano. Resumo:

| ID  | Requisito                                                                                 | Prioridade | Critério de aceite (resumo)                                          |
| --- | ----------------------------------------------------------------------------------------- | ---------- | -------------------------------------------------------------------- |
| R1  | Data/hora/duração preenchidos a partir do ISO salvo; término exibido                      | Must       | 20:00–21:30 abre como `20:00`, `1:30`, "Termina às 21:30"            |
| R2  | Alterar recalcula o término; `PATCH` envia `startsAt`/`endsAt` ISO                        | Must       | Duração `2:00` envia `endsAt` = início + 2 h                         |
| R3  | Duração salva fora da lista continua editável (opção extra com o valor atual, só na data) | Must       | 100 min abre `1:40` e Salvar desabilitado; 540 min abre `9:00`       |
| R4  | Série: seletor `h:mm` com "Manter a duração atual"; validação conjunta mantida            | Must       | `2:00` + horário envia `durationMinutes: 120`; só um dos dois = erro |
| R5  | Salvar só com alteração (data, hora, duração, capacidade, mínimo, vagas)                  | Must       | Mudar a hora e voltar desabilita Salvar                              |
| R6  | Erros mapeados aos novos campos                                                           | Must       | Data vazia: mensagem junto ao campo, foco no aviso, nada enviado     |
| R7  | Bloqueios desabilitam os novos campos; aviso de "congelada" mantido                       | Must       | Data cancelada: campos e Salvar desabilitados, sem chamada à API     |
| R8  | Testids novos/removidos conforme a spec                                                   | Should     | Só falham os testes que dependiam dos campos removidos               |

## Contratos de dados

Nenhuma entidade ou campo novo. Corpo do `PATCH /api/v1/matches/{id}/occurrences/{occurrenceId}` e da edição de série inalterados. Sem PII nova.

## Integrações

Nenhuma nova. Chamadas existentes mantêm timeout, tratamento de `401`, `400`, `409` e erro genérico.

## Decisões e premissas

- Decisão: reutilizar `computeEnd`/`DURATION_OPTIONS`/`formatDuration` e o `<select>` nativo da criação (`selectClassName`); sem dependência nova nem ADR (mudança só de UI, sem contrato, dado ou estrutura).
- Decisão: a data deriva a duração do par ISO salvo (diferença em minutos) e, se fora da lista, injeta o valor atual como opção extra.
- Premissa: a lista é a da criação (0:30–8:00, 15 em 15 min) mais o valor atual da data. Impacto: evita digitar minutos, preserva valores antigos; reversível.
- Premissa: na série não há valor atual conhecido, então "Manter a duração atual" é o padrão, sem opção extra. Impacto: nenhum dado inventado; reversível.
- Premissa: sem limite novo de 8 h para valores já salvos. Impacto: nenhuma partida antiga perde a duração; reversível.

## Abordagem

1. Em `web/lib/match-duration.ts`, acrescentar `durationBetween(startsAtLocal, endsAtLocal)` (minutos) e `durationOptionsWith(current)` (lista padrão + valor atual ordenado, sem duplicar), com testes unitários (virada de dia, 100 e 540 minutos).
2. Extrair o bloco "data + hora + duração + término" (aviso "do dia seguinte") para um componente compartilhado em `web/components/` somente se a criação puder usá-lo sem alterar seu comportamento; caso contrário, escrever o bloco na edição reutilizando as funções da lib (sem duplicar a lógica de `computeEnd`).
3. Adaptar `edit-occurrence-form.tsx`: estado `startDate`/`startTime`/`durationMinutes`, valores iniciais a partir do ISO salvo (`isoToSaoPauloInput`), `dirty` pelos campos novos e pelos existentes, montagem de `startsAt`/`endsAt` com `computeEnd` + `saoPauloInputToIso`, mapeamento de erros `startsAt`/`endsAt` e bloqueios (campos desabilitados).
4. Adaptar `edit-series-form.tsx`: trocar o `<input type="number">` por `<select>` com "Manter a duração atual" + `DURATION_OPTIONS`, convertendo para minutos no envio e mantendo `validateSeriesTime` (regra conjunta).
5. Atualizar `tests/edit-occurrence-form.test.tsx` e `tests/edit-series-form.test.tsx` (justificando cada mudança) e acrescentar testes dos novos comportamentos.
6. Acrescentar cenário a `web/e2e/match-occurrence-edit.spec.ts`: mudar a duração de uma data e conferir o término no detalhe; rodar isolado com `--workers=1`.
7. Atualizar `.docs/DESIGN_SYSTEM.md` se o bloco virar componente compartilhado.

## Fatias de implementação

| #   | Fatia                                                                             | Requisitos        | Testes                                                                                                                                                                                                                                                              | Status   |
| --- | --------------------------------------------------------------------------------- | ----------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------- |
| 1   | Lib: `durationBetween` e `durationOptionsWith` (puras, com testes)                | R1, R3            | Unidade: 20:00–21:30 → 90; virada de dia; 100 min e 540 min viram opção extra sem duplicar; valor da lista não duplica                                                                                                                                              | concluída (2026-12-14): `durationBetween`/`durationOptionsWith` + testes em `match-duration.test.ts` verdes |
| 2   | Edição de uma data: data + hora + duração + término, dirty, erros, bloqueios      | R1, R2, R3, R5–R8 | Vitest do formulário: preenchimento inicial; duração `2:00` envia `endsAt` correto; 100 min preservada e Salvar desabilitado; hora alterada e revertida desabilita Salvar; data vazia; `400` em `endsAt`/`startsAt`; cancelada/iniciada desabilitam; "dia seguinte" | concluída (2026-12-14): formulário da data com data/hora/duração; `edit-occurrence-form.test.tsx` + lib 62 verdes, Vitest total 1067, `tsc`/`eslint` limpos; 4 testes existentes ajustados (campos removidos) |
| 3   | Edição da série: seletor `h:mm` com "Manter a duração atual" e validação conjunta | R4, R5, R6, R8    | Vitest: padrão vazio e Salvar desabilitado; `2:00` + horário envia 120; só duração → erro junto ao horário; só horário → erro atual                                                                                                                                 | concluída (2026-12-14): seletor `h:mm` com "Manter a duração atual"; `edit-series-form.test.tsx` verde; Vitest total 1069 |
| 4   | E2E Playwright da edição com duração, docs e gates finais                         | R1, R2, R7        | E2E: organizador muda a duração de uma data e vê o novo término no detalhe (`match-occurrence-edit`, `--workers=1`); `lint`, `tsc`, `vitest`                                                                                                                        | concluída com ressalva (2026-12-14): `match-occurrence-edit` 7/7 com o cenário novo; `match-series` falha isolado no teste do /explorar (linha 289), sem relação com a edição (o banco de dev tem 548 ocorrências futuras, mesma causa dos testes de listagem já conhecidos); `lint`/`tsc` limpos |

## Arquivos previstos

- `web/lib/match-duration.ts` — `durationBetween`, `durationOptionsWith`.
- `web/components/edit-occurrence-form.tsx` — novo modelo de campos.
- `web/components/edit-series-form.tsx` — seletor de duração.
- `web/components/` (novo, opcional) — bloco compartilhado de horário.
- `web/tests/match-duration.test.ts` (ou o arquivo existente da lib), `web/tests/edit-occurrence-form.test.tsx`, `web/tests/edit-series-form.test.tsx` — testes.
- `web/e2e/match-occurrence-edit.spec.ts` — cenário novo.
- `.docs/DESIGN_SYSTEM.md` — se houver componente compartilhado.

## Testes

- Unitário: funções da lib de duração.
- Integração: não se aplica (sem back-end).
- E2E: Playwright `match-occurrence-edit` (a API do usuário em :5047 e o `next dev` em :3000 já estão no ar; `--workers=1`).
- Manual: conferir a edição em 390 px e 1280 px.

## Riscos e rollback

- Risco: duração antiga perder o valor ao abrir → opção extra (R3) e testes com 100 e 540 min.
- Risco: conversão ISO ↔ local em borda (virada de dia, horário de verão) → reaproveitar `isoToSaoPauloInput`/`saoPauloInputToIso` e testar a virada.
- Risco: E2E flaky em execução conjunta → rodar isolado e registrar o resultado real.
- Dívida: o bloco data + hora + duração foi copiado da criação em vez de extraído; extrair depois, junto com o DESIGN_SYSTEM.
- Dívida: `aria-describedby` ligando erros aos campos, nos dois formulários (criação e edição), ficou para depois.
- Como reverter: `git revert` do PR; não há migration nem contrato.

## Critério de pronto

- [x] R1–R8 atendidos com os testes acima.
- [x] `npm run lint`, `npx tsc --noEmit`, `npm run test` verdes (reconferido em 2026-12-18 na `main`: Vitest 85 arquivos, 1194 testes).
- [x] `npx playwright test e2e/match-occurrence-edit.spec.ts --workers=1` verde (2026-12-18, na `main`: 7 passaram).
- [x] Nenhum campo `datetime-local` de término restante nos formulários de edição (grep em `web/app` e `web/components`: só um comentário em `partidas/criar/page.tsx`).
- [x] Spec e plano marcados como concluídos.

## Perguntas abertas

| Pergunta                                                                          | Impacto                                     | Bloqueante? | Quem decide |
| --------------------------------------------------------------------------------- | ------------------------------------------- | ----------- | ----------- |
| Confirmar as três premissas de duração (lista, "Manter a duração atual", sem 8 h) | Reversíveis; só mudam o conteúdo do seletor | Não         | Bruno       |
