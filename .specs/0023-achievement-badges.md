# 0023 — Achievement badges

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.
> ⚠ **Escopo proposto nesta quebra, não confirmado por Bruno** — o PRD não detalha "gamificação"; veja a seção 11.

- **Status:** concluída (2026-12-12; ADR 0027 aceito)
- **Slug:** achievement-badges
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-12
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p2-future-breakdown.md`; `.specs/0022-player-statistics.md`

## 1. Escopo

### Dentro do escopo

- Catálogo fixo de emblemas (badges), cada um com um critério baseado nas estatísticas de `0022` (ex.: "5 partidas jogadas", "primeira partida organizada", "10 partidas numa sequência").
- Desbloqueio automático do emblema quando o critério é atingido.
- Exibição dos emblemas conquistados no perfil do usuário.

### Fora do escopo

- Pontuação/ranking competitivo entre usuários — não pedido, e exigiria uma definição de "pontos" que o PRD não dá; fica como candidata de backlog.
- Recompensa material ou desconto por emblema — não pedido.
- Catálogo editável por admin via UI — o catálogo nesta spec é fixo no código, não gerenciável dinamicamente.

## 2. Contexto

"Gamificação" está no `ROADMAP.md` (P2) sem nenhum detalhamento no PRD. O escopo proposto é o mais simples que ainda é reconhecível como "gamificação": emblemas de marco, sem pontuação nem competição — para não inventar um sistema de pontos que ninguém pediu.

## 3. Necessidade de negócio

| Item                     | Descrição                                                                 |
| ------------------------ | ------------------------------------------------------------------------- |
| Usuário/papel afetado    | Qualquer usuário                                                          |
| Decisão ou ação que muda | Usuário ganha reconhecimento visível por engajamento contínuo             |
| Resultado esperado       | Emblemas corretos, desbloqueados no momento certo                         |
| Métrica de sucesso       | Engajamento (retorno ao app) correlacionado com emblemas quase alcançados |

## 4. Requisitos

| ID  | Requisito                   | Prioridade | Critério de aceite                                                                                                                                    |
| --- | --------------------------- | ---------- | ----------------------------------------------------------------------------------------------------------------------------------------------------- |
| R1  | Catálogo de emblemas        | Must       | Given o catálogo fixo (ex.: "1ª partida", "5 partidas", "1ª organizada", "10 em sequência"), Then cada um tem critério e descrição definidos          |
| R2  | Desbloqueio automático      | Must       | Given uma estatística de `0022` atingindo o critério de um emblema ainda não desbloqueado, Then o emblema é concedido automaticamente                 |
| R3  | Sem desbloqueio duplicado   | Must       | Given um emblema já desbloqueado, When o critério continua sendo atingido depois (ex.: mais partidas), Then ele não é concedido de novo               |
| R4  | Exibição no perfil          | Must       | Given emblemas desbloqueados, When abrir o perfil, Then eles aparecem visualmente, com o restante do catálogo mostrado como bloqueado (não escondido) |
| R5  | Notificação de novo emblema | Should     | Given um emblema recém-desbloqueado, Then o usuário recebe uma notificação (reaproveitando `0018`, como um evento adicional)                          |

## 5. Fluxos e estados

- **Caminho feliz:** usuário joga partidas → estatísticas sobem → emblema é desbloqueado automaticamente → aparece no perfil.
- **Vazio:** usuário sem nenhum emblema mostra o catálogo todo bloqueado, não uma tela vazia.
- **Carregando:** tela de emblemas mostra carregando ao abrir.
- **Erro:** falha ao calcular não trava o resto do perfil.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** não se aplica — o desbloqueio é automático, não uma ação do usuário.

## 6. Acceptance Criteria

- [ ] Given um usuário atingindo o critério de um emblema, When a estatística é recalculada, Then o emblema é concedido.
- [ ] Given um emblema já concedido, Then ele nunca é concedido duas vezes.
- [ ] Given o perfil de um usuário, Then o catálogo completo aparece, com os não conquistados visivelmente bloqueados.

## 7. O que fazer

1. Catálogo de emblemas fixo no código (critério, nome, descrição, ícone).
2. Migration: `UserBadge` (usuário, emblema, desbloqueado em).
3. Avaliação do critério acionada quando as estatísticas de `0022` mudam (reaproveitando o mesmo gatilho/consulta, não recalculando do zero a cada acesso).
4. UI do catálogo no perfil.
5. Evento de notificação de novo emblema (extensão de `0018`).

## 8. O que não fazer

- Não implementar pontuação nem ranking.
- Não implementar catálogo editável via UI/admin.
- Não conceder o mesmo emblema duas vezes.

## 9. Riscos e dependências

| Tipo        | Descrição                                              | Mitigação                                                                                                                              |
| ----------- | ------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------- |
| Dependência | Depende de `0022` (estatísticas já calculadas)         | Ordem do mapa já garante isso                                                                                                          |
| Risco       | Avaliar todos os critérios a cada ação pode ficar caro | Avaliar só os critérios relevantes ao evento que disparou a mudança (ex.: só os de "partidas jogadas" quando uma partida é confirmada) |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo desbloqueio de cada emblema do catálogo, com um histórico de teste controlado, e o teste de não duplicação.
- **Evidência esperada:** suíte de testes passando; emblema real desbloqueado ao atingir o critério em ambiente de teste.
- **Comportamento observável:** perfil mostra o emblema certo no momento certo.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                                                                                 | Impacto                       | Bloqueante? | Quem decide |
| ----------------------------------------------------------------------------------------------------------------- | ----------------------------- | ----------- | ----------- |
| **Escopo inteiro desta spec é proposta, não confirmação de Bruno** (catálogo específico de emblemas é só exemplo) | Alto — é definição de produto | Não         | Bruno       |

## 12. Refinamento

| Data       | O que mudou                                                                                                                                                                                                                                | Motivo                                                                                                                                                                            |
| ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote)                                                                                                                                                                                              | Quarta spec do épico `p2-future`                                                                                                                                                  |
| 2026-12-12 | Decisões de Bruno na implementação: catálogo de 8 emblemas; desbloqueio avaliado ao abrir o perfil (`GET /me/badges`), sem job nem evento; emblema permanente; notificação `BadgeUnlocked` implementada; só os emblemas do próprio usuário | Quiz da execução; substitui §7.3 ("não recalculando do zero") e §9 ("só os critérios do evento"), pois as estatísticas são derivadas na leitura e não há evento ao fim da partida |
