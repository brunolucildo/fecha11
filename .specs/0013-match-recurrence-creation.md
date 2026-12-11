# 0013 — Match recurrence creation

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída — mesclada na `main` (PR #21)
- **Slug:** match-recurrence-creation
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-10
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p1-mvp-completion-breakdown.md`; `.specs/0006-match-creation.md`, `.specs/0010-reservation-request-auto-approval-capacity.md`; `.docs/BUSINESS.md` (PRD §3.10), `.docs/DATA.md`

## 1. Escopo

### Dentro do escopo

- Ao criar uma partida (estendendo `0006`), escolher um tipo de recorrência: única (comportamento já existente), diária, semanal, quinzenal ou mensal.
- Para recorrências diferentes de "única", definir o limite da série: até uma data final, ou por uma quantidade de ocorrências — o organizador escolhe um dos dois (não há recorrência infinita).
- Geração das `MatchOccurrence` da série no momento da criação, cada uma com capacidade, preço, modo de aprovação e demais campos herdados do template da série, mas com participantes e status **independentes** desde o nascimento.
- Organizador também confirmado como participante em **cada** ocorrência gerada (mesma regra de `0010` R12, aplicada por ocorrência).

### Fora do escopo

- Editar uma ocorrência isoladamente ou a série inteira depois de criada → `0014-match-occurrence-independent-editing`.
- Gerar novas ocorrências além do limite definido na criação (ex.: "série contínua sem fim") — não pedido; se o organizador quiser mais depois, cria uma nova série (decisão registrada como premissa, não bloqueante).
- Upload de imagem, mapa, lista de espera, notificações — outras specs deste épico.

## 2. Contexto

"Suportar recorrência: única, diária, semanal, quinzenal, mensal. Modelar partidas recorrentes como uma série com ocorrências individuais" (PRD §3.10, `BUSINESS.md`). `0006` já cobre o caso "única"; esta spec adiciona os outros quatro tipos.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Organizador |
| Decisão ou ação que muda | Organizador cria um "rachão toda terça" de uma vez, em vez de recriar a partida toda semana |
| Resultado esperado | N ocorrências criadas de uma vez, cada uma reservável independentemente |
| Métrica de sucesso | Redução do esforço do organizador para manter uma partida recorrente ativa |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Escolher tipo de recorrência | Must | Given o formulário de criação, When escolher diária/semanal/quinzenal/mensal, Then os campos de limite da série (R2) aparecem |
| R2 | Limite da série obrigatório para recorrências | Must | Given um tipo de recorrência diferente de "única", When não informar nem uma data final nem uma quantidade de ocorrências, Then a criação é recusada — é obrigatório escolher um dos dois limites |
| R3 | Geração das ocorrências | Must | Given uma recorrência válida com limite definido, When criar, Then todas as ocorrências da série são geradas na mesma transação, com as datas calculadas a partir do padrão (diária/semanal/quinzenal/mensal) |
| R4 | Independência desde a criação | Must | Given as ocorrências recém-geradas, Then cada uma tem sua própria capacidade, participantes e status, mesmo todas herdando os mesmos valores iniciais do template da série |
| R5 | Organizador confirmado em cada ocorrência | Must | Given a série criada, Then o organizador aparece como participante confirmado em **todas** as ocorrências geradas (mesma regra de `0010` R12, repetida por ocorrência) |
| R6 | Limite máximo de ocorrências por criação | Must | Given uma quantidade de ocorrências maior que o limite do sistema (premissa: 52, cerca de um ano de recorrência semanal), When tentar criar, Then é recusado com mensagem explicando o limite |
| R7 | Validação de datas coerentes | Must | Given uma data final anterior à data de início, When criar, Then é recusado |

## 5. Fluxos e estados

- **Caminho feliz:** organizador escolhe "semanal", define "até 31/03" (ou "12 ocorrências") → sistema gera as 12 ocorrências de uma vez → todas aparecem na listagem (`0007`/`0008`) nas datas corretas.
- **Vazio:** não se aplica.
- **Carregando:** formulário mostra carregando ao gerar a série (pode levar um instante a mais que a criação de uma única ocorrência).
- **Erro:** limite de série ausente, limite de ocorrências excedido, datas incoerentes — mensagens específicas.
- **Sucesso parcial:** a geração é atômica — ou todas as ocorrências da série são criadas, ou nenhuma (rollback em caso de falha no meio).
- **Cancelamento/retry:** organizador pode descartar o formulário sem salvar.

## 6. Acceptance Criteria

- [ ] Given recorrência semanal com 8 ocorrências pedidas, When criar, Then 8 `MatchOccurrence` existem, uma por semana, todas com o organizador confirmado.
- [ ] Given recorrência sem limite definido, When tentar criar, Then é recusado.
- [ ] Given uma quantidade de ocorrências acima do limite do sistema, When tentar criar, Then é recusado.
- [ ] Given a série criada, Then cada ocorrência é reservável e gerenciável independentemente (nenhuma reserva nem cancelamento em uma afeta as outras nesta spec).

## 7. O que fazer

1. Estender o endpoint de criação de `0006` para aceitar o tipo de recorrência e o limite da série.
2. Lógica de geração de datas por padrão de recorrência (diária/semanal/quinzenal/mensal), respeitando o limite escolhido.
3. Criar todas as `MatchOccurrence` da série numa única transação, cada uma com sua própria reserva confirmada do organizador (reaproveitando a lógica de `0010` R12).
4. Campo de UI para tipo de recorrência e limite da série (data final ou quantidade) no formulário de criação.

## 8. O que não fazer

- Não implementar edição de ocorrência individual ou da série (isso é `0014`).
- Não gerar ocorrências além do limite definido na criação.
- Não permitir recorrência sem limite.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Depende de `0006` (criação de partida) e `0010` (reserva confirmada do organizador) | Ordem do mapa já garante isso |
| Risco | Gerar muitas ocorrências de uma vez pode ser uma operação pesada | Limite de 52 ocorrências (R6) mantém a operação previsível, dado o volume pequeno esperado (`ARCHITECTURE.md`) |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo geração de série com cada tipo de recorrência, validação de limite ausente/excedido, e independência das ocorrências geradas.
- **Evidência esperada:** suíte de testes passando; série real criada via UI aparecendo corretamente na listagem.
- **Comportamento observável:** 12 ocorrências semanais aparecem nas 12 datas corretas, cada uma reservável separadamente.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Limite máximo de ocorrências por criação (premissa: 52) | Baixo | Não | Bruno |
| Organizador quer estender uma série além do limite original: cria uma nova série, não há "continuar a mesma" nesta spec (premissa) | Médio — pode ser incômodo na prática, mas não foi pedido | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Primeira spec do épico `p1-mvp-completion` |
| 2026-12-05 | Auditada via `refine-spec`: corrigida a tabela de dependências do mapa (`p1-mvp-completion-breakdown.md`), que não listava `0010` como dependência apesar de R5 já exigi-la | O texto da própria spec (seção 9) já citava `0010` corretamente; só o mapa estava desatualizado |
| 2026-12-10 | Implementação (código e testes concluídos; ADR 0016 `proposto`; plano `.plans/0013-match-recurrence-creation-plan.md`). Premissas adotadas, todas vetáveis e sem pergunta bloqueante: P-1 série com 2 a 52 ocorrências (1 data = única); P-2 mensal em dia inexistente cai no último dia do mês, sem deriva; P-3 padrão da recorrência não persistido, sem migration; P-4 limite por data final inclusivo em data local America/São Paulo; P-5 editar/cancelar partida com mais de uma ocorrência devolve `409 series-not-supported` até a 0014 (nota 2026-12-11: substituído por `series-scope-required` pela spec 0014, ADR 0017); P-6 reservas do organizador nas próprias ocorrências ocultas em `/me/reservations`; P-7 detalhes sem `occurrenceId` mostram a próxima ocorrência ativa futura. Detalhes e preview passaram a aceitar `occurrenceId` (`404` se inválido) e a tela de detalhes ganhou o seletor "Datas da partida" | Série utilizável de ponta a ponta sem antecipar a 0014 |
