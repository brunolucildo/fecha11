# Plano — Global navigation & home

- **Status:** concluído (2026-12-18). Verificação manual feita e ADR 0034 aceita por Bruno; mesclado na `main`.
- **Slug:** 0030-global-navigation-home
- **Spec:** `.specs/0030-global-navigation-home.md`
- **Data:** 2026-12-13

## Contexto

A home (`web/app/page.tsx`) é a tela de fundação da spec `0001`. As telas existentes só são alcançáveis por URL. O layout raiz (`web/app/layout.tsx`) não tem navegação; cada tela monta o próprio topo e repete o `NotificationBell` (`/explorar`, `/minhas-partidas`, `/partidas/criar`, `/perfil`, detalhe da partida). `/grupos` e `/mensagens` não têm link em lugar nenhum. `/explorar` é rota protegida (`web/proxy.ts`), então o anônimo não ganha Explorar nesta spec (spec `0031`). O detalhe da partida (`app/matches/[id]/match-details-view.tsx`) tem barra de reserva `fixed inset-x-0 bottom-0` e controles absolutos sobre a capa.

## Objetivo

Home real e navegação global (cabeçalho fino + barra inferior no celular; barra superior no desktop) que muda conforme a sessão, com um único sino por tela, e `DESIGN.md` atualizado.

## Não-objetivos

Back-end, API, banco; regras de rota protegida; redesenho do conteúdo das telas; contador de mensagens não lidas; tornar `/explorar` público (spec `0031`); adaptador Stripe.

## Usuários e permissões

Anônimo, jogador e organizador veem a navegação conforme `useAuth().status` (`loading` | `authenticated` | `anonymous`). Nenhuma permissão nova; os links apontam para rotas que o `proxy.ts` e o `AuthProvider` já protegem. Nada de PII na navegação além do que o Perfil já mostra.

## Fluxos e estados

- **Anônimo:** home com "Entrar" e "Criar conta"; navegação com os mesmos dois itens.
- **Logado:** home com "Explorar partidas" e "Minhas partidas"; navegação completa; Grupos, Assinatura (só com a cobrança ligada) e Sair no `/perfil` (celular) ou na barra superior (desktop).
- **Carregando:** esqueleto neutro (logo e espaço dos itens), sem itens de nenhum dos dois estados.
- **Erro de sessão:** `anonymous` silencioso (comportamento existente).
- **Sucesso parcial:** contador do sino falha → sem contador; consulta de assinatura falha → sem link.

## Requisitos

Os requisitos R1–R16 e os critérios de aceite estão em `.specs/0030-global-navigation-home.md` (seções 4 e 6); este plano não os duplica. Mapeamento por fatia na tabela abaixo.

## Contratos de dados

Nenhum dado novo, nenhum endpoint novo. A navegação lê só `useAuth()`, `usePathname()` e, para Assinatura, `fetchSubscription()` (já usado por `SubscriptionLink`).

## Integrações

Nenhuma nova. Falhas das chamadas existentes (sino, assinatura) já degradam sem erro visível (seção "Fluxos").

## Decisões e premissas

- **Decisão (Bruno, 2026-12-13):** barra inferior no celular; itens Explorar, Minhas partidas, Criar partida, Mensagens, Perfil; "Criar partida" central elevado como na tela aprovada; Mensagens substitui Mapa (altera `DESIGN.md`, R16).
- **Decisão:** anônimo sem Explorar até a spec `0031`. Os itens saem de **uma só lista de configuração** (`web/lib/nav-items.ts`), com visibilidade por estado de sessão, para a `0031` habilitar Explorar com uma linha.
- **Decisão:** ponto de corte 768 px (`md:` do Tailwind).
- **Decisão (a confirmar visualmente):** no detalhe da partida (celular) a barra global fica no rodapé e a barra de reserva logo acima, sem cabeçalho fino; no desktop a barra superior não mostra o sino ali.
- **Decisão:** item ativo no celular: `/grupos` e `/assinatura` marcam Perfil; `/mensagens*`, Mensagens; `/matches/*`, Explorar.
- **Decisão:** rótulo "Criar partida" (Bruno).
- **Premissa:** rotas de autenticação (R8) = `/login`, `/cadastro`, `/verifique-seu-email`, `/confirmar-email`, `/esqueci-minha-senha`, `/redefinir-senha`; no detalhe da partida e na edição (`/matches/[id]/editar`) segue R15 (não há spec de edição; a edição não tem a barra de reserva, então recebe a navegação normal). **Impacto:** baixo.
- **Premissa:** ADR 0034 (aceito) registra o padrão "navegação global no layout raiz". **Impacto:** documentação.

