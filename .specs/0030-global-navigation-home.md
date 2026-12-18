# 0030 — Global navigation & home

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída (2026-12-18). Implementada e mesclada; Bruno fez a verificação manual (390×844 e 1280×800, claro e escuro, ordem das barras no detalhe) e aceitou a ADR 0034.
- **Slug:** global-navigation-home
- **Data:** 2026-12-13
- **Atualizado em:** 2026-12-13
- **Owner:** Bruno Silva
- **Relacionados:** `.specs/0001-project-foundation.md` (home atual), `.specs/0003-*` (sessão, rotas protegidas), `.specs/0018-in-app-notifications.md` (`NotificationBell`), `.specs/0029-organizer-subscription-plans.md` (`SubscriptionLink`); `.docs/DESIGN.md`, `.docs/DESIGN_SYSTEM.md` (linha 102: "cabeçalho global fica como dívida de design"), `.docs/assets/screens/README.md`, `.docs/assets/tokens.css`

## 1. Escopo

### Dentro do escopo

- Nova **home** (`/`): logo, tagline e chamadas conforme a sessão: "Entrar" e "Criar conta" (anônimo) ou "Explorar partidas" e "Minhas partidas" (logado). O link "Status do sistema" continua acessível na home, discreto.
- **Navegação global** montada no layout raiz, que muda conforme `useAuth().status`:
  - **Celular (< 768 px):** cabeçalho fino (logo que leva a `/`, sino de notificações, alternador de tema) e **barra inferior** fixa.
    - Logado: Explorar, Minhas partidas, Criar partida, Mensagens, Perfil.
    - Anônimo: Entrar, Criar conta. (Sem Explorar: `/explorar` é rota protegida; ver seção 11.)
  - **Desktop (≥ 768 px):** barra superior com os mesmos destinos mais Grupos, Notificações, Assinatura (só se a cobrança estiver ligada) e Sair.
- **Grupos, Assinatura e Sair** no celular ficam **na tela de Perfil** (`/perfil`), como links; não há item "Mais" nem tela nova. Assinatura segue condicionada à cobrança ligada, como o `SubscriptionLink` já faz.
- **Detalhe da partida (`/matches/[id]`):** mantém a capa com controles locais (voltar, sino, compartilhar) e a barra fixa de reserva; no celular a barra inferior global fica no rodapé com a barra de reserva imediatamente acima dela, e o cabeçalho fino global não é exibido nessa tela (R15).
- **Item ativo** destacado (`aria-current="page"`); contador só do sino de notificações (único dado de não lidas já exposto como contagem).
- **Remover os sinos e topos duplicados** por tela (`/explorar`, `/minhas-partidas`, `/partidas/criar`, `/perfil`) em favor do cabeçalho global, sem alterar o conteúdo dessas telas. O sino do detalhe da partida permanece (R15).
- Teste E2E em Playwright cobrindo anônimo e logado, celular e desktop, temas claro e escuro.
- Atualizar `DESIGN.md` (navegação principal) e `DESIGN_SYSTEM.md`: a decisão do PRD (Explorar, Mapa, Criar, Minhas Partidas, Perfil) é substituída por esta, por decisão de Bruno em 2026-12-13 (R16). Visualmente a barra segue a tela aprovada `assets/screens/html/explorar-*.html` (5 colunas, "Criar" central elevado em lima).

### Fora do escopo

- Telas novas, mudanças de back-end, de API ou de banco.
- Regras de permissão e rotas protegidas (continuam como na spec `0003`: redirecionam ao login). Em particular, **tornar `/explorar` público** (explorar sem conta) fica para uma spec própria: exige mudar o `proxy.ts`, o endpoint `GET /api/v1/matches` (hoje autenticado) e a seção de privacidade do `SECURITY.md`, pois a listagem devolve coordenadas aproximadas.
- Redesenho do conteúdo das telas existentes.
- Contador de mensagens diretas não lidas: a API só expõe `unread: boolean` por conversa (`ConversationItem`), sem contagem total barata.
- Adaptador real de pagamento (Stripe).
- Busca global, menu de configurações, internacionalização.

## 2. Contexto

