# 0014 — Edit/cancel a single occurrence vs. the whole series

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída — mesclada na `main` (PR #22)
- **Slug:** match-occurrence-independent-editing
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-11
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p1-mvp-completion-breakdown.md`; `.specs/0013-match-recurrence-creation.md`, `.specs/0006-match-creation.md` (R8); `.docs/BUSINESS.md` (PRD §3.10)

## 1. Escopo

### Dentro do escopo

- Editar **uma ocorrência** isoladamente (sem afetar as demais da série).
- Editar **a série inteira** (propagar a mudança para as ocorrências futuras que ainda não têm participante confirmado além do organizador).
- Cancelar **uma ocorrência** isoladamente.
- Cancelar **a série inteira** (todas as ocorrências futuras, de uma vez).
- As mesmas restrições de `0006` R8 (capacidade não cai abaixo das confirmadas; data/hora/localização não mudam depois de haver reserva confirmada de terceiro) valem por ocorrência.

### Fora do escopo

- Criar a série — `0013` (pré-requisito).
- Adicionar novas ocorrências a uma série já existente — fora do escopo (ver `0013`, premissa de limite fixo na criação).
- Notificar os participantes afetados por uma mudança — P1 adiante nesta mesma fase (`0018`/`0019`), mas a integração em si (quem notificar quando uma série muda) é tratada como gatilho a ser conectado quando `0018` existir, não implementada aqui.

## 2. Contexto

"Organizadores podem editar: uma única ocorrência, ou a série inteira. Mudanças em uma ocorrência não podem afetar as demais sem querer" (PRD §3.10, citação direta). Esta é a regra mais delicada da recorrência — fácil de implementar errado (edição vazando entre ocorrências).

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Organizador |
| Decisão ou ação que muda | Organizador ajusta um detalhe pontual (ex.: mudar o horário de uma única semana) sem bagunçar a série toda, ou propaga uma mudança real (ex.: trocar o preço de toda a série) |
| Resultado esperado | Edição previsível, sem efeito colateral em ocorrência que o organizador não pretendia tocar |
| Métrica de sucesso | Zero relatos de "editei uma e mudou todas" ou vice-versa |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Editar uma ocorrência isolada | Must | Given uma ocorrência de uma série, When o organizador edita só ela, Then só aquela ocorrência muda; as demais da série permanecem como estavam |
| R2 | Editar a série inteira | Must | Given uma série, When o organizador escolhe "aplicar a todas", Then a mudança se aplica a **todas as ocorrências futuras** que só têm o organizador como confirmado (sem outro participante ainda) |
| R3 | Série com ocorrências já com participante confirmado | Must | Given uma edição de série que inclui uma ocorrência com participante confirmado além do organizador, When aplicar, Then essa ocorrência específica **não** recebe a mudança nos campos restritos por `0006` R8 (capacidade abaixo das confirmadas, data/hora/localização); o organizador é informado de quais ocorrências ficaram de fora e por quê |
| R4 | Ocorrências passadas nunca mudam | Must | Given uma edição de série, Then ocorrências cuja data já passou nunca são alteradas, seja qual for o modo escolhido |
| R5 | Cancelar uma ocorrência isolada | Must | Given uma ocorrência, When o organizador cancela só ela, Then só aquela vira "cancelada"; as demais da série continuam ativas |
| R6 | Cancelar a série inteira | Must | Given uma série, When o organizador escolhe "cancelar toda a série", Then todas as ocorrências futuras (não as passadas) viram "canceladas" de uma vez |
| R7 | Permissão | Must | Given um usuário que não é o organizador, When tentar qualquer ação desta spec, Then é recusado (403) |

## 5. Fluxos e estados

- **Caminho feliz (ocorrência isolada):** organizador abre uma ocorrência específica da série → edita → só ela muda.
- **Caminho feliz (série):** organizador abre a série → escolhe "aplicar a todas as futuras" → todas as elegíveis mudam, as com participante de terceiro ficam de fora e são listadas.
- **Vazio:** não se aplica.
- **Carregando:** edição de série mostra progresso (pode envolver várias ocorrências).
- **Erro:** tentativa de editar campo restrito numa ocorrência com participante confirmado (fora do organizador) — mensagem clara, não falha silenciosa.
- **Sucesso parcial:** **esperado e correto** no caso de R3 — parte da série muda, parte não, e o organizador é informado exatamente do que ficou de fora (não é um bug, é o comportamento certo).
- **Cancelamento/retry:** organizador pode descartar a edição sem aplicar.

## 6. Acceptance Criteria

- [ ] Given uma série de 4 ocorrências, When editar só a 2ª, Then só a 2ª muda.
- [ ] Given a mesma série sem nenhum participante confirmado além do organizador, When editar "a série toda", Then as 4 mudam.
- [ ] Given a mesma série, mas a 3ª já tem um participante confirmado, When editar a série toda mudando a capacidade para um valor abaixo do atual, Then a 3ª fica de fora da mudança e isso é informado ao organizador.
- [ ] Given uma ocorrência já no passado, When tentar incluí-la numa edição de série, Then ela nunca é alterada.
- [ ] Given o cancelamento de uma ocorrência isolada, Then as demais da série continuam ativas.
- [ ] Given o cancelamento da série inteira, Then todas as futuras ficam canceladas, as passadas não mudam.

## 7. O que fazer

1. Endpoints: `PATCH /api/v1/matches/{id}/occurrences/{occId}` (uma ocorrência) e `PATCH /api/v1/matches/{id}/series` (toda a série, com a lógica de elegibilidade de R3).
2. Endpoints de cancelamento equivalentes: `/occurrences/{occId}/cancel` e `/series/cancel`.
3. Lógica de elegibilidade por ocorrência (tem só o organizador confirmado? pode receber a mudança. Tem outro participante confirmado? aplica as restrições de `0006` R8).
4. UI: ao editar/cancelar uma partida de uma série, perguntar "só esta ocorrência" ou "toda a série", com um resumo de quantas ocorrências seriam afetadas antes de confirmar.

## 8. O que não fazer

- Não aplicar mudança de série a ocorrências já passadas.
- Não permitir que alguém além do organizador edite ou cancele.
- Não falhar silenciosamente uma edição de série parcial — sempre informar o que não mudou e por quê (R3).

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Depende de `0013` (séries existirem) | Ordem do mapa já garante isso |
| Risco | É fácil implementar a propagação de série de forma que vaze para ocorrências que não deveriam mudar (o próprio risco que a PRD cita explicitamente) | Teste de integração dedicado, com uma série mista (algumas ocorrências com e sem participante de terceiro), verificando exatamente quais mudam e quais não |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo edição/cancelamento de ocorrência isolada, de série completa, e de série mista (parcialmente elegível).
- **Evidência esperada:** suíte de testes passando, com o teste de série mista explicitamente verificando o "vazamento zero" entre ocorrências.
- **Comportamento observável:** editar uma ocorrência isolada nunca muda as datas/capacidades das irmãs da mesma série.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Como o organizador fica sabendo quais ocorrências ficaram de fora de uma edição de série (R3): mensagem na hora, ou lista persistida em algum lugar (premissa: mensagem na hora, sem persistência extra) | Baixo | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Segunda spec do épico `p1-mvp-completion` |
| 2026-12-11 | Implementação (código e testes concluídos; ADR 0017 `proposto`; plano `.plans/0014-match-occurrence-independent-editing-plan.md`). **Pendência bloqueante B1 resolvida pelo responsável (opção A):** campo congelado do `Match` alterado na série com terceiro confirmado em data futura ativa recusa a operação inteira (`409 match-frozen` + `blockingOccurrences`); `description`/`additionalInstructions` livres; sem override por ocorrência e sem migration; limites aceitos ("só esta data" muda apenas `startsAt`/`endsAt`/`totalCapacity`/`minimumPlayers`; campos compartilhados aparecem também nas datas realizadas). Desvio do texto literal de R3 registrado no ADR 0017 | Preço, aprovação, idade, nome, categoria, nível e endereço moram no `Match` e valem para toda a série; sucesso parcial por campo compartilhado exigiria override por ocorrência (migration) |
| 2026-12-11 | Premissas adotadas, vetáveis no ADR 0017 e sem pergunta bloqueante: P-2 hora/duração/mínimo na série aplicam só às futuras ativas sem terceiro confirmado (as demais ficam de fora com motivo); P-3 a série troca hora e duração mantendo a data local de cada ocorrência; P-4 cancelar uma data isolada é permitido depois do início; P-5 `Match` só vira `Cancelled` quando todas as ocorrências cancelam; P-6 cancelar não altera reservas (ADR 0014 P-B); P-7 `PATCH`/`cancel` legados em série respondem `409 series-scope-required` (substitui `series-not-supported`); P-8 "ficou de fora" só na resposta, sem persistência. Endpoints: `PATCH`/`POST cancel` em `/matches/{id}/occurrences/{occId}` e `/matches/{id}/series`; `?dryRun=true` nas duas rotas de série (resumo "quantas datas", sem persistir nem geocodificar); resultado por campo (`appliedFields`/`skipped` com motivo) | Fechar as lacunas da spec sem decisão de produto nova; resposta à pergunta aberta sobre "quais ficaram de fora" (mensagem na hora, sem persistência) |