## Abordagem

1. Centralizar os itens em `web/lib/nav-items.ts` (rótulo, rota, ícone, visibilidade por sessão, regra de item ativo).
2. `web/components/app-nav.tsx` com **uma única instância** do sino e do alternador de tema. Um `<header>` responsivo (logo, links do desktop com `hidden md:flex`, sino, tema) e uma `<nav>` inferior (`md:hidden`). `display:none` tira a duplicata do DOM acessível; `data-testid` distintos por apresentação. `usePathname` decide a variação (R8, R15) e o item ativo; `useAuth` decide itens e esqueleto.
3. Montar no `app/layout.tsx` dentro do `AuthProvider`; o conteúdo vai num `div` com espaço inferior (`env(safe-area-inset-bottom)` incluso), **sem novo `<main>`** (as páginas já têm o seu).
4. Detalhe da partida: sem cabeçalho fino no celular; no desktop a barra superior sem sino; barra de reserva logo acima da barra global (deslocada pela altura da barra), espaço inferior somando as duas alturas.
5. Remover o `NotificationBell` e os topos próprios de `/explorar`, `/minhas-partidas`, `/partidas/criar`, `/perfil` **na mesma fatia** que monta a navegação (nunca dois sinos). Os links que já existem no conteúdo (`explorar-minhas-partidas-link`, `minhas-partidas-link`, `grupos-link`, `assinatura-link`) **permanecem**, com `data-testid` estáveis.
6. Home nova (`app/page.tsx`).
7. Sair: `/perfil` já tem Grupos, Assinatura e o botão Sair; o trabalho é mudar o destino do Sair para `/` e o Sair (barra superior e Perfil) usa `logoutAndGoHome` (`web/lib/logout-redirect.ts`): `await logout()` e depois navegação completa `window.location.assign('/')`, que vence a corrida contra os redirecionamentos `/login?redirect=` das telas protegidas sem mudar o contrato do `AuthProvider` (desvio da ideia inicial de navegar antes de `logout()`; ver ADR 0034). Atualizar `e2e/login.spec.ts:94-95` e `e2e/password-recovery.spec.ts:186-187` (esperam `/login` após o logout).
8. E2E Playwright e documentação.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
| - | ----- | ---------- | ------ | ------ |
| 1 | Navegação global completa e sem duplicatas: `nav-items.ts`, `app-nav.tsx` (cabeçalho responsivo, barra inferior, esqueleto, item ativo, variação de autenticação, variação do detalhe), montagem no `layout.tsx`, espaçamento do conteúdo, remoção dos sinos/topos das 4 telas, empilhamento no detalhe da partida | R2, R3, R4, R5, R8, R9, R10, R11, R12, R13, R15 | Vitest `web/tests/app-nav.test.tsx` (anônimo, logado, `loading`, item ativo, `/login`, detalhe, `aria-current`, `nav` com `aria-label`); testes existentes revisados (`explorar-location`, `minhas-partidas`, `minhas-partidas-entradas`, `match-details-notification-bell`, `perfil`: sem mudança necessária, só importam helpers e seguem válidos); Playwright `web/e2e/global-navigation.spec.ts` (390×844 e 1280×800: barra inferior x superior, `/login` sem barra, último elemento visível, 1 sino em cada tela, detalhe sem sobreposição) e `notifications.spec.ts`/`notificacoes-email.spec.ts` (sem mudança necessária, os locators do sino seguem únicos); `npm run lint`, `npm run build` | concluída (2026-12-13): lint ok; build ok; Vitest 65 arquivos / 917 testes verdes (41 novos em `app-nav.test.tsx`); Playwright `global-navigation` 9/9 (e 27/27 em 3 repetições), `notifications` 5/5, `notificacoes-email` 2/2. Desvio: rotas de autenticação mantêm a barra superior no desktop (a spec só proíbe a barra inferior) |
| 2 | Home nova e Sair para `/`: `app/page.tsx` por sessão (R1, R14), destino do Sair, Sair da barra superior (navegar antes de `logout()`), Assinatura na barra só com cobrança ligada | R1, R6, R7, R14 | Vitest `page.test.tsx` (com mock de `@/lib/auth-context` e `next/navigation`) e `perfil.test.tsx`; Playwright: home anônima e logada, Sair a partir do Perfil e de outra tela protegida terminam em `/`, `login.spec.ts` e `password-recovery.spec.ts` ajustados, Assinatura só com cobrança ligada | concluída (2026-12-13): lint, build e Vitest (66 arquivos / 929 testes) verdes; Playwright `global-navigation` (23/23 em uma rodada) com home anônima/logada e Sair a partir do Perfil, `/minhas-partidas` e `/grupos` terminando em `/`; `login.spec`/`password-recovery.spec` ajustados para `/`, mas o trecho de logout deles não foi verificado ponta a ponta porque `confirmar-email` falha antes (pré-existente, confirmado na `main` limpa). Sair usa `logoutAndGoHome` |
| 3 | Fechamento: cenários restantes da seção 6 da spec (temas claro/escuro, teclado, contraste), documentação (`DESIGN.md` linha 52, `DESIGN_SYSTEM.md` linha 102, `QA.md` linhas 135 e 217, `TESTING.md`), ADR 0034 | R11, R13, R16 | Playwright `global-navigation.spec.ts` completo; gates 1, 3, 6 e 8 de `QA.md`; checklist manual | concluída (2026-12-13): documentação (`DESIGN.md`, `DESIGN_SYSTEM.md`, `QA.md`, `TESTING.md`) e ADR 0034 (aceito) entregues; resultados dos testes em `QA.md` ("Testes da spec 0030") |