A home (`web/app/page.tsx`) ainda é a tela de fundação da spec `0001`: logo, alternador de tema e o link "Status do sistema". As demais telas (`/cadastro`, `/login`, `/explorar`, `/partidas/criar`, `/minhas-partidas`, `/grupos`, `/mensagens`, `/notificacoes`, `/perfil`, `/assinatura`) só são alcançáveis digitando a URL. `/grupos` e `/mensagens` não têm link em lugar nenhum; `/assinatura` só é alcançável a partir do Perfil, e só quando a cobrança está ligada (`SubscriptionLink`). O layout raiz (`web/app/layout.tsx`) não tem navegação, e cada tela repete o próprio topo e o `NotificationBell`. Todas as funcionalidades das specs `0001`–`0029` estão implementadas, então o produto existe mas não tem porta de entrada.

Fatos do código que condicionam a spec:

- `web/proxy.ts` protege `/perfil`, `/partidas/criar`, `/explorar`, `/minhas-partidas`, `/notificacoes`, `/grupos`, `/mensagens` e `/assinatura` (exige o cookie de sessão). `/matches/*` não é protegida (para bots de preview), mas o conteúdo exige sessão (`SECURITY.md`).
- `web/app/matches/[id]/match-details-view.tsx` tem uma barra de reserva `fixed inset-x-0 bottom-0` e controles absolutos sobre a capa (voltar, `NotificationBell variant="cover"`, compartilhar).
- Playwright roda só o projeto "Desktop Chrome" (`playwright.config.ts`); o viewport de celular precisa ser definido nos testes ou em projeto novo.

## 3. Necessidade de negócio

| Item | Descrição |
| --- | --- |
| Usuário/papel afetado | Visitante anônimo, jogador logado, organizador |
| Decisão ou ação que muda | O usuário chega a qualquer funcionalidade por clique, sem conhecer a URL |
| Resultado esperado | Home que convida a explorar, entrar ou criar conta, e navegação global consistente em todas as telas |
| Métrica de sucesso | Todas as telas dos requisitos alcançáveis em até 2 cliques a partir de `/`; zero telas com topo ou sino duplicado |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
| --- | --- | --- | --- |
| R1 | A home exibe logo, tagline e as chamadas conforme a sessão (anônimo: Entrar, Criar conta; logado: Explorar partidas, Minhas partidas) | Must | Given visitante anônimo When abre `/` Then vê "Entrar" e "Criar conta" apontando para `/login` e `/cadastro`; Given logado Then vê "Explorar partidas" e "Minhas partidas" apontando para `/explorar` e `/minhas-partidas` |
| R2 | Navegação global presente no layout raiz em todas as páginas; R8 e R15 definem as únicas variações (sem barra inferior nas telas de autenticação; sem cabeçalho fino no detalhe da partida) | Must | Given qualquer rota When a página carrega Then a navegação (ou a variação de R8/R15) aparece uma única vez |
| R3 | Itens da navegação variam por estado de sessão (anônimo vs. logado), conforme seção 1 | Must | Given sessão `authenticated` When vê a navegação Then há Explorar, Minhas partidas, Criar partida, Mensagens e Perfil e não há Entrar nem Criar conta; Given `anonymous` Then há só Entrar e Criar conta |
| R4 | Celular: cabeçalho fino + barra inferior; desktop: barra superior. Ponto de corte em 768 px | Must | Given viewport 390×844 When abre `/explorar` Then vê a barra inferior e nenhum menu superior com links; Given 1280×800 Then vê a barra superior e nenhuma barra inferior |
| R5 | Item da rota atual destacado e com `aria-current="page"` | Must | Given usuário em `/grupos` When vê a navegação Then o item Grupos tem `aria-current="page"` |
| R6 | No celular, `/perfil` traz os links para Grupos e Assinatura e a ação Sair. Assinatura só aparece com a cobrança ligada (como `SubscriptionLink`); no desktop os mesmos itens estão na barra superior | Must | Given celular logado When abre `/perfil` Then encontra o link para `/grupos` e a ação Sair; Given cobrança ligada Then também o link para `/assinatura`; Given cobrança desligada Then não há link de assinatura em lugar nenhum |
| R7 | "Sair" encerra a sessão usando `logout()` do `AuthProvider` e leva à home | Must | Given logado When aciona Sair Then a sessão termina e a navegação passa a mostrar os itens de anônimo |
| R8 | Fluxos de autenticação e confirmação (`/login`, `/cadastro`, `/verifique-seu-email`, `/confirmar-email`, `/esqueci-minha-senha`, `/redefinir-senha`) mostram só o cabeçalho fino, sem a barra inferior, para não competir com o formulário; o logo leva a `/` | Should | Given `/login` em celular When carrega Then não há barra inferior e o logo leva a `/` |
| R9 | O `NotificationBell` e os topos próprios saem de `/explorar`, `/minhas-partidas`, `/partidas/criar` e `/perfil`; o sino vive no cabeçalho global (celular) ou na barra superior (desktop). Exceção: detalhe da partida (R15) | Must | Given `/explorar`, `/minhas-partidas`, `/partidas/criar` e `/perfil` When carregam logado Then há exatamente um `notification-bell` na página |
| R10 | Estado `loading` da sessão não pisca itens errados: mostra o esqueleto neutro (logo e espaço dos itens) até resolver | Must | Given sessão em `loading` When a página carrega Then não aparecem Entrar/Criar conta nem os itens de logado até o status resolver |
| R11 | Acessibilidade: navegação por teclado, foco visível, `nav` com `aria-label`, alvos de toque ≥ 44 px, contraste WCAG AA nos dois temas | Must | Given teclado When percorre a navegação com Tab Then todos os itens recebem foco visível e acionam com Enter; verificação de contraste AA nos temas claro e escuro |
| R12 | O conteúdo das telas não fica escondido atrás da barra inferior fixa | Must | Given celular em página longa When rola até o fim Then o último elemento fica totalmente visível acima da barra |
| R15 | Detalhe da partida (`/matches/[id]`): no celular a barra global fica no rodapé (`bottom-0`, como nas outras telas) e a barra de reserva fica **imediatamente acima dela**, sem sobreposição; o cabeçalho fino global não aparece; voltar, sino (`variant="cover"`) e compartilhar continuam os controles locais da capa. No desktop a barra superior aparece **sem o sino** (o da capa permanece) e a barra de reserva e os controles da capa seguem como hoje | Must | Given celular em `/matches/[id]` When carrega Then há a barra global no rodapé e a barra de reserva logo acima, sem sobreposição, o botão de reserva é clicável e há exatamente um `notification-bell`; Given desktop Then há a barra superior (sem sino), os controles da capa intactos e exatamente um `notification-bell` |
| R13 | Visual conforme `DESIGN_SYSTEM.md`, `tokens.css` e a barra inferior da tela aprovada `explorar-*.html` (grade de 5 colunas, ícone e rótulo, item ativo em lima, "Criar" central elevado); sem valores de cor ou fonte fora dos tokens | Should | Revisão visual contra `explorar-escuro.png`/`explorar-claro.png`; nenhum hex literal novo no código |
| R16 | `DESIGN.md` (navegação principal) e `DESIGN_SYSTEM.md` descrevem a navegação nova e o cabeçalho global, e registram a substituição de "Mapa" por "Mensagens" na barra, com a decisão de Bruno de 2026-12-13; o acesso ao Mapa continua pela alternância Lista/Mapa dentro de `/explorar` | Must | Given a spec entregue When lê `DESIGN.md` Then a navegação principal lista Explorar, Minhas partidas, Criar partida, Mensagens e Perfil, com a data e a origem da mudança |
| R14 | Link "Status do sistema" (`/health`) permanece alcançável a partir da home | Could | Given `/` When procura o link Then ele existe, fora da navegação principal |

