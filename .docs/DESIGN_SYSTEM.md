# Design System — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** alvo (projeto novo: nada implementado)
> **Última revisão aprovada por:** Bruno Silva em 2026-12-05 (mapeamento de status de reserva para os tokens semânticos; tokens de marca extras e arquivo `tokens.css`/`tokens.json` adicionados)

## Decisão e alternativas

**shadcn/ui** sobre Tailwind CSS (decidido, PRD §4). shadcn/ui foi escolhido por já vir com acessibilidade razoável por padrão nos componentes (Radix UI por baixo) e por não ser uma dependência de runtime tradicional (os componentes são copiados para o projeto, não instalados como pacote fechado) — isso facilita customizar para a identidade visual do Fecha11 sem lutar contra um tema de terceiro.

## Onde cada componente vive

⚠ A DEFINIR: caminho exato dentro de `/web` (ex.: `components/ui` para os componentes base do shadcn, `components/fecha11` para os compostos específicos do produto) — impacto: baixo, resolvido na spec de fundação do front-end — dono: Bruno.

## Tokens

**Cor:** ver `BRAND.md` — tokens `--color-accent` (+ `--color-accent-foreground`), `--color-bg`, `--color-surface`, `--color-text`, `--color-text-muted`, `--color-border`, os semânticos `--color-success`, `--color-warning`, `--color-danger` (cada um com `-bg`), e os de marca `--color-brand-band` (faixa do cabeçalho) e `--color-brand-lime` (verde-limão fixo nos dois temas: dia selecionado, selo "+", botão Criar), com valores para tema claro e escuro (ambos obrigatórios desde o MVP). Mapeamento sugerido para o status de reserva: confirmada → success; pendente e lista de espera → warning; rejeitada, cancelada e removida → danger.

**Arquivo de tokens:** `.docs/assets/tokens.css` (e `tokens.json`), com as cores dos dois temas e as fontes. A spec de fundação do front-end leva esses valores para o tema do Tailwind/shadcn.

**Tipografia:** Barlow Condensed (display) + Work Sans (corpo) — ver `BRAND.md`. Escala de tamanho: ⚠ A DEFINIR — há uma **proposta** extraída das telas aprovadas em `tokens.css` (12/14/16/20/24/32/38 px), a confirmar na primeira spec de UI — dono: Bruno.

**Espaçamento:** ⚠ A DEFINIR (ex.: escala 4px/8px do Tailwind, provavelmente suficiente sem customização) — dono: Bruno.

**Raio:** ⚠ A DEFINIR — **proposta** extraída das telas aprovadas em `tokens.css` (6/12/16/20/22 px e 999 para chips/botões), a confirmar na primeira spec de UI — dono: Bruno.

**Sombra:** ⚠ A DEFINIR — dono: Bruno.

## Contrato de componentes

Regra geral (decidida): todo componente interativo tem estado de foco visível (acessibilidade obrigatória, `DESIGN.md`), suporta os dois temas via os tokens acima (nunca cor hardcoded), e documenta seus estados (padrão, hover, foco, desabilitado, erro quando aplicável) no próprio arquivo do componente.

⚠ A DEFINIR: contrato detalhado (props, estados) de cada componente específico do produto ainda não implementado (ex.: `ReservationStatusBadge`) — será escrito quando a spec de cada tela for implementada, não antecipado aqui sem necessidade.

**`MatchCard`** (`web/components/match-card.tsx`, spec 0007) — card informativo de uma ocorrência na listagem `/explorar`, sem estado interativo próprio (sem hover/foco customizado além do que os tokens de `bg-card`/`border-border` já dão) e sem botão de ação (a tela de detalhes para onde um clique levaria ainda não existe, spec 0009).

- **Props:** `item: MatchListItem` — `{ matchId, occurrenceId, name, sportCategoryId, competitionLevelId, startsAt, endsAt, isFree, pricePerParticipant, totalCapacity, availableSlots, coverImageUrl }` (mesma forma de `MatchListItemResponse`, `API.md`).
- **Conteúdo:** imagem de capa (`coverImageUrl`, com `alt` = nome da partida); categoria esportiva e nível de competição (rótulo em português, de `lib/match-reference-data.ts`); nome; data/horário de início (`startsAt`, formatado `pt-BR`); preço (`pricePerParticipant` formatado como moeda BRL, ou "Gratuito" quando `isFree`); vagas disponíveis (`availableSlots`, valor cru do back — hoje sempre igual a `totalCapacity`, proxy temporário até a spec 0010).
- **Sem bairro/cidade/distância** (fora do escopo da 0007, chega na 0008) **nem botão de ação** (0009).
- **Sem estado próprio de erro/carregando** — quem decide isso é a tela (`/explorar`), o card sempre recebe dados já carregados.

## Componentes atuais

`Button`, `Input`, `Label` (shadcn/ui, `web/components/ui/`, spec 0003 em diante) e `MatchCard` (composto específico do produto, `web/components/match-card.tsx`, spec 0007).

## Receita para adicionar um componente

1. Verificar se o shadcn/ui já tem um componente base equivalente (`npx shadcn add <componente>`).
2. Aplicar os tokens de cor/tipografia do Fecha11 por cima do componente base, nunca hardcoded.
3. Garantir navegação por teclado e contraste WCAG AA.
4. Testar nos dois temas (claro e escuro).
5. Documentar o componente composto (se específico do produto) neste arquivo.

## Do / Don't

| Do | Don't |
|---|---|
| Usar os tokens de cor/tipografia da marca | Hardcodar hex ou nome de fonte dentro do componente |
| Partir de um componente shadcn/ui existente quando houver equivalente | Reescrever do zero um componente que o shadcn já resolve |
| Testar em tema claro e escuro antes de considerar pronto | Entregar um componente só validado em um tema |

## Lacunas

- Escala de tipografia e de raio: já têm **proposta** em `tokens.css`/`tokens.json` (extraída das telas aprovadas); falta confirmar formalmente na primeira spec de UI do P0.
- Escala de espaçamento (além da margem lateral `--space-page-x: 20px`) e sombra: ainda **sem nenhuma proposta**, A DEFINIR por completo.
- Caminho exato dos componentes no repositório: A DEFINIR, spec de fundação do front-end.

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| shadcn/ui sobre Tailwind | decidido | PRD §4 | Base de todos os componentes de UI | — |
| Contrato geral de componente (foco visível, dois temas, estados documentados) | sugestão aprovada neste bloco | Elaborada a partir da exigência de acessibilidade/tema escuro já decididas | Define o padrão mínimo de qualquer componente novo | — |
| Mapeamento status de reserva → token semântico (confirmada→success, pendente/espera→warning, rejeitada/cancelada/removida→danger) | decidido | Aprovado por Bruno em 2026-12-05, junto com os tokens semânticos de `BRAND.md` | Define a cor de todo selo/badge de status de reserva | — |
| Tokens `--color-accent-foreground`, `--color-brand-band`, `--color-brand-lime` + arquivo `tokens.css`/`tokens.json` | decidido | Adicionados por Bruno em 2026-12-05, extraídos das telas aprovadas | A spec de fundação do front-end lê este arquivo para configurar o tema do Tailwind/shadcn | — |
| Tokens de espaçamento/raio/sombra, escala tipográfica | A DEFINIR | Não decidido, não bloqueante | Resolvido na primeira spec de UI | Bruno |
| Caminho dos componentes no repositório | A DEFINIR | Não decidido | Resolvido na spec de fundação | Bruno |
