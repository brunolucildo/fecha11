# 0018 — In-app notifications

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** em implementação (ver plano `.plans/0018-in-app-notifications-plan.md`)
- **Slug:** in-app-notifications
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-11
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p1-mvp-completion-breakdown.md`; `.specs/0006`, `0010`, `0011`, `0014`, `0017`; `.docs/BUSINESS.md` (PRD §3.14), `.docs/ARCHITECTURE.md` (contratos entre módulos)

## 1. Escopo

### Dentro do escopo

- Entidade `Notification` (usuário, tipo de evento, texto, lida/não lida, link para o recurso relacionado, data).
- Feed de notificações no front (ícone de sino + lista), com contagem de não lidas.
- Marcar notificação como lida (individualmente e "marcar todas").
- Gatilhos para os 8 eventos de `BUSINESS.md`/PRD §3.14: pedido de reserva recebido; reserva aprovada; reserva rejeitada; reserva cancelada; partida atualizada; partida cancelada; lembrete de partida próxima; vaga de lista de espera disponível (convite).
- Job agendado (Hangfire) para o lembrete de partida próxima (único evento baseado em tempo, não em ação do usuário).

### Fora do escopo

- Envio por e-mail dos mesmos eventos → `0019-email-notifications`.
- Preferência do usuário de ativar/desativar por tipo de evento ou canal — não pedido no ROADMAP, fica como melhoria futura.

## 2. Contexto

PRD lista 8 eventos que precisam gerar notificação (`BUSINESS.md` §3.14). Esta spec define o modelo de notificação e o canal in-app; `0019` reaproveita os mesmos gatilhos para o canal de e-mail.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Qualquer usuário autenticado, nos dois papéis |
| Decisão ou ação que muda | Usuário fica sabendo de eventos relevantes sem precisar checar manualmente cada partida |
| Resultado esperado | Feed de notificações confiável, cobrindo os 8 eventos |
| Métrica de sucesso | Base para reduzir o tempo entre um evento acontecer e o usuário reagir a ele |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Pedido de reserva recebido (organizador) | Must | Given uma reserva criada como pendente (`0010`, modo manual), Then o organizador recebe uma notificação |
| R2 | Reserva aprovada (participante) | Must | Given uma reserva confirmada (automática em `0010`, ou aprovada em `0011`), Then o solicitante recebe uma notificação |
| R3 | Reserva rejeitada (participante) | Must | Given uma reserva rejeitada (`0011`), Then o solicitante recebe uma notificação |
| R4 | Reserva cancelada (a outra parte) | Must | Given um participante cancelando a própria reserva confirmada, Then o organizador é notificado; given o organizador removendo um participante, Then o participante é notificado |
| R5 | Partida atualizada (participantes confirmados) | Must | Given uma edição de partida/ocorrência que afeta participantes confirmados (`0006`/`0014`), Then cada um deles recebe uma notificação |
| R6 | Partida cancelada (participantes e pendentes) | Must | Given uma partida/ocorrência cancelada (`0006`/`0014`), Then todo participante confirmado e todo solicitante pendente recebem uma notificação |
| R7 | Lembrete de partida próxima | Must | Given uma ocorrência confirmada a X horas de começar (job agendado), Then cada participante confirmado recebe uma notificação de lembrete, uma única vez por ocorrência |
| R8 | Vaga de lista de espera disponível | Must | Given um convite da lista de espera (`0017`), Then o convidado recebe uma notificação |
| R9 | Feed e contagem de não lidas | Must | Given notificações existentes de um usuário, When abrir o feed, Then vê todas, com as não lidas destacadas e a contagem visível no ícone de sino |
| R10 | Marcar como lida | Must | Given uma notificação não lida, When o usuário abre/toca nela ou usa "marcar todas como lidas", Then ela passa a lida |
| R11 | Isolamento por usuário | Must | Given o usuário A, Then ele nunca vê notificações do usuário B |

## 5. Fluxos e estados

- **Caminho feliz:** evento acontece (ex.: reserva aprovada) → notificação criada → usuário vê o sino com contador → abre o feed → toca na notificação → vai para a partida relacionada e ela vira lida.
- **Vazio:** feed sem notificações mostra estado dedicado ("nenhuma notificação ainda").
- **Carregando:** feed mostra carregando ao abrir.
- **Erro:** falha ao marcar como lida mostra erro e mantém o estado anterior (não finge que funcionou).
- **Sucesso parcial:** não se aplica — cada notificação é um evento atômico.
- **Cancelamento/retry:** não se aplica.

## 6. Acceptance Criteria

- [ ] Given cada um dos 8 eventos (R1–R8), When ele ocorre, Then a notificação correta é criada para o destinatário certo.
- [ ] Given notificações não lidas, Then a contagem no sino bate com a quantidade real.
- [ ] Given uma notificação tocada, Then ela vira lida e leva ao recurso relacionado.
- [ ] Given o usuário A, Then uma chamada ao feed nunca retorna notificação do usuário B.
- [ ] Given uma ocorrência confirmada a X horas de começar, When o job de lembrete roda, Then cada participante confirmado recebe exatamente uma notificação de lembrete (não duplicada em execuções seguintes do job).

## 7. O que fazer

1. Migration: `Notification` (usuário destinatário, tipo, texto, lida/não lida, link, criado em).
2. Contrato público do módulo `Notifications` (`INotificationPublisher` ou equivalente, `ARCHITECTURE.md` ADR 0003) para que `Matches`/`Reservations` disparem eventos sem acoplar diretamente ao módulo de notificações.
3. Conectar os gatilhos nos pontos certos de `0006`, `0010`, `0011`, `0014`, `0017` (via o contrato acima, sem alterar a lógica de negócio dessas specs).
4. Job Hangfire agendado para o lembrete de partida (R7), com controle para não duplicar o envio.
5. Endpoint `GET /api/v1/me/notifications` e `POST /api/v1/me/notifications/{id}/read` (+ "marcar todas").
6. Componente de sino + feed no front.

## 8. O que não fazer

- Não implementar envio por e-mail (isso é `0019`).
- Não implementar preferência de usuário por canal/tipo de evento.
- Não deixar o lembrete de partida disparar mais de uma vez para a mesma ocorrência.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Depende de `0006`, `0010`, `0011`, `0014`, `0017` já existirem (é a spec com mais dependências do épico) | Ordem do mapa já garante isso — é a penúltima spec do P1 |
| Risco | Job de lembrete rodando mais de uma vez pode notificar o mesmo usuário várias vezes para a mesma partida | Marcar no banco que o lembrete de uma ocorrência já foi disparado, antes de notificar (idempotência do job) |
| Risco | Acoplar `Matches`/`Reservations` diretamente ao módulo `Notifications` violaria a regra de dependência de `ARCHITECTURE.md`/ADR 0003 | Usar o contrato público (evento de domínio), não uma referência direta às classes internas de `Notifications` |
| Risco | Este contrato de eventos será reaproveitado por `0020-push-notifications` (3º canal) e ganhará um evento adicional de `0023-achievement-badges` (épico `p2-future`) | Desenhar o contrato de evento de forma extensível (tipo de evento + payload genérico), não um enum fechado que exija migration para adicionar um evento novo |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração para cada um dos 8 eventos, verificando que a notificação certa é criada para o destinatário certo; teste específico de não duplicação do lembrete.
- **Evidência esperada:** suíte de testes passando; feed real mostrando notificações gerada pelos fluxos de reserva/partida em ambiente de dev.
- **Comportamento observável:** aprovar uma reserva gera notificação visível no sino do solicitante, em tempo real ou no próximo carregamento da tela.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Antecedência do lembrete de partida (premissa: 3 horas antes) | Baixo | Não | Bruno |
| Notificação em tempo real (ex.: websocket/polling) ou só ao recarregar a tela (premissa: polling simples ou recarregar ao focar a aba, sem websocket nesta spec) | Médio — afeta a percepção de "instantâneo", não a corretude | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Sexta spec do épico `p1-mvp-completion` |
| 2026-12-05 | Auditada via `refine-spec`: corrigida a tabela de dependências do mapa, que não listava `0014` apesar de R5 já citá-la ("Given uma edição de partida/ocorrência que afeta participantes confirmados (0006/0014)") | Inconsistência entre o texto da spec e o mapa de dependências |
| 2026-12-05 | Adicionada nota cruzada de que `0020` e `0023` (épico `p2-future`) estendem o contrato de eventos | Rastreabilidade entre épicos, descoberta ao planejar o P2 |
| 2026-12-11 | **P-1 (desvio da letra da spec §1/§7.1):** o banco guarda só ids e dados não pessoais no payload (sem nome, sem `matchName`); o **texto e o link são renderizados na leitura**, não gravados como colunas da entidade | Evitar congelar PII de terceiros (LGPD/anonimização); texto evolui sem migration; registrado no ADR 0019 |
| 2026-12-11 | Premissas P-2..P-10 registradas no plano `.plans/0018-in-app-notifications-plan.md` e no ADR 0019 `proposto`: P-2 cancelar reserva `Pending` não notifica; P-3 R5 só para `description`/`additionalInstructions` (`UpdateOccurrence` nunca; capacidade não notifica); P-4 cancelamento notifica `Confirmed` + `Pending`, não `Waitlisted`; P-5 falha do insert reverte a operação; P-6 lembrete a cada 10 min, janela de 3 h configurável, inclui o organizador; P-7 sem preferências nem expurgo (retenção A DEFINIR); P-8 sino sem header global; P-9 série gera 1 notificação por usuário por operação; P-10 cancelar jogo já realizado não notifica | Implementação em andamento |
| 2026-12-11 | Risco registrado: o Render free hiberna (ADR 0005) e, dormindo, o job recorrente do lembrete não roda; opções (aceitar agora, ping externo a cada 10 min, instância paga), recomendação aceitar agora; pergunta não bloqueante para Bruno | Descoberto ao desenhar o job recorrente |
