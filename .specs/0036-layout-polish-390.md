# 0036 — Ajustes de layout no mobile (painel de pedidos, perfil e detalhe)

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** rascunho
- **Slug:** layout-polish-390
- **Data:** 2026-12-14
- **Atualizado em:** 2026-12-14
- **Owner:** Bruno Silva
- **Relacionados:** `0032-ui-redesign`, `0034-profile-photo`, `.docs/DESIGN_SYSTEM.md`, `.docs/DESIGN.md`

## 1. Escopo

### Dentro do escopo

- Painel de pedidos do organizador (`web/components/organizer-reservations-panel.tsx`): botão "Mensagem" com alvo de toque de pelo menos 44 px e aparência de botão; abas com indicação de que há mais abas além da borda em 390 px.
- ~~Tela de perfil: ordem das seções e cabeçalho~~ — **substituído pela spec `0037-profile-menu-sections`** (menu do perfil com uma tela por seção). Não faz parte desta spec.
- Detalhe da partida (`web/app/matches/[id]/match-details-view.tsx`): conferir em viewport real (390×844 e 1280×800) se a barra de ação fixa somada à navegação inferior cobre conteúdo no fim da rolagem e corrigir o espaçamento se cobrir.
- Testes de componente e uma verificação visual com capturas de viewport (não de página inteira) nos dois tamanhos.

### Fora do escopo

- Redesenhar telas ou mudar o design system.
- Qualquer mudança de API, de dados ou de regras de negócio.
- O indicador "N" do Next em modo desenvolvimento (não existe em produção).
- Telas não citadas acima.

## 2. Contexto

Uma verificação visual das telas novas (specs 0033 e 0034) em 390×844 e 1280×800 não achou overflow horizontal nem avatar quebrado, mas apontou pontos de usabilidade: no painel de pedidos, "Mensagem" é um botão `ghost` sem borda e as abas rolam na horizontal (`no-scrollbar`) deixando a terceira cortada sem indício; no perfil, 6 atalhos grandes vêm antes da seção "Foto de perfil"; no detalhe, a barra fixa de ação (`bottom-(--app-bottom-nav-h)`) soma-se à navegação inferior e o conteúdo tem `pb-32`. As capturas eram de página inteira, então o ponto do detalhe não foi confirmado.

## 3. Necessidade de negócio

| Item                     | Descrição                                                                                           |
| ------------------------ | --------------------------------------------------------------------------------------------------- |
| Usuário/papel afetado    | Organizador (painel de pedidos) e qualquer usuário no celular (perfil, detalhe)                     |
| Decisão ou ação que muda | Acha e toca no que precisa sem esforço; descobre a seção de foto e as abas escondidas               |
| Resultado esperado       | Alvos de toque adequados, abas descobríveis e nenhum conteúdo coberto por barras fixas              |
| Métrica de sucesso       | Itens R1, R2 e R5 verificados em capturas de viewport em 390 px e 1280 px, sem regressão nos testes |

## 4. Requisitos

| ID  | Requisito                                                                                                                                                                                                       | Prioridade | Critério de aceite                                                                                                                                                           |
| --- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| R1  | O botão "Mensagem" de cada pedido tem altura e largura de toque de pelo menos 44 px e aparência de botão (borda ou fundo), mantendo `aria-label` e `data-testid` atuais.                                        | Must       | Given o painel de pedidos em 390 px, When meço o botão, Then tem ao menos 44×44 px e contraste de borda/texto conforme o design system.                                      |
| R2  | As abas do painel indicam que há mais conteúdo à direita quando não cabem em 390 px (ex.: esmaecimento da borda ou a próxima aba parcialmente visível com rolagem por encaixe), sem esconder o foco do teclado. | Must       | Given 3 abas em 390 px, When abro o painel, Then a terceira aba é alcançável por rolagem e há indício visual de mais conteúdo; navegando por Tab, a aba focada fica visível. |
| R3  | ~~Perfil em 390 px: foto antes dos atalhos~~ **Substituído pela spec `0037-profile-menu-sections` (R1, R4).**                                                                                                   | —          | —                                                                                                                                                                            |
| R4  | ~~Cabeçalho do perfil com nome em até duas linhas~~ **Substituído pela spec `0037-profile-menu-sections` (R9).**                                                                                                | —          | —                                                                                                                                                                            |
| R5  | No detalhe da partida, com a barra fixa de ação e a navegação inferior visíveis, o último bloco de conteúdo pode ser rolado até ficar totalmente visível (nada coberto), em 390 px e em 1280 px.                | Must       | Given o detalhe em viewport 390×844, When rolo até o fim, Then o último card (endereço) fica inteiro acima das barras; idem em 1280×800 (sem navegação inferior).            |
| R6  | Nenhuma mudança quebra os `data-testid`, `aria-label` e comportamentos existentes dessas telas.                                                                                                                 | Must       | Given os testes Vitest e E2E das telas afetadas, When rodam, Then continuam verdes, com ajustes só onde a ordem ou a aparência exigir, justificados.                         |

