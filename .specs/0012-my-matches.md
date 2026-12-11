# 0012 — My Matches

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída — mesclada na `main` (PR #20)
- **Slug:** my-matches
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-10
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p0-core-mvp-breakdown.md`; `.specs/0006-match-creation.md`, `.specs/0010-reservation-request-auto-approval-capacity.md`, `.specs/0011-reservation-manual-review-cancellation.md`; `.docs/BUSINESS.md` (§3.13)

## 1. Escopo

### Dentro do escopo

- **Minhas Participações:** partidas confirmadas futuras, pedidos pendentes, participações passadas (histórico), participações canceladas.
- **Minhas Partidas Organizadas:** partidas criadas pelo usuário, com contagem de pedidos pendentes, lista de participantes confirmados, partidas passadas, partidas canceladas.
- Navegação para a tela de gestão de pendentes (`0011`) a partir de "Minhas Organizadas".
- Navegação para os detalhes da partida (`0009`) a partir de qualquer item das duas listas.

### Fora do escopo

- As próprias ações de aprovar/rejeitar/cancelar/remover — já implementadas em `0010`/`0011`; esta spec só lista e navega.
- Notificações — P1.

## 2. Contexto

PRD exige uma seção dedicada para o usuário acompanhar tanto o que ele participa quanto o que organiza (`BUSINESS.md` §3.13). Esta é a última spec da Fase 2: reúne, numa tela, tudo que as specs `0006`, `0010` e `0011` já tornam possível.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Usuário autenticado, nos dois papéis (participante e organizador) |
| Decisão ou ação que muda | Usuário consegue acompanhar o próprio histórico e gerenciar o que organiza, num só lugar |
| Resultado esperado | Duas listas (participações e organizadas), cada uma com as subdivisões do PRD |
| Métrica de sucesso | Facilita o acompanhamento, o que sustenta a métrica de partidas que fecham o time |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Minhas participações confirmadas (futuras) | Must | Given reservas confirmadas do usuário com ocorrência futura, When abrir "Minhas Participações", Then elas aparecem, ordenadas por data |
| R2 | Meus pedidos pendentes | Must | Given reservas pendentes do usuário, Then aparecem numa subseção própria, distinguíveis das confirmadas |
| R3 | Meu histórico de participações passadas | Must | Given reservas confirmadas com ocorrência já no passado, Then aparecem no histórico |
| R4 | Minhas participações canceladas | Must | Given reservas canceladas/rejeitadas/removidas do usuário, Then aparecem numa subseção própria (não misturadas com as ativas) |
| R5 | Minhas partidas organizadas (ativas) | Must | Given partidas criadas pelo usuário com ocorrência futura e não cancelada, Then aparecem em "Minhas Organizadas", com a contagem de pedidos pendentes e de confirmados visível no card |
| R6 | Minhas partidas organizadas (passadas/canceladas) | Must | Given partidas organizadas cuja ocorrência já passou, ou que foram canceladas, Then aparecem numa subseção própria |
| R7 | Navegação para gestão de pendentes | Must | Given uma partida organizada com pedidos pendentes, When tocar nela, Then leva à tela de `0011` para revisar os pedidos |
| R8 | Isolamento por usuário | Must | Given o usuário A, Then ele nunca vê as participações ou partidas organizadas de outro usuário nestas telas |

## 5. Fluxos e estados

- **Caminho feliz:** usuário abre "Minhas Partidas" → alterna entre "Participações" e "Organizadas" → navega para detalhes ou gestão de pendentes.
- **Vazio:** cada subseção (confirmadas, pendentes, histórico, canceladas, organizadas ativas, organizadas passadas) tem seu próprio estado vazio dedicado — "você ainda não participou de nenhuma partida", etc.
- **Carregando:** skeleton ao carregar cada lista.
- **Erro:** falha de rede mostra erro com opção de tentar de novo.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** botão de tentar de novo no estado de erro.

## 6. Acceptance Criteria

- [ ] Given reservas em todos os estados possíveis para um usuário, When abrir "Minhas Participações", Then cada uma aparece na subseção certa (confirmada futura, pendente, histórico, cancelada).
- [ ] Given partidas organizadas em estados variados, When abrir "Minhas Organizadas", Then cada uma aparece na subseção certa, com a contagem de pendentes/confirmados visível.
- [ ] Given uma partida organizada com pedidos pendentes, When tocar nela, Then leva à tela de revisão de pedidos.
- [ ] Given o usuário B, Then ele nunca vê dados de participação/organização do usuário A.
- [ ] Given nenhuma partida em uma subseção, Then aparece o estado vazio correspondente, não uma lista quebrada.

## 7. O que fazer

1. Endpoints `GET /api/v1/me/reservations` (com filtro por estado/tempo) e `GET /api/v1/me/matches` (partidas organizadas, com contagem de pendentes/confirmados agregada).
2. Tela "Minhas Partidas" no front, com as duas abas (Participações / Organizadas) e as subseções de cada uma, seguindo `DESIGN.md`/`DESIGN_SYSTEM.md`.
3. Navegação da lista para os detalhes (`0009`) e para a gestão de pendentes (`0011`).

## 8. O que não fazer

- Não implementar nenhuma ação nova de reserva aqui — só leitura e navegação.
- Não misturar dados de participação/organização entre usuários diferentes.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Depende de `0006` (partidas existirem), `0010` e `0011` (reservas em todos os estados existirem) | Última spec do mapa — ordem de dependência já é a mais alta de todas |
| Risco | Consulta agregando contagens (pendentes/confirmados) por partida pode ficar cara sem os índices certos | Escala pequena no MVP (premissa de `ARCHITECTURE.md`); revisitar se necessário com tráfego real |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo cada subseção das duas listas, a navegação para `0009`/`0011`, e o isolamento entre usuários.
- **Evidência esperada:** suíte de testes passando; tela funcionando de ponta a ponta com dados reais criados pelas specs anteriores.
- **Comportamento observável:** criar uma reserva/partida nova e vê-la aparecer na subseção certa desta tela.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Paginação do histórico de participações passadas (premissa: mesmo padrão de paginação de `0007`) | Baixo | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Décima segunda e última spec do épico `p0-core-mvp` |
| 2026-12-05 | Auditada via `refine-spec`; sem achados que exigissem mudança (a reserva automática do organizador, de `0010` R12, já é coberta por R1 sem necessidade de exceção) | Checklist já estava satisfeito |
| 2026-12-07 | Decisões da implementação registradas (plano `.plans/0012-my-matches-plan.md`, ADR 0015 `proposto`): unidade = ocorrência; classificação das reservas em ordem de prioridade (o status da reserva vence); premissas vetáveis **P-A** (reserva ativa de partida/ocorrência cancelada em `cancelled`/`MatchCancelled`), **P-B** (`Pending` passada em `cancelled`/`Expired`), **P-C** (`Confirmed` passada de partida cancelada em `cancelled`, não em `history`), **P-F** (só a reserva terminal mais recente por ocorrência, nenhuma se há reserva ativa); `Waitlisted` ignorada | A spec não cobre essas combinações; só decidem em que seção o item aparece; Advisor I1/I2/I3 |
| 2026-12-07 | Paginação `page`/`pageSize` (padrão 20, máx. 50, `hasNextPage`, sem `totalCount`) nas duas listas; `/me/reservations` pagina em memória sobre as reservas do usuário (teto de 1.000, mais recentes) e `/me/matches` no SQL; sem migration nem índice novo (scan sequencial aceito no MVP); `pendingCount` só em `active`; `section` em PascalCase exato, inválida `400` | Padrão do projeto (ADR 0011); a classificação depende de dados de Matches (fronteira de módulos, contratos `IOccurrenceSummaryLookup` e `IOccurrencePendingCountLookup`); Advisor I4/I6/N1 |
| 2026-12-07 | **N8 (vetável):** a "lista de participantes confirmados" por partida do escopo fica como contagem (`confirmedCount`) no card; a lista nominal já existe no painel do organizador da 0011, para onde o card navega (`#pedidos` abre a aba de pendentes) | Evita duplicar a lista e expor nomes numa listagem; Advisor N8 |
| 2026-12-11 | Nota: a spec 0017 (ADR 0018) passou a produzir `Waitlisted`; a espera ativa segue fora de `/me/reservations`, e quem sai da fila aparece em Canceladas com `reason: Cancelled` | Consistência com a lista de espera |
| 2026-12-10 | Nota: a spec 0013 (ADR 0016, P-6) alterou o comportamento do item 10 do ADR 0015: `/me/reservations` deixou de listar as reservas do organizador nas próprias ocorrências e `isOrganizer` passou a ser sempre `false` (o selo "Você organiza" das participações não aparece mais). Histórico abaixo preservado. | Evita lista cheia numa série recorrente |
| 2026-12-10 | Implementação concluída (código e testes; ADR 0015 `proposto`). Desvio de configuração: E2E em porta configurável (`E2E_WEB_PORT`) e CORS de desenvolvimento por `FRONTEND_URL` em `src/Api/Program.cs`, sem mudar o comportamento padrão. Recorrência (0013) deve decidir entre agrupar por série ou ocultar as reservas do organizador | A porta 3000 estava ocupada por processo alheio (I10); registrado no ADR 0015 |
