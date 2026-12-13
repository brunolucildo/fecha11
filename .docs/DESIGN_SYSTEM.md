# Design System — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** implementado — componentes em `web/components` e `web/components/ui`; itens A DEFINIR continuam marcados no texto
> **Última revisão aprovada por:** Bruno Silva em 2026-12-05 (mapeamento de status de reserva para os tokens semânticos; tokens de marca extras e arquivo `tokens.css`/`tokens.json` adicionados) · sincronização de status em 2026-12-13 (specs 0001–0029), ainda sem revisão formal de Bruno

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

**`MatchCard`** (`web/components/match-card.tsx`, spec 0007, estendido pela spec 0008) — card informativo de uma ocorrência na listagem `/explorar`, sem estado interativo próprio (sem hover/foco customizado além do que os tokens de `bg-card`/`border-border` já dão) e sem botão de ação (a tela de detalhes para onde um clique levaria ainda não existe, spec 0009).

- **Props:** `item: MatchListItem` — `{ matchId, occurrenceId, name, sportCategoryId, competitionLevelId, startsAt, endsAt, isFree, pricePerParticipant, totalCapacity, availableSlots, coverImageUrl, distanceKm }` (mesma forma de `MatchListItemResponse`, `API.md`; `distanceKm: number | null`, spec 0008).
- **Conteúdo:** imagem de capa (`coverImageUrl`, com `alt` = nome da partida); categoria esportiva e nível de competição (rótulo em português, de `lib/match-reference-data.ts`); nome; data/horário de início (`startsAt`, formatado `pt-BR`); preço (`pricePerParticipant` formatado como moeda BRL, ou "Gratuito" quando `isFree`); vagas disponíveis (`availableSlots`, valor cru do back — hoje sempre igual a `totalCapacity`, proxy temporário até a spec 0010).
- **Distância** (`distanceKm`, spec 0008): `data-testid="match-card-distance"`, exibida (`Intl.NumberFormat("pt-BR", { maximumFractionDigits: 1 })` + `" km"`) só quando `item.distanceKm !== null` (há localização de referência conhecida); ainda **sem bairro/cidade** nem botão de ação (0009).
- **Sem estado próprio de erro/carregando** — quem decide isso é a tela (`/explorar`), o card sempre recebe dados já carregados.

**`MatchFilters`** (`web/components/match-filters.tsx`, spec 0008) — painel de filtros **não geográficos** da tela `/explorar`. Localização, raio e ordenação ficam numa seção própria dentro de `app/explorar/page.tsx` (fatia 2a) — este componente nunca lê nem altera esse estado, só os filtros abaixo.

- **Props (controlado):** `value: MatchFiltersValue` (`{ sportCategoryIds: string[], competitionLevelIds: string[], minAge: string, maxAge: string, isFree: boolean, hasAvailableSlots: boolean, startsOnDate: string, dayOfWeek: DayOfWeekFilterId | "", timeOfDay: TimeOfDayFilterId | "" }`), `onChange: (next: MatchFiltersValue) => void` (chamado a cada alteração — a tela-mãe decide quando disparar uma nova busca e reiniciar a paginação), `onClear: () => void` (botão próprio — sua semântica é "limpar os filtros desta fatia"; a tela-mãe também reseta, junto, o raio para o default (10 km) e a ordenação para "Mais próximas" quando há localização conhecida, senão "Em breve" — só a localização de referência conhecida (lat/lng) é preservada, nunca descartada).
- **Categoria esportiva / nível de competição:** chips múltiplos (toggle independente por valor, OU dentro da dimensão), um por item de `SPORT_CATEGORIES`/`COMPETITION_LEVELS` (`lib/match-reference-data.ts`) — reaproveita o `Button` existente (`variant="default"` quando ativo, `"outline"` quando não, `className="rounded-full"`, `size="sm"`, `aria-pressed`), nunca um componente de chip novo.
- **Faixa etária:** dois `Input type="number"` independentes (`min={0}`, `max={120}`, placeholder "Sem limite") — `minAge`/`maxAge`, cada um guardado como `string` bruta (sem parse no componente; quem valida/normaliza é o back, ver `API.md`).
- **Preço e vagas:** dois toggles binários no mesmo estilo visual dos chips (`Button` com `aria-pressed`, `rounded-full`) — "Só gratuitas" (`isFree`) e "Com vaga disponível" (`hasAvailableSlots`); confirmam o contrato do back, que só aceita a string exata `"true"` (nenhum terceiro estado "só pagas"/"só sem vaga").
- **Data:** um `Input type="date"` nativo (`startsOnDate`, formato `yyyy-MM-dd`).
- **Dia da semana / horário:** dois `<select>` nativos (ainda não há um `Select` do design system) — `value`/`option` usam o **nome exato do enum do back** (`dayOfWeek`: nomes de `System.DayOfWeek`, ex. `"Sunday"`; `timeOfDay`: `"Manha"|"Tarde"|"Noite"`), com tradução só no rótulo visível (ex. `"Manhã (05h–12h)"`) — mesma regra de binding do back (`MatchesController.ParseEnumByNameOnly`), nunca tradução livre do valor enviado.
- **`data-testid`s estáveis:** `match-filters`, `match-filters-clear`, `match-filters-category-<id>`, `match-filters-level-<id>`, `match-filters-min-age`/`match-filters-max-age`, `match-filters-is-free`, `match-filters-has-available-slots`, `match-filters-starts-on-date`, `match-filters-day-of-week`, `match-filters-time-of-day`.
- **Sem estado interno de busca/carregamento** — mesma regra do `MatchCard`: a tela-mãe decide quando aplicar os filtros e reiniciar a paginação.

