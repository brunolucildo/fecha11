# 0022 — Player statistics

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.
> ⚠ **Escopo proposto nesta quebra, não confirmado por Bruno** — o PRD não detalha "estatísticas de jogador"; veja a seção 11.

- **Status:** concluída (plano `.plans/0022-player-statistics-plan.md`)
- **Slug:** player-statistics
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p2-future-breakdown.md`; `.specs/0010`, `0011`, `0012`; `.docs/DATA.md`

## 1. Escopo

### Dentro do escopo

- Estatísticas derivadas do histórico de reservas **confirmadas** do próprio usuário: total de partidas jogadas, por categoria esportiva, por nível de competição, partidas organizadas, sequência de partidas consecutivas (streak).
- Tela de estatísticas no perfil do próprio usuário.
- Estatísticas visíveis para outros usuários (ex.: no perfil de um organizador), limitadas aos campos não sensíveis (contagens, não a lista de partidas específicas de outro usuário).

### Fora do escopo

- Estatísticas de desempenho dentro de campo (gols, assistências) — não há dado nenhum capturado para isso, exigiria uma feature de registro de placar/desempenho que não existe no produto; fica como candidata de backlog.
- Rankings/comparação entre usuários — isso é `0023` (gamificação), não esta spec.

## 2. Contexto

"Estatísticas de jogador" está no `ROADMAP.md` (P2) sem detalhamento no PRD. O único dado realmente disponível no produto é o histórico de reservas (`0010`/`0011`/`0012`), então o escopo proposto deriva só disso — nada de estatística de desempenho em campo, que o produto não captura.

## 3. Necessidade de negócio

| Item                     | Descrição                                                                                               |
| ------------------------ | ------------------------------------------------------------------------------------------------------- |
| Usuário/papel afetado    | Qualquer usuário                                                                                        |
| Decisão ou ação que muda | Usuário vê seu próprio engajamento consolidado; outros veem um retrato básico de um organizador/jogador |
| Resultado esperado       | Números corretos, derivados só de reservas confirmadas                                                  |
| Métrica de sucesso       | Engajamento com a tela de estatísticas                                                                  |

## 4. Requisitos

| ID  | Requisito                          | Prioridade | Critério de aceite                                                                                                                                                                                                         |
| --- | ---------------------------------- | ---------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| R1  | Total de partidas jogadas          | Must       | Given reservas confirmadas do usuário com ocorrência já encerrada **e não cancelada**, Then a contagem total aparece corretamente. Uma ocorrência cancelada nunca conta como "jogada", mesmo que sua data já tenha passado |
| R2  | Partidas por categoria/nível       | Must       | Given o mesmo histórico, Then a contagem é quebrada por categoria esportiva e por nível de competição                                                                                                                      |
| R3  | Partidas organizadas               | Must       | Given partidas criadas pelo usuário com ao menos uma ocorrência encerrada **e não cancelada**, Then a contagem aparece. Uma partida cancelada antes de ocorrer nunca conta como "organizada"                               |
| R4  | Sequência de partidas consecutivas | Should     | Given o histórico do usuário, Then a maior sequência de partidas em ocorrências consecutivas (sem falha) é calculada                                                                                                       |
| R5  | Estatísticas de outro usuário      | Must       | Given o perfil de outro usuário, Then só contagens agregadas aparecem (nunca a lista específica de partidas ou dados de outros participantes)                                                                              |
| R6  | Zero histórico                     | Must       | Given um usuário sem nenhuma partida confirmada ainda, Then a tela mostra zeros/estado inicial, não erro                                                                                                                   |

## 5. Fluxos e estados

- **Caminho feliz:** usuário abre a tela de estatísticas (própria ou de outro) → vê os números corretos.
- **Vazio:** usuário sem histórico mostra zeros com um convite a participar da primeira partida.
- **Carregando:** tela mostra carregando ao calcular/buscar.
- **Erro:** falha ao calcular mostra erro com opção de tentar de novo.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** botão de tentar de novo no erro.

## 6. Acceptance Criteria

- [ ] Given um histórico de reservas confirmadas conhecido, When abrir as estatísticas, Then os números batem exatamente com o esperado (total, por categoria, por nível, organizadas).
- [ ] Given uma ocorrência cancelada com data no passado, Then ela nunca conta como "jogada" nem como "organizada".
- [ ] Given o perfil de outro usuário, Then só contagens agregadas aparecem, nunca detalhe de partida específica de terceiro.
- [ ] Given um usuário sem histórico, Then a tela mostra zeros, não erro.

## 7. O que fazer

1. Consulta (ou view materializada, decisão de implementação) agregando `MatchReservation`/`Match` confirmadas por usuário.
2. Endpoint `GET /api/v1/users/{id}/statistics`.
3. Tela de estatísticas no perfil.

## 8. O que não fazer

- Não inventar estatística de desempenho em campo (gols, assistências) sem uma fonte de dado real.
- Não expor lista de partidas específicas de outro usuário, só contagens agregadas.

## 9. Riscos e dependências

| Tipo        | Descrição                                                          | Mitigação                                                                      |
| ----------- | ------------------------------------------------------------------ | ------------------------------------------------------------------------------ |
| Dependência | Depende de `0010`/`0011`/`0012` (histórico de reservas já existir) | Ordem do mapa já garante isso                                                  |
| Risco       | Consulta agregada pode ficar cara com volume real                  | Escala pequena no MVP (premissa de `ARCHITECTURE.md`); revisitar se necessário |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo cada estatística com um histórico de teste conhecido.
- **Evidência esperada:** suíte de testes passando; números corretos para um usuário de teste com histórico real.
- **Comportamento observável:** jogar uma partida nova e ver o contador subir.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                                  | Impacto                       | Bloqueante? | Quem decide |
| ------------------------------------------------------------------ | ----------------------------- | ----------- | ----------- |
| **Escopo inteiro desta spec é proposta, não confirmação de Bruno** | Alto — é definição de produto | Não         | Bruno       |

## 12. Refinamento

| Data       | O que mudou                                                                                                                                                                                                   | Motivo                                                                                                                 |
| ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------- |
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote)                                                                                                                                                                 | Terceira spec do épico `p2-future`                                                                                     |
| 2026-12-12 | Decisões de Bruno na implementação: leitura por id aberta a qualquer usuário verificado (R5); sequência por série, data cancelada ignorada (R4); cada encontro conta como um jogo, `organized` conta partidas | Quiz da execução; ver ADR 0026                                                                                         |
| 2026-12-05 | R1 e R3 reescritos para excluir ocorrências/partidas canceladas da contagem                                                                                                                                   | Gap real: "ocorrência já encerrada" incluiria, sem essa exclusão, partidas canceladas cuja data simplesmente já passou |
