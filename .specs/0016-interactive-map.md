# 0016 — Interactive map

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** pronta
- **Slug:** interactive-map
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p1-mvp-completion-breakdown.md`; `.specs/0008-location-discovery-filters.md`; `.docs/BUSINESS.md`, `.docs/DESIGN.md` (navegação principal)

## 1. Escopo

### Dentro do escopo

- Tela "Mapa" (já prevista na navegação principal, `DESIGN.md`) mostrando as partidas descobertas como pins num mapa interativo.
- Reaproveita os mesmos filtros e raio de busca de `0008` (categoria, nível, data, preço, vagas, distância).
- Tocar num pin mostra um resumo da partida (mini-card) com atalho para os detalhes (`0009`).
- Alternância entre visão de lista (`0007`/`0008`) e visão de mapa, mantendo os filtros aplicados.

### Fora do escopo

- Qualquer filtro ou critério de busca novo que não exista em `0008` — o mapa é uma **visualização alternativa** dos mesmos resultados, não uma busca nova.
- Desenhar área de busca livre no mapa (ex.: arrastar para definir um polígono) — não pedido, fora do MVP.

## 2. Contexto

"Suportar visualização em mapa" é um requisito explícito de descoberta (PRD §3.5/§3.11) e a navegação principal já reserva um item para "Mapa" (`DESIGN.md`). Esta spec entrega essa visualização, sem duplicar a lógica de busca já construída em `0008`.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Usuário autenticado |
| Decisão ou ação que muda | Usuário que pensa espacialmente encontra partidas mais rápido olhando o mapa do que lendo uma lista |
| Resultado esperado | Mapa com os mesmos resultados da busca atual, navegável |
| Métrica de sucesso | Uso da aba Mapa como alternativa à Explorar |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Pins no mapa | Must | Given os resultados filtrados de `0008`, When abrir "Mapa", Then cada partida aparece como um pin na posição geográfica correta |
| R2 | Filtros compartilhados com a lista | Must | Given um filtro aplicado na aba Mapa, When voltar para Explorar (ou vice-versa), Then o mesmo filtro continua aplicado |
| R3 | Mini-card ao tocar um pin | Must | Given um pin tocado, Then aparece um resumo (nome, categoria, horário, vagas) com atalho para os detalhes completos |
| R4 | Múltiplos pins próximos | Must | Given duas ou mais partidas muito próximas entre si, Then os pins continuam individualmente tocáveis (agrupamento/cluster visual, se necessário, sem esconder nenhuma partida) |
| R5 | Centralização inicial | Must | Given a localização de referência do usuário (mesma de `0008`), When abrir o mapa, Then ele centraliza nessa posição |
| R6 | Nenhum resultado | Must | Given nenhuma partida atende aos filtros atuais, When abrir o mapa, Then ele mostra o mapa vazio (sem pins) com a mesma mensagem de estado vazio de `0008`, não um erro |

## 5. Fluxos e estados

- **Caminho feliz:** usuário aplica filtros em "Explorar" → muda para "Mapa" → vê as mesmas partidas como pins → toca um pin → vê o resumo → acessa os detalhes.
- **Vazio:** nenhum resultado — mapa sem pins, com a mensagem de `0008`.
- **Carregando:** mapa mostra carregando enquanto busca/renderiza os pins.
- **Erro:** falha ao carregar o mapa (ex.: API do Google Maps indisponível) — mensagem clara, com opção de voltar à lista.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** botão de tentar de novo no estado de erro.

## 6. Acceptance Criteria

- [ ] Given resultados filtrados, When abrir o mapa, Then cada partida aparece como pin na posição correta.
- [ ] Given um filtro aplicado numa aba, When mudar para a outra, Then o filtro persiste.
- [ ] Given um pin tocado, Then o mini-card aparece com os dados certos e leva aos detalhes.
- [ ] Given nenhum resultado, Then o mapa aparece vazio, sem erro.

## 7. O que fazer

1. Tela "Mapa" no front, usando a API de mapas do Google Maps Platform (já decidida em `ARCHITECTURE.md`/`INTEGRATIONS.md`).
2. Reaproveitar o endpoint de busca de `0008` (mesmos parâmetros de filtro/raio), sem criar um endpoint de busca paralelo.
3. Componente de pin + mini-card, com clustering visual para pins próximos.
4. Estado compartilhado de filtros entre a aba Explorar e a aba Mapa (mesmo contexto/estado do front, não dois estados independentes).

## 8. O que não fazer

- Não criar uma segunda lógica de busca/filtro separada da de `0008`.
- Não implementar desenho de área de busca livre.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Depende inteiramente dos filtros/busca de `0008` já existirem | Ordem do mapa já garante isso |
| Dependência | Google Maps Platform precisa estar provisionado | Em teste automatizado, usar fake/stub do carregamento do mapa quando possível; o teste de integração foca na lógica de dados (pins corretos para os resultados), não na renderização visual do mapa em si |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração verificando que os pins retornados correspondem aos resultados filtrados de `0008`.
- **Evidência esperada:** suíte de testes passando; mapa real mostrando partidas de teste nas posições corretas em ambiente de dev.
- **Comportamento observável:** aplicar um filtro na lista e ver o mesmo filtro refletido no mapa.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Biblioteca de clustering de pins (premissa: a solução nativa do SDK do Google Maps, sem lib de terceiro adicional) | Baixo | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Quarta spec do épico `p1-mvp-completion` |
| 2026-12-05 | Auditada via `refine-spec`; sem achados que exigissem mudança | Checklist já estava satisfeito |