## Componentes atuais

`Button`, `Input`, `Label` (shadcn/ui, `web/components/ui/`, spec 0003 em diante), `MatchCard` (composto específico do produto, `web/components/match-card.tsx`, spec 0007, estendido com `distanceKm` na spec 0008) e `MatchFilters` (composto específico do produto, `web/components/match-filters.tsx`, spec 0008).

**Recorrência (spec 0013, ADR 0016):** não são componentes de `web/components/`, são trechos das páginas existentes. No formulário de `/partidas/criar` (fieldset "Data, horário e capacidade", `web/app/partidas/criar/page.tsx`): select nativo "Repetição" (Única, Diária, Semanal, Quinzenal, Mensal; `data-testid="criar-partida-recurrence-type"`) e, com tipo diferente de Única, seletor "Terminar por" (Data final | Quantidade) com o campo correspondente (`criar-partida-recurrence-end-date`/`-count`), erros por campo via `FieldError`, prévia textual "N ocorrências: primeira em …, última em …" (`criar-partida-recurrence-preview`, calculada no cliente por `web/lib/recurrence.ts`, só para exibição) e, no sucesso, "Série criada com N datas" com cada data como link `/matches/{id}?occurrenceId=…`. Na tela de detalhes (`web/app/matches/[id]/match-details-view.tsx`): seção "Datas da partida" (`match-occurrence-picker`, aparece só com `occurrenceCount > 1`), lista de links com a data atual marcada (`aria-current="date"`) e o status de cada data. O `MatchCard` e os cards de `/minhas-partidas` agora linkam para `/matches/{matchId}?occurrenceId={occurrenceId}`. Copy escrita pelo Dev, a conferir contra o `BRAND.md`.

**Edição e cancelamento da partida (spec 0014, ADR 0017):** `OrganizerMatchActions` (`web/components/organizer-match-actions.tsx`), barra do organizador na tela de detalhes (`match.isOrganizer`, data ativa): botões "Editar" (leva a `/matches/{id}/editar`) e "Cancelar" com confirmação inline; em partida com várias datas o organizador escolhe "Só esta data" ou "Toda a série" (a série consulta `?dryRun=true` e mostra "N datas futuras serão canceladas; datas já realizadas não mudam"); partida de uma data só tem "Cancelar partida". Foco vai ao painel ao abrir e volta ao botão ao fechar; estados carregando, erro e envio. `EditOccurrenceForm` (`web/components/edit-occurrence-form.tsx`, aba "Esta data": início, término, capacidade e mínimo em hora de Brasília) e `EditSeriesForm` (`web/components/edit-series-form.tsx`, aba "Toda a série": campos da partida e horário/duração/capacidade/mínimo opcionais) usam `MatchBasicsFieldset`, `MatchPricingFieldset`, `MatchAddressFieldset` e `FieldError` extraídos para `web/components/match-form-fields.tsx` e compartilhados com a criação; as duas abas são ARIA (`tablist`) em `web/app/matches/[id]/editar/edit-match-view.tsx`. A edição da série mostra o **resumo do `dryRun`** ("N datas serão atualizadas; M ficam de fora", com o motivo por data) antes de "Confirmar", e o **resultado** ("N datas atualizadas; M ficaram de fora"); `match-frozen` lista as datas que bloqueiam. A tela de detalhes ganha a faixa "Esta data foi cancelada." (`role="status"`, tokens `--color-danger-bg`/`--color-danger`) e o botão de reserva vira "Data cancelada" (`isClosed` considera `occurrenceStatus`). Copy escrita pelo Dev, não conferida contra o `BRAND.md`.