## 5. Fluxos e estados

- **Caminho feliz (anônimo):** abre `/` → vê "Entrar" e "Criar conta" → a barra inferior (celular) mostra os mesmos dois itens.
- **Caminho feliz (logado):** abre `/` → navega pela barra para Minhas partidas, Criar, Mensagens e Perfil; pelo Perfil chega a Grupos, Assinatura (se a cobrança estiver ligada) e Sair.
- **Vazio:** sem notificações, o sino não mostra contador.
- **Carregando:** sessão em `loading` → esqueleto neutro (R10); sem salto de layout quando resolve.
- **Erro:** se a renovação da sessão falhar, o `AuthProvider` já marca `anonymous` (comportamento existente); a navegação mostra os itens de anônimo, sem mensagem de erro.
- **Sucesso parcial:** se o contador de notificações falhar, a navegação continua funcional, sem contador. Se a consulta de assinatura falhar, o link de Assinatura não aparece.
- **Cancelamento/retry:** sem ação irreversível; "Sair" não exige confirmação (reversível, basta entrar de novo).

## 6. Acceptance Criteria

- [x] Given anônimo When abre `/` Then vê Entrar e Criar conta (e não Explorar), e cada link leva à rota correta.
- [x] Given logado em celular When abre qualquer tela coberta Then vê a barra inferior com 5 itens e o item atual com `aria-current="page"`.
- [x] Given logado em desktop When abre qualquer tela coberta Then vê a barra superior com os links de R3 e Sair, e nenhuma barra inferior.
- [x] Given logado em celular When abre `/perfil` Then alcança `/grupos` e Sair, e `/assinatura` só com a cobrança ligada.
- [x] Given celular logado em `/matches/[id]` Then a barra global e a barra de reserva coexistem sem sobreposição e o botão de reserva continua clicável.
- [x] Given logado When aciona Sair Then volta a `/` como anônimo.
- [x] Given sessão `loading` When a página carrega Then não há itens de anônimo nem de logado até resolver.
- [x] Given as telas de R9 e o detalhe da partida When carregam Then existe exatamente um sino em cada.
- [x] Given `/login` em celular Then não há barra inferior.
- [x] Given página longa em celular When rola ao fim Then o conteúdo não fica sob a barra.
- [x] Given teclado When navega Then foco visível e todos os itens acionáveis; contraste AA nos dois temas.
- [x] Os testes E2E em Playwright cobrem anônimo, logado, celular, desktop e os dois temas; `npm run lint`, `npm run test` e `npm run build` passam.

