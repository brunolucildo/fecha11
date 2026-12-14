# 0035 — Edição de partida com data, hora de início e duração

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída
- **Slug:** edit-start-and-duration
- **Data:** 2026-12-14
- **Atualizado em:** 2026-12-14
- **Owner:** Bruno Silva
- **Relacionados:** `0032-ui-redesign` (criação já no modelo início + duração, `web/lib/match-duration.ts`), `0033-prefilled-slots`, `0014-match-occurrence-independent-editing` (regras de edição por data e por série), `.specs/0034-profile-photo.md` (padrões de formulário com botão salvar só quando há alteração)

## 1. Escopo

### Dentro do escopo

- Formulário de edição de uma data da partida (`web/components/edit-occurrence-form.tsx`): trocar os dois campos "Início" e "Término" (`datetime-local`) por **Data**, **Hora de início** e **Duração**, como na criação; o término é calculado e mostrado.
- Formulário de edição da série (`web/components/edit-series-form.tsx`): trocar o campo numérico "Duração (minutos)" por um seletor de duração no formato `h:mm`, mantendo o "Novo horário de início" e o comportamento opcional dos dois campos (vazio = não alterar).
- Reaproveitar `web/lib/match-duration.ts` (`computeEnd`, `DURATION_OPTIONS`, `formatDuration`). A criação usa um `<select>` nativo (`criar-partida-duration-select`, `selectClassName`); a edição usa o mesmo tipo de controle e estilo.
- Ao abrir a edição de uma data, derivar a duração do par início/término já salvo.
- Testes de unidade, componente e E2E Playwright dos dois fluxos.

### Fora do escopo

- Qualquer mudança no back-end ou nos contratos de API: a API continua recebendo `startsAt`/`endsAt` (ocorrência) e `startTime`/`durationMinutes` (série, 1 a 1440 minutos).
- Mudar o formulário de criação (já entregue).
- Mudar as regras de edição por estado: data cancelada, já iniciada, partida cancelada e `match-frozen` (com jogadores confirmados só a capacidade pode mudar) seguem como hoje; só os campos mudam.
- Redesenhar a tela de edição além do necessário.

## 2. Contexto

A criação de partida (spec 0032) passou a pedir data, hora de início e duração (seletor de 0:30 a 8:00, de 15 em 15 minutos), calculando o término. A edição ficou para trás: a edição de uma data ainda usa dois campos `datetime-local` (`editar-partida-starts-at-input` e `editar-partida-ends-at-input`) e a edição da série usa um campo numérico de minutos (`editar-partida-duration-input`). A pessoa vê dois modelos mentais diferentes para a mesma informação e pode digitar um término incoerente. O back-end valida só `endsAt > startsAt` na ocorrência e `durationMinutes` de 1 a 1440 na série, então partidas já salvas podem ter durações fora da lista da criação (ex.: 100 minutos ou mais de 8 h).

## 3. Necessidade de negócio

| Item                     | Descrição                                                                                       |
| ------------------------ | ----------------------------------------------------------------------------------------------- |
| Usuário/papel afetado    | Organizador que edita uma data ou a série de uma partida                                        |
| Decisão ou ação que muda | Passa a editar "quando começa e quanto dura", como ao criar                                     |
| Resultado esperado       | Criar e editar usam o mesmo modelo; menos erro de digitação e nenhum término anterior ao início |
| Métrica de sucesso       | Nenhum campo `datetime-local` de término sobra nos formulários de edição; E2E da edição verdes  |

## 4. Requisitos

