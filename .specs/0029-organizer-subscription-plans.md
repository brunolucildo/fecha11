# 0029 — Organizer subscription plans

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.
> ⚠ Introduz, pela primeira vez, um **limite de partidas simultâneas** para quem não assina — ver seção 11.

- **Status:** concluída (PR #40 mesclado em 2026-12-13; checkout real do gateway fica para a spec do adaptador Stripe)
- **Slug:** organizer-subscription-plans
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p2-future-breakdown.md`; `.specs/0006-match-creation.md`, `.specs/0008-location-discovery-filters.md`, `.specs/0013-match-recurrence-creation.md` (define o que é "1 partida" para o limite de R1); `.docs/ARCHITECTURE.md`, `.docs/SECURITY.md`

## 1. Escopo

### Dentro do escopo

- Assinatura paga do organizador, com cobrança recorrente mensal (Stripe Billing, ou gateway equivalente — só para a taxa da assinatura, não para pagamento de partida).
- Benefício 1: **partidas simultâneas ilimitadas** (contas sem assinatura passam a ter um limite, introduzido por esta spec — ver R1).
- Benefício 2: **destaque na busca/descoberta** (`0008`) — partidas de organizador assinante aparecem priorizadas no resultado, de forma transparente (marcadas como patrocinadas/destacadas, não escondidas como resultado orgânico disfarçado).
- Cancelar assinatura (volta ao limite padrão, mas partidas já criadas acima do limite continuam existindo — não são excluídas retroativamente).
- Falha de cobrança (cartão recusado) — degrada para o plano gratuito após o período de carência do gateway, sem excluir dados.

### Fora do escopo

- Processamento de pagamento de partida (`0028` já resolve isso como controle manual, separado desta cobrança).
- Múltiplos níveis de assinatura (ex.: "básico"/"pro") — um único plano pago nesta spec.
- Reembolso proporcional ao cancelar no meio do período — segue a política padrão do gateway escolhido, não uma regra própria do Fecha11.

## 2. Contexto

"Assinaturas de organizador" no `ROADMAP.md` (P2). Confirmado por Bruno: dá partidas ilimitadas e destaque na busca. Isso exige, pela primeira vez, um limite para quem **não** assina — hoje (`0006`) não existe nenhum limite de quantas partidas um organizador pode ter simultaneamente.

## 3. Necessidade de negócio

| Item                     | Descrição                                                                              |
| ------------------------ | -------------------------------------------------------------------------------------- |
| Usuário/papel afetado    | Organizador                                                                            |
| Decisão ou ação que muda | Organizador frequente paga para remover o limite e ganhar visibilidade                 |
| Resultado esperado       | Cobrança recorrente funcionando; benefícios aplicados enquanto a assinatura está ativa |
| Métrica de sucesso       | Nº de assinantes ativos; receita recorrente                                            |

## 4. Requisitos

| ID  | Requisito                                                         | Prioridade | Critério de aceite                                                                                                                                                                                                                                                                                                                                                                                                        |
| --- | ----------------------------------------------------------------- | ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| R1  | Limite para não assinante, por série/partida (não por ocorrência) | Must       | Given um organizador sem assinatura ativa com 3 **partidas** (`Match`) ativas (com ao menos uma ocorrência futura não cancelada), When tentar criar a 4ª, Then é recusado com uma mensagem oferecendo a assinatura. **Uma série recorrente inteira (`0013`) conta como 1 partida para este limite, não como N ocorrências** — do contrário, criar uma única série semanal de 8 ocorrências já estouraria o limite sozinha |
| R2  | Assinante sem limite                                              | Must       | Given um organizador com assinatura ativa, Then ele pode criar partidas sem o limite de R1                                                                                                                                                                                                                                                                                                                                |
| R3  | Assinar                                                           | Must       | Given um organizador elegível, When ele assina (fluxo de cobrança do gateway), Then a assinatura fica ativa e os benefícios se aplicam imediatamente                                                                                                                                                                                                                                                                      |
| R4  | Destaque na busca                                                 | Must       | Given partidas de um organizador assinante, When elas aparecem em `0008`, Then são priorizadas na ordenação, com uma indicação visual de que são destacadas                                                                                                                                                                                                                                                               |
| R5  | Cancelar assinatura                                               | Must       | Given uma assinatura ativa, When o organizador cancela, Then ela permanece ativa até o fim do período já pago, depois volta ao plano gratuito (limite de R1 volta a valer para criações futuras; partidas já existentes acima do limite não são afetadas)                                                                                                                                                                 |
| R6  | Falha de cobrança                                                 | Must       | Given uma tentativa de cobrança recusada, When o gateway esgota as tentativas de retry dele, Then a assinatura é marcada como inativa e o organizador é avisado, sem exclusão de dados                                                                                                                                                                                                                                    |
| R7  | Transparência do destaque                                         | Must       | Given um resultado de busca com partida destacada, Then há uma indicação visual de que ela está destacada (não é um resultado orgânico disfarçado)                                                                                                                                                                                                                                                                        |

## 5. Fluxos e estados

- **Caminho feliz:** organizador no limite tenta criar mais uma partida → vê a oferta de assinatura → assina → limite removido, partidas futuras aparecem com destaque.
- **Vazio:** não se aplica.
- **Carregando:** fluxo de cobrança mostra carregando durante o checkout do gateway.
- **Erro:** cartão recusado no checkout, limite atingido sem assinar — mensagens específicas, cada uma oferecendo o caminho certo (tentar outro cartão / assinar).
- **Sucesso parcial:** não se aplica — assinatura é ativada ou não, pelo próprio gateway.
- **Cancelamento/retry:** cancelar a assinatura (R5) é a ação de "desfazer".

## 6. Acceptance Criteria

- [ ] Given um organizador sem assinatura com 3 partidas ativas, When tentar criar a 4ª, Then é recusado com a oferta de assinatura.
- [ ] Given um organizador sem assinatura com 0 partidas, When ele cria uma série recorrente de 8 ocorrências (`0013`), Then isso conta como 1 partida para o limite, não como 8.
- [ ] Given um organizador assinante, Then ele cria a 4ª partida (e mais) sem bloqueio.
- [ ] Given partidas de um assinante na busca, Then aparecem priorizadas e marcadas como destacadas.
- [ ] Given uma assinatura cancelada, Then ela continua ativa até o fim do período pago, depois o limite volta a valer.
- [ ] Given uma cobrança recusada após as tentativas do gateway, Then a assinatura vira inativa sem apagar nenhum dado do organizador.

## 7. O que fazer

1. Integração com Stripe Billing (ou gateway equivalente) só para a cobrança recorrente da assinatura.
2. Migration: `OrganizerSubscription` (usuário, status, período atual, id da assinatura no gateway).
3. Validação do limite de R1 no endpoint de criação de partida (`0006`), consultando o status da assinatura.
4. Extensão do algoritmo de ordenação de `0008` para priorizar partidas de assinantes, com a marcação visual de R7.
5. Webhook do gateway para refletir pagamento confirmado/recusado/cancelamento no `OrganizerSubscription`.
6. UI: tela de assinatura (assinar/cancelar/status), aviso de limite atingido na criação de partida.

## 8. O que não fazer

- Não processar pagamento de partida nesta spec (isso é `0028`, controle manual, sem gateway).
- Não implementar múltiplos planos.
- Não excluir partidas existentes ao cancelar a assinatura, mesmo que acima do limite gratuito.
- Não esconder que um resultado de busca está destacado por assinatura (transparência, R7).

## 9. Riscos e dependências

| Tipo        | Descrição                                                                                                                                                       | Mitigação                                                                                                       |
| ----------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------- |
| Dependência | Depende de `0006` (criação de partida, para aplicar o limite) e `0008` (busca, para o destaque)                                                                 | Ordem do mapa já garante isso                                                                                   |
| Risco       | Introduzir um limite retroativo poderia travar organizadores que já têm mais de 3 partidas ativas hoje                                                          | O limite só se aplica a **novas criações**; partidas já existentes acima do limite continuam ativas normalmente |
| Dependência | O limite de R1 precisa entender séries recorrentes (`0013`) como 1 unidade, não N ocorrências — sem isso, o limite seria inutilizável para quem usa recorrência | Contar por `Match` (série), não por `MatchOccurrence`, ao avaliar o limite                                      |
| Risco       | Depender de webhook de gateway externo para o estado da assinatura                                                                                              | Reconciliar periodicamente (job) o status local com o status real do gateway, não confiar só no webhook chegar  |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo o limite (com/sem assinatura), o destaque na busca, cancelamento e falha de cobrança (com fake do gateway).
- **Evidência esperada:** suíte de testes passando; assinatura real funcionando via checkout de teste do gateway (modo sandbox).
- **Comportamento observável:** organizador no limite vê a oferta de assinatura; depois de assinar, cria mais partidas sem bloqueio.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                                                                                | Impacto                                                                  | Bloqueante?                                                                                      | Quem decide |
| ---------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------ | ------------------------------------------------------------------------------------------------ | ----------- |
| **Limite de 3 partidas simultâneas para não assinante — número proposto nesta quebra, não confirmado por Bruno** | Médio — afeta todo organizador gratuito existente de `0006` em diante    | Não, mas marcado com destaque — Bruno deve confirmar ou ajustar o número antes de `implement-me` | Bruno       |
| Valor e periodicidade da assinatura (premissa: mensal, valor A DEFINIR)                                          | Alto para o negócio, baixo para a arquitetura (é só um valor no gateway) | Não                                                                                              | Bruno       |
| Gateway de cobrança (premissa: Stripe Billing)                                                                   | Médio                                                                    | Não                                                                                              | Bruno       |

## 12. Refinamento

| Data       | O que mudou                                                                                                                                                                                                                                                                                                                                                                                                                       | Motivo                                                                                                                                                                      |
| ---------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote)                                                                                                                                                                                                                                                                                                                                                                                     | Décima e última spec do épico `p2-future`                                                                                                                                   |
| 2026-12-13 | Decisões de Bruno: gateway por porta + fake (adaptador Stripe em spec seguinte); limite 3 confirmado; preço configurável; destaque = assinante primeiro dentro da ordenação, com selo; **assinatura desligada em produção até haver meio real de pagar** (R1–R7 só valem com provedor ligado; evidência de checkout sandbox real adiada); série de assinante destaca todas as ocorrências; reativar antes do fim do período → 409 | Quiz da execução (`implement-me`), ver `.plans/0029-organizer-subscription-plans-plan.md`                                                                                   |
| 2026-12-05 | R1 reescrito para contar por partida/série (`Match`), não por ocorrência (`MatchOccurrence`); adicionada dependência explícita de `0013`                                                                                                                                                                                                                                                                                          | Gap crítico: sem essa distinção, uma única série recorrente de `0013` estouraria o limite sozinha, tornando a assinatura quase obrigatória para qualquer uso de recorrência |
