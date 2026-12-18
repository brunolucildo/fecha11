# Plano — Ajustes de layout no mobile (painel de pedidos e detalhe)

- **Status:** concluído
- **Slug:** 0036-layout-polish-390
- **Spec:** `.specs/0036-layout-polish-390.md`
- **Data:** 2026-12-14

## Contexto

A verificação visual de 2026-12-14 apontou, em 390×844: o botão "Mensagem" do painel de pedidos parece texto solto; as abas do painel rolam na horizontal sem indício de que há mais; e a barra fixa do detalhe da partida (mais a navegação inferior) pode cobrir conteúdo. Os itens do perfil (antigos R3/R4) foram para a spec `0037`. Leitura do código: `StartConversationButton` usa `size="sm"` (`h-11`, 44 px) e `variant="ghost"` (sem borda) no painel; as abas são `Chip` dentro de um `div` com `overflow-x-auto no-scrollbar`; o detalhe usa `pb-32` no `<main>` e a barra fixa em `bottom-(--app-bottom-nav-h)`.

## Objetivo

Painel de pedidos com botão "Mensagem" com aparência de botão, abas descobríveis em 390 px e detalhe da partida sem conteúdo coberto pelas barras fixas, comprovados em capturas de viewport.

## Não-objetivos

- Perfil (spec 0037), redesenho de telas, API, dados, regras de negócio, indicador "N" do Next em dev.

## Usuários e permissões

Organizador no painel de pedidos; qualquer usuário no detalhe. Sem mudança de acesso.

## Fluxos e estados

Os estados atuais do painel (pedidos, confirmados, lista de espera, feedback, vazio) e do detalhe ficam como estão; só muda a apresentação.

## Requisitos

Valem os da spec (`.specs/0036-layout-polish-390.md` §4); R3 e R4 foram substituídos pela spec 0037.

| ID  | Requisito                                                                             | Prioridade | Critério de aceite (resumo)                                                  |
| --- | ------------------------------------------------------------------------------------- | ---------- | ---------------------------------------------------------------------------- |
| R1  | "Mensagem" com alvo ≥ 44×44 px e aparência de botão (borda/fundo)                     | Must       | Medido em 390 px: ≥ 44 px; `variant` com borda; `aria-label`/testid mantidos |
| R2  | Abas com indício de mais conteúdo à direita em 390 px, sem esconder o foco do teclado | Must       | Terceira aba alcançável; indício visível; aba focada por Tab fica visível    |
| R5  | Detalhe: último bloco rolável até ficar inteiro acima das barras (390 e 1280 px)      | Must       | Captura de viewport no fim da rolagem sem conteúdo coberto                   |
| R6  | Sem quebrar testids/aria-label e comportamentos                                       | Must       | Testes Vitest e E2E das telas afetadas verdes                                |

## Contratos de dados

Nenhum. Sem PII.

## Integrações

Nenhuma.

## Decisões e premissas

- Decisão: R1 resolve-se trocando a variante do botão no painel para `outline` (o botão `sm` já mede 44 px; a medição em viewport confirma antes de mexer em tamanho). Não altera `StartConversationButton` para os outros usos (`group-view`, detalhe).
- Decisão: R2 com indício visual por CSS (gradiente/máscara na borda direita só abaixo de `md`) mais rolagem por encaixe; sem estado de JavaScript.
- Premissa (spec 0036 §11): R5 só é corrigido se a captura de viewport confirmar conteúdo coberto. Impacto: evita mexer em algo que pode estar correto; reversível.
- Dúvida em aberto: nenhuma bloqueante.

## Abordagem

1. Escrever um script Playwright **avulso** (fora do repositório, em scratchpad) que cadastra usuários descartáveis, cria uma partida e captura em viewport (não página inteira) 390×844 e 1280×800: painel de pedidos (3 abas, botão "Mensagem") e o fim da rolagem do detalhe; medir o alvo do botão e a sobreposição do último card com as barras. Remover os dados de teste ao final.
2. R1: `variant="outline"` no `StartConversationButton` do painel; teste Vitest do painel confere a variante/classe de borda e os testids.
3. R2: classe utilitária (ex.: `@utility tabs-fade-right` em `globals.css`, só `<md`) aplicada ao contêiner das abas, com `scroll-snap-x`; teste Vitest confere a classe; captura mostra o indício; conferir foco por teclado na terceira aba.
4. R5: se a captura confirmar cobertura, ajustar o `padding-bottom` do `<main>` do detalhe (considerando `--app-bottom-nav-h` e a altura da barra de ação); senão registrar "não reproduzido" no plano e fechar.
5. Capturas finais de viewport anexadas ao relatório; registrar o padrão (abas rolantes com indício) em `.docs/DESIGN_SYSTEM.md`.

## Fatias de implementação