**Lista de espera (spec 0017, ADR 0018):** trechos das telas existentes, não componentes novos de `web/components/`. Em `web/app/matches/[id]/match-details-view.tsx`: botão "Entrar na lista de espera" (`data-testid="match-details-join-waitlist"`), mostrado quando a ocorrência está lotada, sem reserva vigente e aberta (no modo manual lotado substitui "Quero jogar"); banner "Você está na lista de espera" (`match-details-waitlist-banner`, token semântico `warning`, como pendente/espera no mapeamento de status) com o botão "Sair da lista de espera" e confirmação inline ("Sim, sair da lista"), escondido com a ocorrência encerrada. Em `OrganizerReservationsPanel` (`web/components/organizer-reservations-panel.tsx`): terceira aba "Lista de espera" (`organizer-tab-waitlisted`), vazio "Ninguém na espera ainda." e botão "Convidar" por linha (`reservation-invite-{id}`), desabilitado sem vaga.

**Navegação global (spec 0030, ADR 0034):** `AppHeader` e `AppBottomNav` (`web/components/app-nav.tsx`), compostos específicos do produto montados no layout raiz (`web/app/layout.tsx`) dentro do `AuthProvider`, cada um num `Suspense` com esqueleto. Os itens (rótulo, rota, ícone, sessão em que aparece, se entra na barra inferior, "Criar partida" como `prominent`, Assinatura com `requiresBilling`, regra de item ativo) vêm de uma lista única, `web/lib/nav-items.ts`. `AppHeader` é o cabeçalho fino (`h-14`, `sticky`) no celular e a barra superior em `md:` (>= 768 px), com a **única instância** do `NotificationBell` e do `ThemeToggle`; `AppBottomNav` é a barra inferior fixa (`md:hidden`, 5 colunas logado, 2 anônimo, "Criar partida" elevado `size-[52px]` em `bg-primary`). A altura da barra é a variável CSS `--app-bottom-nav-h` (`calc(4rem + env(safe-area-inset-bottom))`, em `globals.css`): o conteúdo ganha `padding-bottom` por ela e a barra de reserva do detalhe da partida sobe por ela. O layout não cria novo `<main>` (cada página mantém o seu). `data-testid`s: `app-header`, `nav-logo`, `nav-top`, `nav-top-item-<id>`, `nav-top-logout`, `nav-bottom`, `nav-bottom-item-<id>`, `nav-bottom-skeleton`. Sair usa `logoutAndGoHome` (`web/lib/logout-redirect.ts`): navegação completa para `/` depois de `logout()`.

**Notificações in-app (spec 0018, ADR 0019):** `NotificationBell` (`web/components/notification-bell.tsx`) e `NotificationFeed` (`web/components/notification-feed.tsx`), compostos específicos do produto, mais os hooks de `web/lib/notifications.ts`. O sino é um botão redondo `size-11` com ícone `Bell` (lucide), badge numérica ("99+" acima de 99, `data-testid="notification-bell-count"`) e `aria-label` "Notificações, N não lidas" (só "Notificações" sem não lidas); só renderiza para usuário autenticado; a variante `cover` usa o estilo do botão "Compartilhar" sobre a capa de `/matches/[id]` (`--color-brand-band`, texto branco). O clique abre um **popover Radix** (`Popover` de `radix-ui`, `data-testid="notification-popover"`, `aria-label="Notificações"`, largura `min(24rem, 100vw - 2rem)`, rolagem interna) com o feed e o link "Ver todas" para `/notificacoes`. O feed tem os estados carregando (3 esqueletos, `aria-busy`), vazio ("Nenhuma notificação ainda."), erro com "Tentar de novo" (`role="alert"`) e lista; "Marcar todas como lidas" (desabilitado sem não lidas) e "Carregar mais" (paginação por offset, duplicados removidos por `id`); mensagem de falha de ação com `role="alert"`. Cada item mostra o texto e a data relativa; clicar marca como lida e **só navega se o back confirmou** (link só se começar com `/`). A mesma lista aparece em tela cheia em `/notificacoes` (rota protegida). **Posição do sino:** desde a spec 0030 o sino mora no cabeçalho global (`AppHeader`), uma única instância; só o detalhe da partida mantém o sino local, agrupado com "Compartilhar" sobre a capa, em `/matches/[id]` (a dívida do P-8, "sem cabeçalho global", foi resolvida). Teclado e foco pelo Radix (Esc fecha, foco retorna ao sino); contraste e dois temas conferidos só por tokens, não por teste visual. **`data-testid`s estáveis:** `notification-bell`, `notification-bell-count`, `notification-popover`, `notification-see-all`, `notification-read-all`, `notification-loading`, `notification-error`, `notification-retry`, `notification-empty`, `notification-action-error`, `notification-item-<id>`, `notification-load-more`.