| ID  | Requisito                                                                                                                                                                                                                                                                                                                                                                                                                                                       | Prioridade | Critério de aceite                                                                                                                                                                                                                                                                                      |
| --- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| R1  | A edição de uma data mostra **Data**, **Hora de início** e **Duração**, preenchidos a partir do início/término salvos (fuso de São Paulo, `isoToSaoPauloInput`); o término é exibido ("Termina às HH:mm", com "do dia seguinte" quando cruza a meia-noite), como na criação.                                                                                                                                                                                    | Must       | Given uma data de 20:00 a 21:30, When abro a edição, Then vejo a data, `20:00`, duração `1:30` e "Termina às 21:30".                                                                                                                                                                                    |
| R2  | Alterar data, hora ou duração recalcula o término; ao salvar, o `PATCH` envia `startsAt` e `endsAt` ISO calculados (`saoPauloInputToIso`), com o mesmo formato de hoje; os demais campos do corpo não mudam.                                                                                                                                                                                                                                                    | Must       | Given a data acima, When mudo a duração para `2:00` e salvo, Then o corpo enviado tem `endsAt` = início + 2 h e a tela confirma o sucesso.                                                                                                                                                              |
| R3  | Uma duração salva fora da lista padrão (não múltipla de 15 min, abaixo de 0:30 ou acima de 8:00) continua editável: o seletor inclui o valor atual como opção extra (ex.: `1:40`, `9:00`), sem alterá-lo se a pessoa não mexer. Vale só para a data; a série não recebe a duração atual (ver premissa).                                                                                                                                                         | Must       | Given uma data com 100 minutos, When abro a edição sem mexer, Then a duração mostra `1:40` e o botão Salvar permanece desabilitado; Given uma com 540 minutos, Then mostra `9:00` e o término correto.                                                                                                  |
| R4  | Na série, o seletor de duração tem uma primeira opção "Manter a duração atual" (valor vazio, padrão). Horário e duração continuam valendo só juntos (regra existente): enviar um sem o outro mostra o erro atual no campo. Com os dois, o `PATCH` leva `startTime` e `durationMinutes` em minutos (ex.: `2:00` → 120).                                                                                                                                          | Must       | Given a edição da série, When escolho `2:00` e um horário e salvo, Then o `PATCH` leva `durationMinutes: 120` e `startTime`; When escolho só a duração, Then aparece "Informe o horário junto com a duração." junto ao horário, e nada é enviado; Given nada preenchido, Then Salvar fica desabilitado. |
| R5  | O botão Salvar da data continua habilitado só quando algo mudou: data, hora de início, duração (comparados ao valor salvo) ou capacidade, mínimo e vagas preenchidas; voltar ao valor original desabilita de novo.                                                                                                                                                                                                                                              | Must       | Given o formulário aberto, When mudo a hora e volto ao valor original, Then Salvar fica desabilitado.                                                                                                                                                                                                   |
| R6  | Validação e erros mapeados aos novos campos: data ou hora vazia → "Informe a data e a hora de início." junto à data/hora (`aria-invalid`); erros do servidor para `startsAt` aparecem junto à data/hora e os de `endsAt` junto à duração, como na criação; `409` e bloqueios (cancelada, já iniciada, congelada) inalterados.                                                                                                                                   | Must       | Given data vazia, When tento salvar, Then vejo a mensagem junto ao campo, o foco vai ao aviso de resultado e nada é enviado; Given resposta `400` com erro em `endsAt`, Then a mensagem aparece junto à duração.                                                                                        |
| R7  | Bloqueios desabilitam os novos campos como desabilitavam os antigos (data cancelada ou já iniciada), e o aviso de "já há jogadores confirmados: só a capacidade pode mudar" continua aparecendo.                                                                                                                                                                                                                                                                | Must       | Given uma data cancelada, When abro a edição, Then data, hora e duração estão desabilitadas, o aviso aparece e Salvar fica desabilitado, sem chamada à API.                                                                                                                                             |
| R8  | Testids: os campos da data usam `editar-partida-start-date-input`, `editar-partida-occurrence-start-time-input`, `editar-partida-occurrence-duration-select` e `editar-partida-end-time` (término), distintos dos da série para não colidirem; na série o seletor mantém `editar-partida-duration-input`/`-error` e o horário mantém `editar-partida-start-time-input`. Os testids removidos (`…-starts-at-input`, `…-ends-at-input`) saem junto com os campos. | Should     | Given os testes Vitest atuais, When rodam, Then só falham os que dependiam dos campos removidos, e cada um é atualizado com justificativa.                                                                                                                                                              |

## 5. Fluxos e estados

- **Caminho feliz:** abrir a edição de uma data → ver data, hora, duração e término preenchidos → alterar → Salvar habilitado → salvar → mensagem de sucesso (comportamento atual).
- **Vazio:** não se aplica na data (a edição sempre parte de uma data existente). Na série, horário e duração vazios significam "não alterar".
- **Carregando:** inalterado (esqueleto da tela de edição e botão "Salvando…").
- **Erro:** validação local por campo (R6); erros do servidor (`400`, `409`, partida iniciada, cancelada, congelada) continuam como hoje.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** sair da tela descarta as alterações (inalterado).

## 6. Acceptance Criteria

- [ ] Given a edição de uma data, When abro, Then vejo data, hora de início, duração e término calculado, sem nenhum campo de término editável.
- [ ] Given uma duração salva fora da lista padrão, When abro e salvo outra alteração sem mexer na duração, Then ela é preservada no `endsAt` enviado.
- [ ] Given um término que cruza a meia-noite, When o calculo, Then aparece "do dia seguinte" e o `endsAt` enviado está correto.
- [ ] Given a edição da série, When escolho horário e duração, Then o `PATCH` envia `startTime` e `durationMinutes` corretos; com só um, o erro conjunto aparece.
- [ ] Given qualquer edição, When nada mudou, Then Salvar está desabilitado.
- [ ] Given data cancelada ou já iniciada, When abro a edição, Then os novos campos estão desabilitados.
- [ ] `npm run lint`, `tsc` e `vitest` verdes; E2E Playwright `match-occurrence-edit` passa e ganha um cenário que muda a duração de uma data e confere o término na tela de detalhe.