## 7. O que fazer

1. Criar o componente de navegação global (cabeçalho + barra inferior/superior) e montá-lo no layout raiz, dentro do `AuthProvider`.
2. Reescrever a home (`web/app/page.tsx`) conforme R1 e R14.
3. Remover o `NotificationBell` e os topos próprios das telas de R9, ajustando o espaçamento superior e inferior.
4. Reservar espaço inferior para a barra fixa (R12).
5. Adicionar links de Grupos e a ação Sair ao `/perfil` (R6), reaproveitando `SubscriptionLink` para Assinatura.
6. Ajustar a barra de reserva do detalhe da partida para ficar imediatamente acima da barra global no celular, e reservar o espaço inferior somado das duas (R15, R12).
7. Escrever os testes E2E em Playwright (viewport de celular definido no teste ou em projeto novo) e atualizar os testes existentes que dependem do sino ou do topo antigo (lista na seção 9), com `data-testid` estáveis na navegação.
8. Atualizar `DESIGN_SYSTEM.md` (linha 102: o cabeçalho global deixa de ser dívida) e `assets/screens/README.md`, se houver tela de referência nova.

## 8. O que não fazer

- Não alterar back-end, API, banco ou migrations.
- Não mudar regras de autenticação nem de rotas protegidas.
- Não inventar cores, fontes ou espaçamentos fora dos tokens.
- Não criar tela nova de Mais/Menu.
- Não logar nem expor dados do usuário na navegação além do necessário (nome ou inicial no Perfil, se já exibido hoje).
- Não incluir atribuição de IA em commits nem em PR (regra do projeto).

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
| --- | --- | --- |
| Dependência | `AuthProvider`/`useAuth` e `NotificationBell` existentes | Reutilizar sem alterar contrato |
| Risco | Remover o sino de cada tela quebra testes existentes: `tests/explorar-location.test.tsx`, `tests/minhas-partidas.test.tsx`, `tests/notification-bell.test.tsx`, `tests/match-details-notification-bell.test.tsx`, `e2e/notifications.spec.ts`, `e2e/notificacoes-email.spec.ts`; `/explorar` também tem o link `explorar-minhas-partidas-link` | Atualizá-los na mesma fatia; manter os `data-testid` que ainda fizerem sentido |
| Risco | A barra de reserva do detalhe (`fixed inset-x-0 bottom-0`) colide com a barra inferior global | R15: empilhar com deslocamento da barra de reserva; teste de sobreposição em 390×844 |
| Risco | Altura variável da barra de reserva (mensagens de feedback) desloca o conteúdo | O espaçamento inferior da página deve acompanhar a altura real, como já faz hoje; verificar no plano |
| Risco | Piscar de itens durante `loading` | R10 e teste dedicado |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** `npm run lint`, `npm run test`, `npm run build` e `npm run test:e2e` em `/web`; conferência manual em 390×844 e 1280×800, nos dois temas.
- **Evidência esperada:** suíte Playwright verde com os cenários da seção 6.
- **Comportamento observável:** da home, qualquer tela dos requisitos é alcançada por clique, sem digitar URL, em celular e desktop, logado ou não.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
| --- | --- | --- | --- |
| Premissa: barra inferior no celular (opção a), decidida por Bruno em 2026-12-13 | Define o layout principal | Não | Bruno (decidido) |
| Pergunta: tornar `/explorar` público para o visitante anônimo (Bruno escolheu essa opção em 2026-12-13). Exige mudar `proxy.ts`, o endpoint autenticado `GET /api/v1/matches` e a seção de privacidade do `SECURITY.md` (a listagem devolve coordenadas aproximadas), então fica em spec própria; nesta spec o anônimo não vê Explorar. A navegação deve ler a lista de itens de uma só configuração, para habilitar Explorar depois com uma linha | Define se o anônimo vê Explorar | Não (esta spec segue sem ele) | Bruno (nova spec) |
| Premissa (a confirmar visualmente): no detalhe da partida, celular, a barra global fica no rodapé e a de reserva logo acima; sem cabeçalho fino (os controles da capa já cobrem voltar, sino e compartilhar). Bruno respondeu "barra global acima da barra de reserva"; a frase admite as duas leituras (ordem na pilha ou na tela), e o texto anterior da spec se contradizia | Layout do detalhe | Não | Bruno |
| Premissa: item ativo no celular — `/grupos` e `/assinatura` marcam Perfil; `/mensagens*` marca Mensagens; `/matches/*` marca Explorar; `/notificacoes` não marca item | Estado ativo | Não | Bruno |
| Premissa: Grupos, Assinatura e Sair ficam como links na tela `/perfil` no celular, sem item "Mais" | Evita tela nova | Não | Bruno |
| Premissa: itens da barra inferior logada = Explorar, Minhas partidas, Criar partida, Mensagens, Perfil | Hierarquia de navegação | Não | Bruno |
| Premissa: ponto de corte em 768 px | Quando troca de barra | Não | Bruno |
| Decisão registrada: a barra inferior leva Mensagens no lugar de Mapa, mantendo a spec e alterando `DESIGN.md` (Bruno, 2026-12-13). A tela aprovada `explorar-*.html` tem Mapa; o mock fica como histórico visual e `DESIGN.md` passa a registrar a substituição | Reabre a decisão de navegação do PRD §6 | Não | Bruno (decidido) |
| Decisão registrada: o item de criar partida se chama "Criar partida" (Bruno, 2026-12-13) | Copy da navegação | Não | Bruno (decidido) |

