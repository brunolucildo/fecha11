# 0025 — Friend groups: match integration

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída (mesclada)
- **Slug:** friend-groups-match-integration
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p2-future-breakdown.md`; `.specs/0024-friend-groups-manage.md`, `.specs/0006-match-creation.md`, `.specs/0008-location-discovery-filters.md`

## 1. Escopo

### Dentro do escopo

- Ao criar uma partida, convidar um grupo inteiro de uma vez (cada membro vira uma solicitação de reserva automática, respeitando o modo de aprovação da partida).
- Filtro/ordenação "partidas da minha turma" na descoberta (`0008`), mostrando partidas organizadas por membros de grupos do usuário.

### Fora do escopo

- Criar/gerenciar o grupo em si → `0024` (pré-requisito).
- Chat do grupo → `0026`/`0027` são sobre partida/DM, não sobre grupo; conversa de grupo de amigos (fora do contexto de uma partida) não foi pedida.

## 2. Contexto

O valor real de "turma fixa de amigos" é poder convidar todo mundo de uma vez, e ver com prioridade o que a turma está organizando — sem isso, `0024` é só uma lista de contatos sem uso prático.

## 3. Necessidade de negócio

| Item                     | Descrição                                                                     |
| ------------------------ | ----------------------------------------------------------------------------- |
| Usuário/papel afetado    | Organizador (convida o grupo); membros do grupo (descobrem partidas da turma) |
| Decisão ou ação que muda | Organizador não precisa convidar pessoa por pessoa                            |
| Resultado esperado       | Grupo convidado de uma vez; partidas da turma em destaque                     |
| Métrica de sucesso       | % de partidas criadas com convite de grupo                                    |

## 4. Requisitos

| ID  | Requisito                               | Prioridade | Critério de aceite                                                                                                                                                                                                                    |
| --- | --------------------------------------- | ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| R1  | Convidar grupo ao criar partida         | Must       | Given um grupo do organizador, When ele seleciona o grupo ao criar a partida, Then cada membro recebe uma solicitação de reserva automática (pendente ou confirmada, conforme o modo de aprovação da partida — reaproveitando `0010`) |
| R2  | Convite de grupo respeita capacidade    | Must       | Given um grupo maior que a capacidade restante da partida, When convidar, Then os membros que excedem a capacidade (em modo automático) são recusados individualmente, sem travar o convite dos demais                                |
| R3  | Convite de grupo respeita elegibilidade | Must       | Given um membro do grupo fora da faixa etária da partida, When convidar o grupo, Then esse membro específico é recusado, os demais seguem normalmente                                                                                 |
| R4  | Filtro "partidas da minha turma"        | Must       | Given grupos dos quais o usuário é membro, When aplicar esse filtro em `0008`, Then só aparecem partidas organizadas por outros membros desses grupos                                                                                 |
| R5  | Convite de grupo só pelo organizador    | Must       | Given um usuário que não é o organizador da partida, When tentar convidar um grupo para ela, Then é recusado                                                                                                                          |

## 5. Fluxos e estados

- **Caminho feliz:** organizador cria a partida → escolhe "convidar grupo X" → todos os membros elegíveis viram solicitantes/confirmados de uma vez.
- **Vazio:** organizador sem nenhum grupo não vê a opção de convidar grupo (não um erro, só ausência da opção).
- **Carregando:** convite de grupo mostra progresso (pode envolver vários membros).
- **Erro:** membro fora da capacidade/faixa etária é listado como "não convidado, motivo X", sem travar o restante.
- **Sucesso parcial:** **esperado** — parte do grupo pode ser convidada, parte não, cada um com o motivo.
- **Cancelamento/retry:** organizador pode tentar convidar de novo os que falharam, individualmente, pela tela normal de partida.

## 6. Acceptance Criteria

- [ ] Given um grupo com vagas suficientes, When convidar ao criar a partida, Then todos os membros viram solicitantes/confirmados.
- [ ] Given um grupo maior que a capacidade restante, When convidar, Then os que excedem são listados como não convidados, os demais são convidados normalmente.
- [ ] Given o filtro "partidas da minha turma", Then só partidas de organizadores dos grupos do usuário aparecem.
- [ ] Given um usuário que não é organizador, When tentar convidar um grupo para a partida de outro, Then é recusado.

## 7. O que fazer

1. Endpoint de convite de grupo na criação de partida, reaproveitando a lógica de solicitação/capacidade de `0010` por membro.
2. Extensão do endpoint de busca de `0008` com o filtro "partidas da minha turma".
3. UI: seleção de grupo ao criar partida; chip de filtro de turma na descoberta.

## 8. O que não fazer

- Não travar o convite inteiro por causa de um membro inelegível — tratar membro a membro.
- Não permitir que alguém além do organizador convide um grupo para a partida dele.

## 9. Riscos e dependências

| Tipo        | Descrição                                                                                                                                                              | Mitigação                                                                                                        |
| ----------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------- |
| Dependência | Depende de `0024` (grupos existirem), `0006` (criação de partida) e `0008` (descoberta/filtros)                                                                        | Ordem do mapa já garante isso                                                                                    |
| Risco       | Reaproveitar a trava de capacidade de `0010` para múltiplos convites simultâneos (todo o grupo de uma vez) é uma variação do mesmo risco de concorrência já tratado lá | Processar os convites do grupo sequencialmente dentro da mesma trava transacional, não em paralelo descontrolado |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo convite de grupo completo, convite parcial (capacidade/idade), e o filtro de turma na descoberta.
- **Evidência esperada:** suíte de testes passando; grupo real convidado de uma vez via UI.
- **Comportamento observável:** criar uma partida convidando um grupo gera reservas para todos os membros elegíveis de uma vez.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                                                                                                                                                    | Impacto | Bloqueante? | Quem decide |
| ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ------- | ----------- | ----------- |
| Convite de grupo em modo de aprovação manual cria reservas pendentes para todos, ou só avisa o organizador para aprovar depois (premissa: cria pendentes, como qualquer solicitação) | Baixo   | Não         | Bruno       |

## 12. Refinamento

| Data       | O que mudou                                                   | Motivo                          |
| ---------- | ------------------------------------------------------------- | ------------------------------- |
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote)                 | Sexta spec do épico `p2-future` |
| 2026-12-05 | Auditada via `refine-spec`; sem achados que exigissem mudança | Checklist já estava satisfeito  |
