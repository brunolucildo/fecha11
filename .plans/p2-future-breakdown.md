# Breakdown — P2 Future

- **Épico:** p2-future
- **Data:** 2026-12-05
- **Status:** specs criadas
- **Prompt original:** "P2 agora" — escopo listado em `.docs/ROADMAP.md`: reviews e reputação, notificações push, chat, pagamentos, grupos, estatísticas de jogador, gamificação, assinaturas de organizador.

## 1. Objetivo

Completar o roadmap do Fecha11 com os recursos de retenção/monetização/engajamento de longo prazo, sobre a base de produto já entregue por `p0-core-mvp` e `p1-mvp-completion`.

## 2. Decisões compartilhadas

Herdadas dos épicos anteriores (stack, organização por módulo, convenções, testes, design). Específicas deste épico, **todas confirmadas por Bruno em 2026-12-05** antes do corte:

| Decisão                               | Valor                                                                                                                                                                                       | Origem                                                            |
| ------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------- |
| Pagamentos                            | Controle manual "pago/pendente" marcado pelo organizador — **sem** gateway de pagamento, sem o Fecha11 processar ou reter dinheiro de participante/partida                                  | Confirmado por Bruno                                              |
| Assinatura de organizador             | Dá (a) partidas simultâneas ilimitadas e (b) destaque na busca/descoberta. Precisa de cobrança recorrente **só da taxa da assinatura em si** (não das partidas)                             | Confirmado por Bruno                                              |
| Limite de partidas para não assinante | **Premissa, não confirmada por Bruno:** 3 partidas simultâneas ativas (futuras, não canceladas) por organizador sem assinatura — hoje não existe nenhum limite em `0006`                    | Proposta desta quebra — primeira vez que esse limite é necessário |
| Grupos                                | "Turma fixa de amigos": conjunto de usuários mutuamente associados, sem hierarquia formal nem CNPJ                                                                                          | Confirmado por Bruno                                              |
| Chat                                  | Dois domínios: chat por partida (organizador + confirmados) **e** mensagem direta entre dois usuários                                                                                       | Confirmado por Bruno                                              |
| Reviews                               | Sem definição no PRD — escopo proposto: participante avalia a partida/organizador (nota + comentário opcional) após ela ocorrer; **não** há avaliação entre jogadores (evita abuso/assédio) | Premissa desta quebra, não confirmada por Bruno                   |
| Estatísticas de jogador               | Sem definição no PRD — escopo proposto: derivadas do histórico de reservas confirmadas do próprio usuário (partidas jogadas, por categoria/nível, partidas organizadas)                     | Premissa desta quebra, não confirmada por Bruno                   |
| Gamificação                           | Sem definição no PRD — escopo proposto: emblemas (badges) simples, desbloqueados por marcos das estatísticas acima                                                                          | Premissa desta quebra, não confirmada por Bruno                   |
| Notificações push                     | Terceiro canal do mesmo contrato de eventos de `0018` (Web Push/FCM), sem evento novo                                                                                                       | Extensão natural de `0018`/`0019`                                 |

## 3. Specs (ordem de implementação)