## 12. Refinamento

| Data | O que mudou | Motivo |
| --- | --- | --- |
| 2026-12-13 | Criação da spec (rascunho) | Pedido de Bruno: organizar as telas, sem navegação manual por URL |
| 2026-12-13 | Anônimo sem Explorar; Assinatura condicionada à cobrança; Grupos/Assinatura/Sair no `/perfil` (sem "Mais"); R2 e R8 deixam de se contradizer; novo R15 (detalhe da partida com barra de reserva); R9 exclui o detalhe; testes afetados e fatos do código listados; perguntas viraram premissas | Auditoria contra o código (`proxy.ts`, `match-details-view`, `SubscriptionLink`, `playwright.config.ts`) e respostas de Bruno |
| 2026-12-13 | Rótulo "Criar partida" decidido | Fechar pergunta de copy da seção 11 |
| 2026-12-13 | Spec marcada `pronta`; R13 passa a referenciar a barra da tela aprovada (a spec afirmava, errado, que não havia referência); novo R16 (atualizar `DESIGN.md`/`DESIGN_SYSTEM.md` com a substituição de Mapa por Mensagens) | Conflito achado pelo `implement-me` entre a spec e `DESIGN.md`/`explorar-*.html`; Bruno decidiu manter a spec |
| 2026-12-13 | R15 e o passo 6 de "O que fazer" deixam de se contradizer (barra global no rodapé, reserva imediatamente acima; no desktop, sem sino na barra superior do detalhe); premissa de item ativo; correção da frase de atribuição de IA | Revisão do Advisor do plano |
| 2026-12-13 | Spec marcada `concluída`; documentação (`DESIGN.md`, `DESIGN_SYSTEM.md`, `QA.md`, `TESTING.md`) e ADR 0034 (proposto) entregues | Fechamento da fatia 3 do plano |
| 2026-12-13 | Implementada (fatias 1–3). Desvios: rotas de autenticação mantêm a barra superior no desktop (R8 só proíbe a barra inferior); "Assinatura só com cobrança ligada" (R6) coberta só em Vitest, porque a API do E2E roda com `Billing__Provider=None`; o logout de `login.spec`/`password-recovery.spec` não foi verificado ponta a ponta (a etapa `confirmar-email` falha antes, na `main` limpa também), mas o Sair para `/` é provado em `global-navigation.spec.ts` | Relatório final do `implement-me` e revisão do Advisor |
| 2026-12-18 | Verificação manual concluída e ADR 0034 aceita | Bruno validou e aceitou |