## 5. Fluxos e estados

- **Caminho feliz:** o organizador abre o painel de pedidos no celular, toca em "Mensagem" sem errar o alvo e encontra a terceira aba; o usuário abre o perfil e vê a seção de foto sem rolar muito; no detalhe, rola até o fim sem conteúdo coberto.
- **Vazio / Carregando / Erro / Sucesso parcial:** não se aplicam; os estados existentes das telas ficam como estão.
- **Cancelamento/retry:** não se aplica.

## 6. Acceptance Criteria

- [ ] Given o painel de pedidos em 390 px, When o inspeciono, Then "Mensagem" tem alvo de toque de pelo menos 44 px e aparência de botão.
- [ ] Given 3 abas em 390 px, When abro o painel, Then há indício de mais abas e a terceira é alcançável, inclusive por teclado.
- ~~Perfil em 390 px~~ (substituído pela spec 0037).
- [ ] Given o detalhe da partida, When rolo até o fim em 390 px e 1280 px, Then nenhum conteúdo fica coberto pelas barras fixas.
- [ ] `npm run lint`, `tsc` e `vitest` verdes; E2E das telas afetadas verdes; capturas de viewport anexadas ao relatório.

## 7. O que fazer

1. Reproduzir os quatro pontos com capturas de viewport (não de página inteira) em 390×844 e 1280×800 antes de mexer, para confirmar o ponto do detalhe (R5).
2. Ajustar `organizer-reservations-panel.tsx` (R1, R2) e, se a captura confirmar, o espaçamento do detalhe (R5). O perfil (antigos R3 e R4) fica com a spec 0037.
3. Atualizar os testes Vitest afetados, justificando cada mudança, e conferir o E2E das telas.
4. Registrar o padrão no `.docs/DESIGN_SYSTEM.md` se virar regra reutilizável (ex.: abas rolantes com indício).

## 8. O que não fazer

- Não alterar a API nem a lógica de negócio.
- Não remover `data-testid` nem `aria-label` existentes.
- Não mudar a identidade visual nem criar componentes novos sem necessidade.
- Não "corrigir" o indicador "N" do Next em desenvolvimento.

## 9. Riscos e dependências

| Tipo        | Descrição                                                               | Mitigação                                                                     |
| ----------- | ----------------------------------------------------------------------- | ----------------------------------------------------------------------------- |
| Risco       | O ponto do detalhe (R5) pode ser só efeito de captura de página inteira | Confirmar em viewport antes de alterar; se não ocorrer, registrar e fechar R5 |
| Dependência | `.docs/DESIGN_SYSTEM.md` define alvos de toque e estilos de botão       | Seguir os tokens existentes                                                   |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** de `/web`: `npm run lint`, `npx tsc --noEmit`, `npm run test`, E2E das telas afetadas com `--workers=1`; capturas de viewport em 390×844 e 1280×800.
- **Evidência esperada:** comandos verdes e capturas mostrando R1–R5 atendidos.
- **Comportamento observável:** botão "Mensagem" tocável, abas descobríveis e nada coberto no detalhe.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                                                                      | Impacto                                       | Bloqueante? | Quem decide |
| ------------------------------------------------------------------------------------------------------ | --------------------------------------------- | ----------- | ----------- |
| Premissa: o ponto do detalhe só é corrigido se a captura de viewport confirmar que há conteúdo coberto | Evita mexer em algo que pode não estar errado | Não         | Bruno       |

## 12. Refinamento

| Data       | O que mudou                                                                                                                                      | Motivo                                                                                      |
| ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------ | ------------------------------------------------------------------------------------------- |
| 2026-12-14 | Spec criada (rascunho)                                                                                                                           | Achados da verificação visual de 2026-12-14 (capturas em 390 e 1280 px) aprovados por Bruno |
| 2026-12-14 | R3 e R4 (perfil) removidos desta spec e substituídos pela spec `0037-profile-menu-sections`; risco e pergunta sobre reordenar o perfil retirados | Bruno escolheu um menu com uma tela por seção, que absorve a reordenação do perfil          |
