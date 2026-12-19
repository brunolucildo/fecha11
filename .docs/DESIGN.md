# Design — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** implementado — telas e tokens aplicados no front pelas specs `0001`–`0039`; escalas ainda A DEFINIR estão marcadas no texto
> **Última revisão aprovada por:** Bruno Silva em 2026-12-05 (direção de telas; telas de referência e tokens adicionados ao repositório) · sincronização de status em 2026-12-18 (specs 0001–0039), ainda sem revisão formal de Bruno

## Direção visual

Moderno, esportivo, jovem, premium mas acessível, mobile-first (decidido, PRD §6). Fotografia real de campos/quadras e partidas — nunca ilustração genérica de "pessoas sorrindo em call" ou ícones de SaaS corporativo. Evitar templates de dashboard genérico.

### Direção de telas aprovada (2026-12-05): mistura A + B

Das duas direções apresentadas no canvas de marca (A · "Noite de jogo", escura; B · "Gramado", clara), foi aprovada uma **mistura**, aplicada igual nos dois temas obrigatórios:

- **Cabeçalho em faixa** verde-grafite (`#15241C` no claro, `#182519` no escuro) com cantos inferiores arredondados, contendo logo, seletor de local e **faixa de dias** (dia selecionado em verde-limão) — vindo de B.
- **Chips de filtro** logo abaixo do cabeçalho (botão de filtros no accent + chips de categoria/distância) — vindo de A.
- **Card de partida:** foto de capa com selo de categoria/nível e selo "FALTAM N" em destaque; horário no accent; preço em Barlow Condensed; **barra de preenchimento do time** (ex.: 12/14); bairro + distância; botão "Entrar" — mistura de A e B.
- **Navegação inferior** com **"Criar" central elevado** (quadrado arredondado escuro com "+" limão) — vindo de B. Implementada na spec 0030 (ver "Navegação principal" abaixo); os mocks `explorar-*.html` ficam como histórico visual e mostram **Mapa** no lugar de Mensagens.
- **Detalhe da partida:** foto no topo, folha arredondada sobreposta, faixa de status ("Você tá dentro!"), resumo em 3 colunas (data/hora, preço, distância), **escalação com vagas vazias tracejadas "+"** (eco do "+" do logo), aviso de local aproximado até a confirmação.

### Referência visual (no repositório)

| O quê                                | Onde                                      | Papel                                                              |
| ------------------------------------ | ----------------------------------------- | ------------------------------------------------------------------ |
| Imagens das telas aprovadas          | `.docs/assets/screens/*.png`              | Intenção visual; referência para revisar uma tela implementada     |
| HTML estático das mesmas telas       | `.docs/assets/screens/html/*.html`        | Medidas, espaçamentos e cores exatos. **Não é código de produção** |
| Tokens (cor, fonte, escala proposta) | `.docs/assets/tokens.css` · `tokens.json` | Valores a usar no Tailwind/shadcn                                  |
| Logo                                 | `.docs/assets/logo/`                      | Arquivos finais (ver `BRAND.md`)                                   |

Precedência quando divergirem: `BRAND.md` > tokens > HTML > imagens. Instruções de uso em `.docs/assets/screens/README.md`. O canvas "Fecha11 — Brand (opções para aprovação)" no claude.ai é privado e guarda só o histórico das opções. Agentes não precisam acessá-lo.

## Paleta (papéis e contraste)

Ver `BRAND.md` para os tokens de cor com valores hex. Resumo de papel:

- `--color-accent` (verde-limão): ação primária (botões, links ativos, estado selecionado), nunca usado como cor de fundo extensa — reservado para o elemento que precisa de destaque.
- `--color-bg` / `--color-surface`: fundo e cards.
- `--color-text` / `--color-text-muted`: hierarquia de texto.
- Cor semântica (sucesso, aviso, erro) é **separada** do accent (decidido, 2026-12-05): tokens `--color-success`, `--color-warning`, `--color-danger`, cada um com um `-bg` para o fundo de selos e faixas de status — valores em `BRAND.md`. O verde de sucesso é mais escuro que o accent, para "status" não se confundir com "botão". Todo par texto/fundo de status atinge 4.5:1 nos dois temas.

Contraste: todo par texto/fundo da tabela de `BRAND.md` atinge no mínimo 4.5:1 (WCAG AA), em ambos os temas.

## Tipografia

Ver `BRAND.md`: Barlow Condensed (display) + Work Sans (corpo). Escala de tipo e aplicação detalhada: ⚠ A DEFINIR, resolvido em `DESIGN_SYSTEM.md` (tokens de tipografia) quando a primeira tela for especificada.

## Layout e espaçamento

