# 0007 — Match listing

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída — mesclada na `main` (PR #15)
- **Slug:** match-listing
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p0-core-mvp-breakdown.md`; `.specs/0006-match-creation.md`; `.docs/BUSINESS.md`, `.docs/API.md`

## 1. Escopo

### Dentro do escopo

- Listagem paginada de ocorrências de partida futuras e com status ativo (não canceladas).
- Ordenação por data (mais próximas primeiro) — base para as demais ordenações da spec 0008.
- Card de partida com os campos definidos em `DESIGN.md`/PRD §3.6: imagem de capa, nome, categoria, nível, data/horário, vagas disponíveis, preço.
- Estado vazio (nenhuma partida futura).

### Fora do escopo

- Localização, distância, filtros, busca por endereço, raio configurável, ordenações além de "mais próximas" → `0008-location-discovery-filters`.
- Detalhes completos da partida → `0009-match-details`.
- Contagem de vagas real (depende do domínio de reservas, ainda não implementado) — nesta spec, "vagas disponíveis" é calculado como `capacidade total` (sem reservas existentes ainda, todo o universo de partidas criadas na spec 0006 tem 0 reservas).

## 2. Contexto

"A experiência principal da aplicação é descobrir partidas próximas" (`BUSINESS.md`). Esta spec entrega a versão mais simples dessa experiência — uma lista —, antes de adicionar geolocalização (0008).

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Usuário autenticado |
| Decisão ou ação que muda | Usuário consegue ver quais partidas existem, antes de decidir participar |
| Resultado esperado | Lista paginada, ordenada, com os campos certos no card |
| Métrica de sucesso | Base para a métrica de `BUSINESS.md`: tempo até confirmar vaga depende de achar a partida primeiro |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Listar ocorrências futuras, não canceladas | Must | Given partidas criadas (spec 0006), When listar, Then só aparecem ocorrências com data futura e status ativo |
| R2 | Paginação | Must | Given mais itens do que cabem em uma página, When listar, Then a resposta vem paginada (offset/limit) com indicação de mais páginas |
| R3 | Ordenação por "mais próximas" (data) | Must | Given múltiplas partidas, When listar, Then vêm ordenadas por data/hora crescente |
| R4 | Card com os campos corretos | Must | Given uma partida na lista, Then o card mostra imagem de capa, nome, categoria, nível, data/horário, vagas disponíveis e preço (ou "gratuita") |
| R5 | Estado vazio | Must | Given nenhuma partida futura, When listar, Then a tela mostra um estado vazio claro, não um erro |

## 5. Fluxos e estados

- **Caminho feliz:** usuário abre "Explorar" → vê a lista paginada de partidas futuras, ordenada por data.
- **Vazio:** nenhuma partida futura — estado vazio dedicado (não tela em branco).
- **Carregando:** skeleton/spinner enquanto a primeira página carrega; indicador ao carregar mais páginas.
- **Erro:** falha de rede/API mostra erro com opção de tentar de novo.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** botão de "tentar de novo" no estado de erro.

## 6. Acceptance Criteria

- [ ] Given partidas futuras e passadas criadas, When listar, Then só as futuras e não canceladas aparecem.
- [ ] Given mais partidas do que o tamanho de página, When listar, Then a paginação funciona e devolve o total/indicador de mais páginas.
- [ ] Given nenhuma partida futura, When listar, Then aparece o estado vazio.
- [ ] Given uma partida qualquer, Then o card mostra todos os campos exigidos por `DESIGN.md`.

## 7. O que fazer

1. Endpoint `GET /api/v1/matches?page=&pageSize=` retornando ocorrências futuras/ativas, ordenadas por data, paginadas.
2. Tela "Explorar" no front consumindo o endpoint, com o componente de card (`MatchCard`, `DESIGN_SYSTEM.md`).
3. Estado vazio e de erro na tela.

## 8. O que não fazer

- Não implementar geolocalização, distância ou filtros nesta spec.
- Não calcular vagas disponíveis a partir de reservas reais (ainda não existem) — usar capacidade total como proxy documentado.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Precisa de partidas criadas (spec 0006) para ter o que listar | Ordem do mapa já garante isso |
| Risco | "Vagas disponíveis = capacidade total" é uma simplificação temporária que muda assim que 0010 existir | Documentar explicitamente no código/DTO que esse campo será recalculado a partir de reservas confirmadas na spec 0010, para não ser confundido com o valor final |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo listagem, paginação, ordenação e estado vazio.
- **Evidência esperada:** suíte de testes passando; tela "Explorar" mostrando partidas reais criadas via a spec 0006.
- **Comportamento observável:** lista ordenada corretamente por data, com paginação funcionando.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Tamanho de página padrão (premissa: 20) | Baixo | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Sétima spec do épico `p0-core-mvp` |
| 2026-12-05 | Auditada via `refine-spec`; sem achados que exigissem mudança | Estrutura, critérios de aceite e riscos já cobriam os pontos do checklist |