## Arquivos previstos

- `web/lib/nav-items.ts` — lista única de itens (novo)
- `web/e2e/login.spec.ts`, `web/e2e/password-recovery.spec.ts` — destino do Sair passa a `/`
- `web/components/app-nav.tsx` — navegação (novo)
- `web/app/layout.tsx` — monta a navegação e reserva espaço
- `web/app/page.tsx` — home nova
- `web/app/perfil/page.tsx` — links, Sair, remoção do sino
- `web/app/explorar/page.tsx`, `web/app/minhas-partidas/my-matches-view.tsx`, `web/app/partidas/criar/page.tsx` — remoção do sino/topo
- `web/app/matches/[id]/match-details-view.tsx` — empilhamento das barras
- `web/tests/*`, `web/e2e/global-navigation.spec.ts` e ajustes em `web/e2e/notifications.spec.ts`, `web/e2e/notificacoes-email.spec.ts`
- `.docs/DESIGN.md`, `.docs/DESIGN_SYSTEM.md`, `.docs/QA.md`, `.docs/TESTING.md`, `.adrs/0034-navegacao-global-no-layout-raiz.md`, `.specs/README.md`

## Testes

- **Unitário:** Vitest (gate 6) por fatia.
- **Integração:** não se aplica (sem back-end alterado).
- **E2E:** Playwright (regra fixa), `web/e2e/global-navigation.spec.ts`; viewport de celular definido por teste (`test.use({ viewport })`), sem projeto novo; porta via `E2E_WEB_PORT` se a 3000 estiver ocupada.
- **Manual:** checklist de `QA.md` (responsividade, teclado, estados, console, temas, PWA) em 390×844 e 1280×800.

## Riscos e rollback

- **Risco:** testes que dependem do sino/topo antigo. **Mitigação:** fatia 3 os atualiza; o componente `NotificationBell` não muda.
- **Risco:** barra de reserva do detalhe cobre ou é coberta pela barra global. **Mitigação:** fatia 4, testada em 390×844.
- **Risco:** flake conhecida `confirmar-email` na suíte E2E completa (`QA.md`). **Mitigação:** rodar o spec novo e os afetados por arquivo, registrar o resultado.
- **Rollback:** reverter o commit e o redeploy da Vercel; sem migration nem mudança de API.

## Critério de pronto

- [x] R1–R16 atendidos, com as evidências por fatia (ver status das fatias).
- [x] Gates de `QA.md` (1, 3, 6, 8 aplicáveis; 2, 4, 5 sem alteração de back) executados e com a saída real registrada (relatório final).
- [x] Revisão manual do checklist (390×844 e 1280×800, claro/escuro): feita por Bruno em 2026-12-18.
- [x] `DESIGN.md` e demais docs atualizados; ADR 0034 aceito.
- [x] Commit e push via `commit-and-push`, sem atribuição de IA (PR mesclado).

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
| -------- | ------- | ----------- | ----------- |
| Ordem das barras no detalhe da partida (reserva logo acima da global, adotada), a confirmar visualmente | Layout do detalhe | Não | Bruno |
| Aceite da ADR 0034 | Documentação | Não | Bruno (aceito em 2026-12-18) |