- Mobile-first: layout funciona a partir de ~360–400px de largura, sem scroll horizontal.
- Grade de espaçamento: ⚠ A DEFINIR em escala completa (ex.: 4px/8px); já existe uma **proposta parcial** extraída das telas aprovadas (`--space-page-x: 20px`, margem lateral mobile) em `.docs/assets/tokens.css` — impacto: baixo, confirmar a escala completa em `DESIGN_SYSTEM.md` na primeira spec de UI — dono: Bruno.
- Navegação principal (implementada, spec 0030, ADR 0034): **substitui a decisão do PRD §6 (Explorar, Mapa, Criar Partida, Minhas Partidas, Perfil) trocando Mapa por Mensagens, por decisão de Bruno Silva em 2026-12-13.** O Mapa segue acessível pela alternância Lista/Mapa em `/explorar`. A navegação vive no layout raiz e muda conforme a sessão:
  - **Celular (< 768 px):** cabeçalho fino (logo que leva a `/`, sino de notificações e alternador de tema) e **barra inferior** fixa. Logado: Explorar, Minhas partidas, **Criar partida** (central elevado, quadrado arredondado em lima), Mensagens, Perfil. Anônimo (spec 0031): Explorar, Entrar e Criar conta (barra com 3 colunas). Grupos, Assinatura e Sair ficam como links em `/perfil`. Nas rotas de autenticação (`/login`, `/cadastro`, `/verifique-seu-email`, `/confirmar-email`, `/esqueci-minha-senha`, `/redefinir-senha`) a barra inferior não aparece. No detalhe da partida (`/matches/[id]`) não há cabeçalho fino: a barra global fica no rodapé e a barra de reserva logo acima, e o sino fica na capa.
  - **Desktop (>= 768 px):** barra superior com os mesmos destinos mais Grupos, Assinatura (só se a cobrança estiver ligada) e Sair, além do logo, do sino e do tema.
  - Item ativo com `aria-current="page"`; no celular `/grupos` e `/assinatura` marcam Perfil, `/mensagens*` marca Mensagens e `/matches/*` marca Explorar. O anônimo **tem** Explorar (spec 0031, ADR 0035; `session: "any"` em `nav-items.ts`), na ordem **Explorar, Entrar, Criar conta**; em `/explorar` o anônimo vê a lista sem coordenadas e, no lugar do mapa, um **convite** ("Entre para ver o mapa", com link ao login que volta ao mapa); o filtro "minha turma" e o link "Minhas partidas" do conteúdo ficam escondidos. Não há tela de referência para o convite: usa os componentes e tokens existentes (spec 0031 verificada visualmente por Bruno em 2026-12-18).
  - **Perfil (spec 0037):** `/perfil` é um menu agrupado (uma linha por seção, com Estatísticas, Medalhas e Avaliações recebidas abaixo, decidido por Bruno em 2026-12-18); cada seção tem sua subrota (`/perfil/dados`, `/perfil/preferencias`, `/perfil/foto`), com `<h1>` e link Voltar. Nome longo no cabeçalho fica truncado com reticências.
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

| Do                                                                    | Don't                                                   |
| --------------------------------------------------------------------- | ------------------------------------------------------- |
| Usar fotografia real de campo/quadra                                  | Usar ilustração genérica de SaaS                        |
| Usar o accent (verde-limão) com moderação, no que precisa de destaque | Pintar fundos inteiros de verde-limão                   |
| Escrever no vocabulário do futebol amador                             | Usar jargão corporativo genérico                        |
| Mostrar vagas disponíveis com destaque no card                        | Esconder a informação de vagas atrás de um clique extra |

## Estado da implementação

As telas das specs `0001`–`0039` estão implementadas em `/web/app`. Este documento continua sendo a referência de design para telas novas.

## Decisões e premissas

| Item                                                                                                                                                       | Estado                                                                | Origem                                                                                   | Impacto                                                                              | Dono (se pendente)         |
| ---------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------- | ---------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------ | -------------------------- |
| Direção visual (esportivo, jovem, mobile-first)                                                                                                            | decidido                                                              | PRD §6                                                                                   | Guia toda decisão visual                                                             | —                          |
| Direção de telas: mistura A + B (cabeçalho em faixa, faixa de dias, chips, card com barra de vagas, "Criar" central)                                       | decidido                                                              | Escolhida por Bruno em 2026-12-05 no canvas de marca                                     | Base das telas do P0 (descoberta, detalhes, criação)                                 | —                          |
| WCAG AA                                                                                                                                                    | decidido                                                              | Rodada de UI/marca, 2026-12-04                                                           | Checklist de acessibilidade                                                          | —                          |
| Navegação principal e conteúdo do card de partida                                                                                                          | decidido (card: PRD §3.6; navegação: PRD §6, alterada pela spec 0030) | PRD §3.6/§6                                                                              | Estrutura das telas de descoberta                                                    | —                          |
| Navegação global (barra inferior no celular, barra superior no desktop) com Mensagens no lugar de Mapa; Mapa só pela alternância Lista/Mapa de `/explorar` | decidido e implementado (ADR 0034 aceito)                             | Bruno Silva, 2026-12-13, spec `0030-global-navigation-home`                              | Substitui a navegação do PRD §6; o mock `explorar-*.html` fica como histórico visual | Bruno (aceitar a ADR 0034) |
| Cores semânticas (sucesso/aviso/erro)                                                                                                                      | decidido                                                              | Aprovadas por Bruno em 2026-12-05 (valores em `BRAND.md`)                                | Selos de status de reserva, faixas de feedback                                       | —                          |
| Grade de espaçamento e escala tipográfica                                                                                                                  | A DEFINIR (proposta parcial já existe)                                | `tokens.css` traz uma proposta extraída das telas aprovadas; confirmação formal pendente | Resolvido em DESIGN_SYSTEM.md                                                        | Bruno                      |
| Linguagem de movimento/transição                                                                                                                           | A DEFINIR                                                             | Não decidido, não bloqueante                                                             | Baixo                                                                                | Bruno                      |
| Telas de referência e tokens no repositório (`assets/screens/`, `assets/tokens.css`/`tokens.json`)                                                         | decidido                                                              | Adicionados por Bruno em 2026-12-05, a partir do canvas de marca                         | Referência obrigatória para qualquer spec/implementação de tela do P0                | —                          |
