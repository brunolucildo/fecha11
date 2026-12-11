# 0017 — Match waitlist

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** em implementação (ver plano `.plans/0017-match-waitlist-plan.md`)
- **Slug:** match-waitlist
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-11
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p1-mvp-completion-breakdown.md`; `.specs/0010-reservation-request-auto-approval-capacity.md`, `.specs/0011-reservation-manual-review-cancellation.md`; `.docs/BUSINESS.md` (PRD §3.9)

## 1. Escopo

### Dentro do escopo

- Entrar na lista de espera quando a ocorrência está lotada (em vez de só ser recusado, como em `0010` R6).
- Organizador vê a lista de espera de uma ocorrência (ordem de chegada).
- Organizador convida manualmente um usuário da lista de espera quando uma vaga se abre (a ação confirma a reserva dele diretamente, respeitando a mesma trava de capacidade de `0010`).
- Sair da lista de espera por iniciativa do próprio usuário.

### Fora do escopo

- **Promoção automática** da lista de espera quando uma vaga abre — o próprio PRD (§3.9) adia isso para "uma iteração futura"; nesta spec, a vaga liberada fica disponível para qualquer solicitação nova (`0010`) ou para o organizador convidar alguém da espera manualmente — o que acontecer primeiro.
- Notificar o usuário da lista de espera quando uma vaga abre — depende de `0018`/`0019` (notificações), ainda não implementadas; nesta spec, o usuário só descobre ao checar a tela.

## 2. Contexto

"Quando uma partida atinge a capacidade, usuários podem entrar numa lista de espera. O organizador pode gerenciar a lista e convidar usuários quando uma vaga se abre. Promoção automática pode ser implementada numa iteração futura" (PRD §3.9, `BUSINESS.md`). Esta spec estende `0010`/`0011` para o caminho "cheio", que hoje só recusa (`0010` R6).

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Usuário que quer jogar numa partida cheia; organizador gerenciando quem entra quando libera vaga |
| Decisão ou ação que muda | Usuário não perde a chance de todo ao encontrar uma partida lotada |
| Resultado esperado | Fila ordenada, gerenciável pelo organizador |
| Métrica de sucesso | % de vagas liberadas que são preenchidas via lista de espera |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Entrar na lista de espera quando lotada | Must | Given uma ocorrência sem vaga disponível (automática ou manual já no limite), When o usuário solicita, Then em vez de ser só recusado (como em `0010` R6), ele pode escolher entrar na lista de espera; a reserva é criada com estado "em espera", sem consumir vaga |
| R2 | Ordem da lista de espera | Must | Given múltiplos usuários em espera na mesma ocorrência, Then a ordem é a de quando entraram (FIFO) |
| R3 | Organizador vê a lista de espera | Must | Given uma ocorrência com usuários em espera, When o organizador abre a gestão da ocorrência, Then vê a lista, na ordem certa |
| R4 | Convidar da lista de espera | Must | Given uma vaga disponível e ao menos um usuário em espera, When o organizador convida um deles (não necessariamente o primeiro — é escolha do organizador), Then a reserva dele vira confirmada e consome a vaga, com a mesma trava de capacidade de `0010`/`0011` |
| R5 | Convite sem vaga disponível | Must | Given nenhuma vaga disponível no momento do convite, When o organizador tenta convidar, Then é recusado, sem exceder a capacidade |
| R6 | Sair da lista de espera | Must | Given um usuário na lista de espera, When ele sai por iniciativa própria, Then a reserva vira cancelada e ele sai da fila |
| R7 | Não reservar a mesma ocorrência duas vezes (estendendo `0010` R4) | Must | Given um usuário já na lista de espera (ou já pendente/confirmado), When tentar entrar na espera ou solicitar de novo, Then é recusado |

## 5. Fluxos e estados

- **Caminho feliz:** ocorrência lotada → usuário entra na lista de espera → mais tarde, alguém cancela → organizador convida alguém da espera → convidado vira confirmado.
- **Vazio:** lista de espera vazia mostra estado dedicado para o organizador ("ninguém na espera ainda").
- **Carregando:** ação de convidar mostra carregando.
- **Erro:** convite sem vaga disponível, usuário já na espera tentando entrar de novo — mensagens específicas.
- **Sucesso parcial:** não se aplica — cada ação (entrar, convidar, sair) é atômica.
- **Cancelamento/retry:** usuário pode sair da espera a qualquer momento (R6).

## 6. Acceptance Criteria

- [ ] Given uma ocorrência lotada, When um usuário solicita, Then consegue entrar na lista de espera em vez de só ser recusado.
- [ ] Given múltiplos usuários em espera, Then a ordem reflete quando cada um entrou.
- [ ] Given uma vaga disponível e usuários em espera, When o organizador convida um deles, Then a reserva dele é confirmada e a vaga é consumida.
- [ ] Given nenhuma vaga disponível, When o organizador tenta convidar, Then é recusado.
- [ ] Given um usuário na espera, When ele sai, Then deixa de aparecer na fila do organizador.

## 7. O que fazer

1. Usar o estado `EmEspera` de `MatchReservation` (já modelado em `DATA.md`/`0010`, só não exercitado até aqui).
2. Endpoint para entrar na lista de espera (extensão do endpoint de solicitação de `0010`, quando a ocorrência está cheia).
3. Endpoint `GET` da lista de espera de uma ocorrência (visão do organizador).
4. Endpoint de convite (`POST .../waitlist/{reservationId}/invite`), reaproveitando a trava de capacidade de `0010`/`0011`.
5. Endpoint de saída da lista de espera (ação do próprio usuário).
6. UI: botão "entrar na lista de espera" na tela de detalhes quando lotada; tela de gestão da lista de espera para o organizador.

## 8. O que não fazer

- Não implementar promoção automática da lista de espera.
- Não implementar notificação de vaga disponível (isso é `0018`/`0019`, conectado depois).
- Não permitir que o organizador convide além da capacidade disponível.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Depende de `0010` (estado `EmEspera` já modelado, trava de capacidade) e `0011` (fluxo de liberação de vaga) | Ordem do mapa já garante isso |
| Risco | Mesma classe de risco de concorrência de `0010`/`0011` ao convidar da espera | Reaproveitar literalmente o mesmo mecanismo transacional, não reimplementar |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo entrar na espera, ordem da fila, convite com/sem vaga, e saída da espera.
- **Evidência esperada:** suíte de testes passando; fluxo completo (lotar → entrar na espera → liberar vaga → convidar) funcionando via UI real.
- **Comportamento observável:** usuário convidado vê a partida em "Minhas Participações" como confirmada.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Limite de tamanho da lista de espera (premissa: sem limite nesta spec) | Baixo | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Quinta spec do épico `p1-mvp-completion` |
| 2026-12-05 | Auditada via `refine-spec`; sem achados que exigissem mudança (a extensão de `0010` R6 foi registrada do lado de lá) | Checklist já estava satisfeito |
| 2026-12-11 | **B1 resolvida pelo responsável:** em partida de aprovação manual lotada a **tela** mostra só "Entrar na lista de espera" (sem "Quero jogar"); a API continua aceitando `Pending` no manual lotado como na 0010 (contrato 0010 inalterado) | Evitar dois caminhos na UI sem mudar contrato já implementado |
| 2026-12-11 | Decisões 1–4 confirmadas: (1) entrada opt-in por rota própria, `occurrence-full` do automático continua; (2) quem está na fila não pode pedir vaga (R7); (3) quem sai da fila aparece em Minhas Participações > Canceladas; (4) elegibilidade exigida ao entrar e revalidada no convite | Respostas do responsável (plano, "Respostas do responsável") |
| 2026-12-11 | Premissas P-1..P-9 registradas no plano `.plans/0017-match-waitlist-plan.md` e no ADR 0018 `proposto` (sem migration; sem limite/posição da fila; sem notificação; sair permitido com a ocorrência fechada; `/me/reservations` exclui `Waitlisted` ativa) | Implementação em andamento |
