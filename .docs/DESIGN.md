# Design — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** alvo (projeto novo: nada implementado)
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04

## Direção visual

Moderno, esportivo, jovem, premium mas acessível, mobile-first (decidido, PRD §6). Fotografia real de campos/quadras e partidas — nunca ilustração genérica de "pessoas sorrindo em call" ou ícones de SaaS corporativo. Evitar templates de dashboard genérico.

## Paleta (papéis e contraste)

Ver `BRAND.md` para os tokens de cor com valores hex. Resumo de papel:

- `--color-accent` (verde-limão): ação primária (botões, links ativos, estado selecionado), nunca usado como cor de fundo extensa — reservado para o elemento que precisa de destaque.
- `--color-bg` / `--color-surface`: fundo e cards.
- `--color-text` / `--color-text-muted`: hierarquia de texto.
- Cor semântica (sucesso, aviso, erro) é **separada** do accent — ⚠ A DEFINIR: tokens exatos de sucesso/aviso/erro — impacto: baixo, resolvido em `DESIGN_SYSTEM.md` quando os primeiros componentes forem implementados — dono: Bruno.

Contraste: todo par texto/fundo da tabela de `BRAND.md` atinge no mínimo 4.5:1 (WCAG AA), em ambos os temas.

## Tipografia

Ver `BRAND.md`: Barlow Condensed (display) + Work Sans (corpo). Escala de tipo e aplicação detalhada: ⚠ A DEFINIR, resolvido em `DESIGN_SYSTEM.md` (tokens de tipografia) quando a primeira tela for especificada.

## Layout e espaçamento

- Mobile-first: layout funciona a partir de ~360–400px de largura, sem scroll horizontal.
- Grade de espaçamento: ⚠ A DEFINIR (ex.: escala de 4px/8px) — impacto: baixo, resolvido em `DESIGN_SYSTEM.md` — dono: Bruno.
- Navegação principal (decidida, PRD §6): Explorar, Mapa, Criar Partida, Minhas Partidas, Perfil.
- Cards de partida exibem, de forma destacada (decidido, PRD §3.6): imagem de capa, nome, categoria esportiva, nível de competição, data e horário, vagas disponíveis, preço, distância.

## Movimento

⚠ A DEFINIR: linguagem de transição/animação (ex.: duração padrão, easing) — impacto: baixo, não bloqueante — dono: Bruno, a propor quando a primeira tela interativa for implementada. Regra fixa: respeitar `prefers-reduced-motion`.

## Acessibilidade (obrigatório)

- Nível: **WCAG AA** (decidido).
- Navegação por teclado completa, foco visível.
- Contraste mínimo 4.5:1 em texto normal, nos dois temas (claro e escuro, ambos obrigatórios desde o MVP).
- Labels de formulário sempre associados ao campo; nunca só placeholder como label.
- Imagem de capa de partida sempre com texto alternativo.

## Conteúdo e tom

Ver `BRAND.md` para tom de voz e exemplos de microcopy. Textos de erro sempre dizem o que houve e o que fazer (nunca só um código de erro técnico para o usuário final — o Problem Details técnico de `API.md` é para a API, a mensagem exibida ao usuário é traduzida pelo front-end).

## Do / Don't

| Do | Don't |
|---|---|
| Usar fotografia real de campo/quadra | Usar ilustração genérica de SaaS |
| Usar o accent (verde-limão) com moderação, no que precisa de destaque | Pintar fundos inteiros de verde-limão |
| Escrever no vocabulário do futebol amador | Usar jargão corporativo genérico |
| Mostrar vagas disponíveis com destaque no card | Esconder a informação de vagas atrás de um clique extra |

## Estado da implementação

Nada implementado — projeto do zero. Este documento é o alvo para quando as primeiras telas forem especificadas (P0: descoberta, detalhes da partida, criação de partida).

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| Direção visual (esportivo, jovem, mobile-first) | decidido | PRD §6 | Guia toda decisão visual | — |
| WCAG AA | decidido | Rodada de UI/marca, 2026-12-04 | Checklist de acessibilidade | — |
| Navegação principal e conteúdo do card de partida | decidido | PRD §3.6/§6 | Estrutura das telas de descoberta | — |
| Cores semânticas (sucesso/aviso/erro) | A DEFINIR | Não decidido, não bloqueante | Resolvido em DESIGN_SYSTEM.md | Bruno |
| Grade de espaçamento e escala tipográfica | A DEFINIR | Não decidido, não bloqueante | Resolvido em DESIGN_SYSTEM.md | Bruno |
| Linguagem de movimento/transição | A DEFINIR | Não decidido, não bloqueante | Baixo | Bruno |