| Ordem | Spec                                   | Capacidade                                                                       | Depende de       | Paralelo com          | Tamanho | Status                         |
| ----- | -------------------------------------- | -------------------------------------------------------------------------------- | ---------------- | --------------------- | ------- | ------------------------------ |
| 0020  | `0020-push-notifications`              | Canal push para os mesmos 8 eventos de `0018`                                    | 0018             | 0021–0029             | M       | concluída (mesclada na `main`) |
| 0021  | `0021-match-organizer-reviews`         | Avaliar partida/organizador após ela ocorrer                                     | 0006, 0010, 0011 | 0020, 0022–0029       | M       | concluída (mesclada na `main`) |
| 0022  | `0022-player-statistics`               | Estatísticas derivadas do histórico de reservas                                  | 0010, 0011, 0012 | 0020, 0021, 0024–0029 | M       | concluída (mesclada na `main`) |
| 0023  | `0023-achievement-badges`              | Emblemas desbloqueados por marcos de `0022`                                      | 0022             | 0020, 0021, 0024–0029 | P       | concluída (mesclada na `main`) |
| 0024  | `0024-friend-groups-manage`            | Criar/gerenciar turma fixa de amigos                                             | 0005             | 0020–0023, 0026–0029  | M       | concluída (mesclada na `main`) |
| 0025  | `0025-friend-groups-match-integration` | Convidar a turma ao criar partida; ver partidas da turma primeiro                | 0024, 0006, 0008 | 0020–0023, 0026–0029  | M       | concluída (mesclada na `main`) |
| 0026  | `0026-match-group-chat`                | Chat por partida (organizador + confirmados)                                     | 0006, 0010, 0011 | 0020–0025, 0027–0029  | G       | concluída (mesclada na `main`) |
| 0027  | `0027-direct-messages`                 | Mensagem direta entre dois usuários                                              | 0003, 0005       | 0020–0026, 0028, 0029 | G       | concluída (mesclada na `main`) |
| 0028  | `0028-match-payment-tracking`          | Organizador marca participante como pago/pendente                                | 0006, 0011       | 0020–0027, 0029       | P       | concluída (mesclada na `main`) |
| 0029  | `0029-organizer-subscription-plans`    | Assinatura: partidas ilimitadas + destaque na busca, cobrança recorrente da taxa | 0006, 0008, 0013 | 0020–0028             | G       | concluída (mesclada na `main`) |

## 4. Dependências

```mermaid
graph TD
  S0018 --> S0020
  S0006 --> S0021
  S0010 --> S0021
  S0011 --> S0021
  S0010 --> S0022
  S0011 --> S0022
  S0012 --> S0022
  S0022 --> S0023
  S0005 --> S0024
  S0024 --> S0025
  S0006 --> S0025
  S0008 --> S0025
  S0006 --> S0026
  S0010 --> S0026
  S0011 --> S0026
  S0003 --> S0027
  S0005 --> S0027
  S0006 --> S0028
  S0011 --> S0028
  S0006 --> S0029
  S0008 --> S0029
  S0013 --> S0029
```

## 5. Rastreabilidade do prompt

| Item do ROADMAP (P2)       | Spec                               |
| -------------------------- | ---------------------------------- |
| Reviews e reputação        | 0021                               |
| Notificações push          | 0020                               |
| Chat                       | 0026 (por partida) + 0027 (direta) |
| Pagamentos                 | 0028                               |
| Grupos                     | 0024 + 0025                        |
| Estatísticas de jogador    | 0022                               |
| Gamificação                | 0023                               |
| Assinaturas de organizador | 0029                               |

## 6. Backlog (candidatas não criadas)

| Candidata                                                 | Por que ficou de fora                                                                                                                 | Quem decide                      |
| --------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------- |
| Processamento real de pagamento (gateway, split, estorno) | Bruno confirmou controle manual para esta versão do P2                                                                                | Bruno, se decidir evoluir depois |
| Moderação de chat/denúncia de mensagem                    | Não pedido explicitamente; `UserReport`/administração já existem em `DATA.md` para denúncia de usuário/partida, reaproveitável depois | Bruno                            |
| Avaliação entre jogadores (peer review)                   | Risco de abuso/assédio sem moderação; escopo de `0021` restrito a partida/organizador                                                 | Bruno                            |

## 7. Perguntas abertas

| Pergunta                                                                                       | Impacto                                             | Bloqueante?                                                               | Quem decide |
| ---------------------------------------------------------------------------------------------- | --------------------------------------------------- | ------------------------------------------------------------------------- | ----------- |
| Limite exato de partidas simultâneas para não assinante (premissa: 3)                          | Médio — número de negócio, fácil de ajustar depois  | Não                                                                       | Bruno       |
| Escopo de reviews/estatísticas/gamificação (propostos nesta quebra, não confirmados por Bruno) | Médio — são premissas de produto, não decisões dele | Não, mas marcado explicitamente em cada spec como "proposta, a confirmar" | Bruno       |
| Provedor de cobrança recorrente da assinatura (premissa: Stripe Billing)                       | Médio                                               | Não                                                                       | Bruno       |