## 7. O que fazer

1. Reutilizar `computeEnd`/`DURATION_OPTIONS`/`formatDuration` e extrair, se simples, o bloco "data + hora + duração + término" compartilhado com a criação, sem duplicar a lógica.
2. Adaptar `edit-occurrence-form.tsx`: estado em data/hora/duração, derivação inicial do ISO salvo (com opção extra quando fora da lista), `dirty` por esses campos, montagem de `startsAt`/`endsAt` no envio e mapeamento de erros (R6).
3. Adaptar `edit-series-form.tsx`: seletor `h:mm` com "Manter a duração atual" e a validação conjunta existente (R4).
4. Atualizar os testes Vitest existentes (`edit-occurrence-form.test.tsx`, `edit-series-form.test.tsx`), justificando cada mudança, e acrescentar o cenário de E2E em `web/e2e/match-occurrence-edit.spec.ts`.
5. Atualizar `.docs/DESIGN_SYSTEM.md` se o bloco de horário virar componente compartilhado.

## 8. O que não fazer

- Não alterar a API, os contratos nem o banco.
- Não permitir editar o término diretamente.
- Não mudar o fuso (continua São Paulo) nem as regras de bloqueio por estado.
- Não limitar a duração salva a 8 h: valores existentes fora da lista devem ser preservados (R3).
- Não remover testids que continuem válidos.

## 9. Riscos e dependências

| Tipo        | Descrição                                                                                         | Mitigação                                                                           |
| ----------- | ------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------- |
| Dependência | `web/lib/match-duration.ts` e o estilo de `<select>` da criação                                   | Reutilizar sem alterar o contrato público desses módulos                            |
| Risco       | Durações antigas fora do padrão perderem o valor ao abrir a edição                                | R3: opção extra com o valor atual; testes com 100 e 540 minutos                     |
| Risco       | Conversão ISO ↔ local em datas de borda (virada de dia, horário de verão)                         | Reaproveitar `isoToSaoPauloInput`/`saoPauloInputToIso`; teste com virada de dia     |
| Risco       | O E2E atual de edição não toca nos campos de data e hora, então a regressão passaria despercebida | Cenário novo no E2E (critério em §6), rodado isolado com `--workers=1` e registrado |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** de `/web`: `npm run lint`, `npx tsc --noEmit`, `npm run test`, `npx playwright test e2e/match-occurrence-edit.spec.ts --workers=1`.
- **Evidência esperada:** todos verdes, com testes novos cobrindo R1–R7.
- **Comportamento observável:** a edição de data e de série usa data, hora de início e duração, igual à criação, sem campo de término editável.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                                                                                                                                         | Impacto                                                       | Bloqueante? | Quem decide |
| ------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------- | ----------- | ----------- |
| Premissa: o seletor usa a lista da criação (0:30 a 8:00, de 15 em 15 min) mais o valor atual quando fora dela                                                             | Evita digitar minutos; valores antigos continuam preservados  | Não         | Bruno       |
| Premissa: na edição de uma data não se escolhe uma duração acima de 8 h (só se preserva a já salva); o limite de 1440 min da série existe no back-end, não é exposto aqui | Mesmo limite prático da criação; reversível, só front-end     | Não         | Bruno       |
| Premissa: na série, o valor atual da duração não é conhecido no formulário; por isso a opção "Manter a duração atual" é o padrão e não há opção extra                     | Evita inventar um valor atual que a tela de edição não recebe | Não         | Bruno       |

## 12. Refinamento

| Data       | O que mudou                                                                                                                                                                                                                                                                                                                                                  | Motivo                                                                                                                                  |
| ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | --------------------------------------------------------------------------------------------------------------------------------------- |
| 2026-12-14 | Spec criada (rascunho); escopo confirmado no quiz de Bruno                                                                                                                                                                                                                                                                                                   | Edição de partida ainda usava início e fim                                                                                              |
| 2026-12-14 | Status `pronta`. Seletor da criação é `<select>` nativo (não `OptionPicker`); série com duração opcional exige opção "Manter a duração atual" (R4); R3 vale para durações antigas (ex.: 100 e 540 min); novos R6/R7 (erros e bloqueios); R8 com testids afetados; remoção da restrição de "no máximo 8 h"; E2E atual não cobre data/hora, então cenário novo | Auditoria contra `edit-occurrence-form.tsx`, `edit-series-form.tsx`, `criar/page.tsx`, `MatchFieldValidation.cs` e os testes existentes |