| #   | Fatia                                                           | Requisitos | Testes                                                                                                                                   | Status                 |
| --- | --------------------------------------------------------------- | ---------- | ---------------------------------------------------------------------------------------------------------------------------------------- | ---------------------- |
| 1   | Reproduzir em viewport (390 e 1280) e decidir R5; medir o botão | R1, R5     | Script avulso: capturas e medições registradas no plano (alvo do botão, sobreposição no fim da rolagem)                                  | concluída (2026-12-18) |
| 2   | Botão "Mensagem" com aparência de botão                         | R1, R6     | Vitest do painel: variante com borda, `aria-label` e testid mantidos; `messages.test.tsx` verde                                          | concluída (2026-12-18) |
| 3   | Abas com indício de rolagem                                     | R2, R6     | Vitest: classe aplicada; captura em 390 px mostra o indício; foco por Tab na 3ª aba visível                                              | concluída (2026-12-18) |
| 4   | Docs + gates (R5 não reproduzido: sem mudança no detalhe)       | R5, R6     | Captura de viewport no fim da rolagem em 390 e 1280 sem cobertura; E2E das telas afetadas (`match-details`, `reservation-review`) verdes | concluída (2026-12-18) |

## Evidências por fatia

### Fatia 1 — Reproduzir em viewport (390 e 1280) e decidir R5; medir o botão

botão 'Mensagem' 107,7×44 px (altura já ≥ 44; variante `ghost` sem borda lê-se como texto); abas em 390 px: overflow de 150 px, 3ª aba com 13 de 147 px visíveis e aba focada por Tab fora da área (scrollLeft 0); em 1280 px sem overflow. **R5 não reproduzido:** folga de 47 px (390) e 31 px (1280) entre o último conteúdo e a barra fixa, 0 px de sobreposição nos 4 estados medidos (participante pendente/sem reserva, organizador, partida cheia); fica fechado sem alteração de espaçamento. Capturas e medições no scratchpad

### Fatia 2 — Botão "Mensagem" com aparência de botão

`variant="outline"`; Vitest do painel 6 novos + `organizer-payment` verdes; botão 107,7×44 px com borda 1 px (medido no navegador, 390 px)

### Fatia 3 — Abas com indício de rolagem

`data-more-end` e `scroll-fade-end` só `<md`; em 390 px a 3ª aba por Tab fica inteira dentro do contêiner (`scrollLeft` 150) e o indício some no fim; em 1280 px sem máscara; Playwright `organizer-reservations-layout` 4 aprovados; o risco do `useEffect` com `[]` não se confirmou (o contêiner é montado junto com o painel)

### Fatia 4 — Docs + gates (R5 não reproduzido: sem mudança no detalhe)

padrão registrado no `DESIGN_SYSTEM.md`; Vitest completo 87 arquivos / 1212 testes, lint e `tsc` limpos; Playwright `organizer-reservations-layout`, `reservation-review`, `match-details` 15 aprovados

## Arquivos previstos

- `web/components/organizer-reservations-panel.tsx` — variante do botão e classe das abas.
- `web/app/globals.css` — utilitário do indício de rolagem (se adotado).
- `web/app/matches/[id]/match-details-view.tsx` — espaçamento (só se confirmado).
- `web/tests/` — testes do painel.
- `.docs/DESIGN_SYSTEM.md` — padrão de abas rolantes com indício.

## Testes

- Unitário/componente: variante do botão, classe das abas.
- E2E: Playwright das telas afetadas (`--workers=1`).
- Manual: capturas de viewport em 390×844 e 1280×800.

**Desvio registrado (2026-12-18):** as fatias 2 e 3 mexem no mesmo arquivo (`organizer-reservations-panel.tsx`) e são pequenas; rodam no mesmo ciclo Dev → Tester, com a evidência registrada por fatia. R5 não reproduzido: a fatia 4 não altera o detalhe.

## Riscos e rollback

- Risco: o ponto do detalhe ser efeito de captura de página inteira → fatia 1 confirma antes.
- Risco: o gradiente das abas esmaecer a última aba quando todas cabem → verificar na captura e restringir ao caso de overflow se necessário.
- Como reverter: `git revert` do PR; sem migration nem contrato.

## Critério de pronto

- [x] R1, R2, R5 (ou "não reproduzido" registrado) e R6 atendidos.
- [x] `lint`, `tsc`, `vitest` verdes; E2E das telas afetadas verdes.
- [x] Capturas de viewport em 390 e 1280 anexadas ao relatório.

## Perguntas abertas

| Pergunta                                                      | Impacto                   | Bloqueante? | Quem decide |
| ------------------------------------------------------------- | ------------------------- | ----------- | ----------- |
| Nenhuma pergunta bloqueante; premissas da spec 0036 §11 valem | Reversíveis, só front-end | Não         | Bruno       |