**`ReservationCard`/`OrganizedCard` (spec 0012):** cartões da tela `/minhas-partidas` (`web/app/minhas-partidas/my-matches-section.tsx`), reaproveitando o visual do `MatchCard`. Mostram "X/Y confirmados", selo "Você organiza" (previsto para participações do organizador; **desde a spec 0013 o back não lista mais essas reservas, então o selo não aparece**), selos textuais por motivo (`Expired` → "Pedido sem resposta", `MatchCancelled` → "Partida cancelada") e, nas organizadas com `pendingCount > 0`, o aviso de pedidos pendentes com link `#pedidos`. Não são componentes de `web/components/`. Tela com abas acessíveis (`role="tablist"`/`tab`/`tabpanel`, setas do teclado, aba na URL `?aba=organizadas`) e cada subseção com skeleton, vazio, erro com "Tentar de novo" e "Carregar mais".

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
| Contrato de `MatchFilters` (chips múltiplos via `Button` existente, selects nativos para dia/horário com nome exato do enum do back) | decidido e implementado | Spec `0008-location-discovery-filters`, 2026-12-07 | Define o padrão de filtro multi-seleção/enum para telas futuras | — |
| Barra do organizador, formulários de edição (aba "Esta data"/"Toda a série") e resumo do `dryRun` como compostos específicos do produto, campos do formulário de partida extraídos para `match-form-fields.tsx` | decidido e implementado | Spec `0014-match-occurrence-independent-editing`, 2026-12-11 | Reaproveita `Button`/`Input`/`Label` e tokens existentes; copy a conferir contra o `BRAND.md` | Bruno (conferir copy) |
| Sino de notificações (popover Radix), feed compartilhado com `/notificacoes` e hooks de polling, como compostos específicos do produto (o cabeçalho global veio depois, na spec 0030) | decidido e implementado (ADR 0019 aceito) | Spec `0018-in-app-notifications`, 2026-12-11 (P-8 vetável; copy não conferida contra o `BRAND.md`) | Padrão do feed de notificações; a dívida do cabeçalho global foi resolvida pela spec 0030 | Bruno |
| Navegação global: `AppHeader` (cabeçalho fino no celular, barra superior no desktop) e `AppBottomNav` (barra inferior do celular) no layout raiz, itens em `web/lib/nav-items.ts`, altura da barra na variável `--app-bottom-nav-h` | decidido e implementado (ADR 0034 proposto) | Spec `0030-global-navigation-home`, 2026-12-13; Mensagens no lugar de Mapa por decisão de Bruno | Um sino e um alternador de tema por tela; barra de reserva do detalhe da partida sobe pela variável | Bruno (aceitar a ADR 0034) |
| Mapa de `/explorar` (spec 0016, ADR 0021): MapLibre GL JS, estilo por URL configurável (`NEXT_PUBLIC_MAP_STYLE_URL` claro, `..._DARK` escuro opcional), pin e cluster desenhados por nós, mini-card como painel focável; atribuição do OpenStreetMap sempre visível | decidido (não implementado) | Bruno Silva, 2026-12-11 | O tema escuro depende de o provedor oferecer estilo escuro (A DEFINIR); contraste do marker ≥ 3:1 contra o mapa | Bruno |
