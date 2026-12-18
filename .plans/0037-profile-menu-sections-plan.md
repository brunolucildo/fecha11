# Plano — Menu do perfil com uma tela por seção

- **Status:** pronto para implementar
- **Slug:** 0037-profile-menu-sections
- **Spec:** `.specs/0037-profile-menu-sections.md`
- **Data:** 2026-12-18

## Reconciliação (2026-12-18)

Ajustes após a revisão do Advisor; as decisões anteriores seguem valendo, salvo onde indicado. Cada item aponta onde o plano mudou.

1. **Fatia 1 — helper E2E:** `waitForPerfilLoaded` (`profile-preferences.spec.ts` ~74-81) é dividido já na fatia 1 em `waitForDadosLoaded` e `waitForPreferenciasLoaded`; do contrário o teste de preferências (~137-168) quebraria quando o formulário de dados sair de `/perfil`.
2. **Fatia 2 — `global-navigation.spec.ts`:** o ajuste do caso "R12 da spec 0030" (~313: `perfil-preferencias-form` → `perfil-display-name`) vem para a fatia 2, pois é nela que o formulário de preferências sai de `/perfil`. Retirado da fatia 5.
3. **Fatia 3 — `profile-photo.spec.ts`:** o teste "a escalação do detalhe mostra a foto do confirmado" (~256-265) passa a fazer `goto("/perfil/foto")` antes de usar `perfil-foto-input`/`perfil-foto-status`. A frase "Os testes de escalação não mudam" foi removida.
4. **D2 — contrato do hook** registrado (ver D2).
5. **Nome passado à foto:** regra de hoje, `headerName = fullName ?? email.split("@")[0]` (`page.tsx` ~600-601), não `fullName ?? e-mail`.
6. **Erro de leitura em `/perfil/foto`:** testid **novo** `perfil-foto-load-error` (`perfil-foto-error` já é o erro de envio, `profile-photo-section.tsx:171`). Substitui o `perfil-foto-error` de D5; acréscimo de UI para o relatório.
7. **Menu:** UM `<nav aria-label="Menu do perfil">` com dois blocos (`<h2>` + `<ul>`), "Minha conta" e "Atalhos" (D6 reescrita; não são dois `nav`). Rótulos "Meus grupos" e "Explorar partidas" mantidos (testids e destinos iguais) — decisão de menor risco, para Bruno.
8. **`hideTitle` e acessibilidade (D3):** sem `aria-labelledby` órfão (hoje `profile-photo-section.tsx:95` aponta para `perfil-foto-title`, que `hideTitle` remove). O nome acessível aponta para o id do `h1` da tela ou fica sem nome.
9. **Perguntas abertas:** acrescentadas duas (link "Completar perfil" e estatísticas/medalhas/avaliações), ambas não bloqueantes.
10. **Migração de `perfil.test.tsx`:** casos 4–6 (~230-277) viram "erro de leitura sem formulário"; redirects de anônimo especificados (ver "Testes (alterar)").
11. **E2E na fatia 5:** incluídos `match-reviews.spec.ts` e os que só fazem login e conferem a URL `/perfil` (lista em "Verdes sem mudança esperada").

## Contexto

`/perfil` (`web/app/perfil/page.tsx`, 1080 linhas, client component) empilha: cabeçalho (avatar, nome, e-mail), um `<nav aria-label="Atalhos da conta">` com sete atalhos (`Shortcut`: Minhas partidas, Criar partida, Meus grupos, Mensagens, Explorar partidas, `SubscriptionShortcut` condicional, Trocar senha), a seção "Foto de perfil" (`ProfilePhotoSection`), os formulários "Dados pessoais" e "Preferências esportivas" (cada um com leitura, estado, `dirty`, Salvar/Cancelar) e, numa segunda coluna, `PlayerStatistics`, `Badges` e `ReceivedReviews`; no fim, "Sair" (`logout-button`) e "Detalhes da conta" (`perfil-id`). No celular a pessoa rola uma página longa. `/perfil/senha` já é uma subrota com botão de volta e serve de modelo (proteção de rota no cliente com `router.replace("/login?redirect=/perfil/senha")`; `proxy.ts` já protege `/perfil` e `/perfil/:path*`).

Mapa do código lido (`web/app/perfil/page.tsx`):

- Linhas 58–113: tipos `ProfileData`, `PreferencesData`, `FetchState`, `FormSubmitState`, campos dos formulários. 115–160: mensagens e rótulos (`NETWORK_ERROR_MESSAGE`, `LOAD_ERROR_MESSAGE`, `GENERIC_VALIDATION_MESSAGE`, `SPORT_CATEGORIES`…). 162–214: auxiliares (`toProfileFormFields`, `toPreferencesFormFields`, `toggleValue`, `parseOptionalInt`, `emptyToNull`, `extractValidationMessages`).
- 216–275: `Shortcut` e `SubscriptionShortcut`. 277–322: `OptionGroup`/`OptionPill` (só preferências).
- 324–426: estado e efeitos: redirecionamento anônimo (`/login?redirect=/perfil`, ignorado durante logout explícito via `isLoggingOutRef`), `useCepAutofill`, e **um único `useEffect`** que lê `GET /api/v1/me/profile` e `GET /api/v1/me/preferences`.
- 428–575: `handleLogout`, handlers e `PUT` dos dois formulários. 577–601: "Carregando…" enquanto não autenticado; `dirty`; `headerName`.
- 603–1077: JSX (cabeçalho `perfil-card`/`perfil-header-avatar`, atalhos, foto, formulários, coluna de estatísticas/emblemas/avaliações, Sair e Detalhes).

## Objetivo

`/perfil` curto: cabeçalho + menu único agrupado ("Minha conta" e "Atalhos") + Sair + Detalhes da conta; Foto, Dados pessoais e Preferências esportivas passam a viver em `/perfil/foto`, `/perfil/dados` e `/perfil/preferencias`, cada uma com `<h1>` e Voltar, sem mudança de comportamento, API, validação ou testid dos formulários e da foto.

## Não-objetivos

- Mudar campos, máscaras, validações, mensagens ou chamadas de API dos formulários e da foto (só mudam de lugar).
- Mudar a navegação global (`app-nav`, `lib/nav-items.ts`), `proxy.ts` ou o back-end.
- Mexer em `/perfil/senha` (continua com o "Voltar para o perfil" próprio e seus testids), em `SubscriptionLink` (`components/subscription-link.tsx`, duplicata só usada por `tests/subscription.test.tsx`), em `PlayerStatistics`, `Badges` e `ReceivedReviews`.
- Excluir conta, notificações, novas preferências, painel lateral no desktop, confirmação ao sair com alterações não salvas.

## Usuários e permissões

Qualquer usuário logado. Rota protegida em duas camadas, como hoje: `proxy.ts` (presença do cookie `fecha11_refresh`, já cobre `/perfil/:path*`, **sem alteração**) e redirecionamento de cliente por tela quando `auth.status === "anonymous"` para `/login?redirect=<própria rota>`. Sem PII nova; os dados pessoais seguem sem `console.*` em nenhum caminho (`.docs/SECURITY.md`).

## Fluxos e estados

- **Caminho feliz:** `/perfil` → "Dados pessoais" → edita → Salvar → mensagem de sucesso (permanece na tela) → Voltar → `/perfil`. Idem preferências. Foto: envia/troca/remove em `/perfil/foto` → Voltar → avatar do cabeçalho com a foto nova.
- **Carregando:** cada subtela mostra "Carregando…" enquanto a sessão não está autenticada **e** enquanto a leitura do seu dado não termina; `/perfil` mostra o menu sem esperar a leitura (só o cabeçalho espera o nome; sem nome mostra "Perfil" e o início do e-mail, como hoje).
- **Erro de leitura:** alerta atual (`perfil-dados-error`, `perfil-preferencias-error`) sem formulário; sem botão "tentar de novo" (não existe hoje, não é criado). Na tela da foto, erro de leitura do perfil mostra o mesmo alerta (`perfil-dados-error` não serve: ver decisão D5).
- **Anônimo:** subtela redireciona para `/login?redirect=<rota>`; sem sessão resolvida, não mostra conteúdo.
- **Cancelar/retry:** `perfil-dados-cancel` e `perfil-preferencias-cancel` restauram os valores salvos (sem novo GET); Voltar descarta alterações não salvas, sem confirmação.
- **Logout:** continua só em `/perfil` (`logout-button`, `isLoggingOutRef` permanece na página, pois só ela o usa); o "Sair" da barra global nas subtelas já usa recarga completa (`logoutAndGoHome`), sem corrida com o redirecionamento.

## Requisitos

| ID  | Requisito                                                                                                                                                                                                      | Prioridade | Critério de aceite (resumo)                                                                                            |
| --- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------- | ---------------------------------------------------------------------------------------------------------------------- |
| R1  | `/perfil` = cabeçalho + menu agrupado + Sair + Detalhes; sem foto, dados, preferências; sem `GET /me/preferences`                                                                                              | Must       | Sem `perfil-dados-form`, `perfil-foto-section`, `perfil-preferencias-form`; nenhuma chamada a `/api/v1/me/preferences` |
| R2  | "Minha conta": Foto, Dados, Preferências, Trocar senha e Assinatura (só com cobrança ligada)                                                                                                                   | Must       | Cobrança desligada: sem `assinatura-link`; ligada: presente                                                            |
| R3  | "Atalhos": Minhas partidas, Criar partida, Grupos, Mensagens, Explorar, com os testids atuais                                                                                                                  | Must       | `minhas-partidas-link`, `criar-partida-link`, `grupos-link`, `mensagens-link`, `explorar-link` com os mesmos `href`    |
| R4  | `/perfil/foto` com a seção completa; avatar do cabeçalho reflete a mudança ao voltar                                                                                                                           | Must       | Envia foto, volta, `perfil-header-avatar` tem o `src` novo                                                             |
| R5  | `/perfil/dados` e `/perfil/preferencias` com os formulários atuais, mesmos testids, API e mensagens                                                                                                            | Must       | Mesmos asserts dos testes atuais, só em outra rota                                                                     |
| R6  | Cada tela nova: `<h1>` + link Voltar (`perfil-voltar-link`) antes do conteúdo; menu com `<nav>` nomeado, `<h2>` por grupo e itens ≥ 44 px                                                                      | Must       | Voltar leva a `/perfil`; foco visível; `min-h-14` (56 px) nos itens; `h1`/`h2`/`nav` por `getByRole`                   |
| R7  | Novas rotas exigem login; sessão anônima redireciona para `/login?redirect=<rota>`                                                                                                                             | Must       | `proxy-protected-routes` cobre as três rotas; cada tela chama `router.replace("/login?redirect=…")`                    |
| R8  | Carregando e erro de leitura em cada tela nova; sem conteúdo enquanto não autenticado                                                                                                                          | Must       | `perfil-dados-error`/`perfil-preferencias-error` sem formulário; "Carregando…" antes da sessão                         |
| R9  | Cabeçalho com o nome em até duas linhas e releitura de nome/`photoUrl` ao montar                                                                                                                               | Should     | `line-clamp-2` (sem `truncate`) no `h1`; remontar `/perfil` com `photoUrl` novo mostra o avatar novo; captura 390 px   |
| R10 | Testids preservados (`perfil-dados-*`, `perfil-preferencias-*`, `perfil-foto-*`, `perfil-header-avatar`, `perfil-card`, `perfil-display-name`, `perfil-email`, `logout-button`, `perfil-id`) e únicos por tela | Must       | Só falham os testes que assumiam tudo em `/perfil`; cada alteração com justificativa (seção "Arquivos previstos")      |
| R11 | Item "Perfil" da navegação global ativo em `/perfil` e nas três telas novas                                                                                                                                    | Must       | `app-nav.test.tsx` cobre `/perfil/foto`, `/perfil/dados`, `/perfil/preferencias` (sem mudar `lib/nav-items.ts`)        |

## Contratos de dados

Nenhum novo. `GET`/`PUT /api/v1/me/profile`, `GET`/`PUT /api/v1/me/preferences`, `PUT`/`DELETE` da foto (`lib/profile-photo.ts`) e `GET /api/v1/me/subscription` (`fetchSubscription`) permanecem iguais. PII (telefone, endereço, nascimento, foto) continua fora de logs.

## Integrações

Nenhuma nova. Todas as chamadas continuam por `apiFetch` (`lib/session.ts`).

## Decisões e premissas

- **Premissa (registrada a pedido):** a mudança é **só front-end**. Nenhum endpoint, migration, contrato, `proxy.ts`, `lib/nav-items.ts` ou documento de API é alterado. Reversível com `git revert`.
- **D1 — onde ficam os componentes extraídos:** em `web/components/`, ao lado de `profile-photo-section.tsx` (que já mora lá) e não dentro de `web/app/perfil/…`, para as páginas ficarem finas e os testes de componente importarem de `@/components/…` como já fazem:
  - `web/components/profile-subpage.tsx` — `ProfileSubpage({ title, route, children })`: `useAuth`, redirecionamento de cliente para `/login?redirect=${route}`, `PageShell` (`width="default"`), link Voltar `perfil-voltar-link` (`href="/perfil"`, ícone `ChevronLeft`, `h-11`, mesmas classes de `AuthLinkButton`) **antes** do `<h1 className="headline text-[38px] md:text-5xl">`, "Carregando…" enquanto `auth.status !== "authenticated"`.
  - `web/components/profile-personal-data-form.tsx` — `PersonalDataForm` (formulário "Dados pessoais": campos, `useCepAutofill`, `dirty`, Salvar/Cancelar, `PUT`).
  - `web/components/profile-preferences-form.tsx` — `PreferencesForm` (formulário "Preferências esportivas": leitura própria, `OptionGroup`, `OptionPill`, listas de rótulos, `PUT`).
  - `web/components/profile-menu.tsx` — `ProfileMenu` (`Shortcut`, `SubscriptionShortcut`, dois grupos).
  - Páginas: `web/app/perfil/foto/page.tsx`, `web/app/perfil/dados/page.tsx`, `web/app/perfil/preferencias/page.tsx` (cada uma só compõe `ProfileSubpage` + componente).
- **D2 — leitura compartilhada de perfil:** hook `useMeProfile()` em `web/lib/use-me-profile.ts`, que concentra o `GET /api/v1/me/profile` hoje no `useEffect` único (mesma lógica de `cancelled`, `FetchState`) e devolve `{ state, setProfile }`. Usado por `/perfil` (cabeçalho, R9), `PersonalDataForm` e `/perfil/foto`. Tipos (`ProfileData`, `FetchState`, `FormSubmitState`), mensagens (`NETWORK_ERROR_MESSAGE`, `LOAD_ERROR_MESSAGE`, `GENERIC_VALIDATION_MESSAGE`) e `extractValidationMessages` vão para `web/lib/me-profile.ts` (usados pelos dois formulários e pelo hook) — **mover, não copiar**. Preferências **não** ganham hook: só uma tela lê, então `PreferencesForm` faz a própria leitura. O hook só dispara com `auth.status === "authenticated"` e, ao remontar a página, lê de novo (é isso que garante R9: `photoUrl` e nome frescos ao voltar; o Next não guarda cache de `apiFetch`).
  - **Contrato do hook (reconciliação):** (a) `setProfile` aceita valor **ou função** (`setProfile(data)` e `setProfile((prev) => …)`; a foto usa atualização funcional); (b) o efeito depende **só** de `[auth.status]` — o teste "Cancelar sem novo GET" (`perfil.test.tsx` ~371-386) exige que nenhum outro estado dispare nova leitura; (c) `PersonalDataForm` renderiza um **corpo interno** só quando `state.status === "loaded"`, com `useState(() => toProfileFormFields(data))` e **sem** efeito de sincronização; (d) `PUT` com sucesso chama `setProfile(data)` e `setFields(toProfileFormFields(data))`; (e) conferir que o lint de `react-hooks` não reclama (nenhum `setState` síncrono em efeito, dependências completas); (f) `useCepAutofill` montado só após a carga é inofensivo (`use-cep-autofill.ts` ~39-52).
- **D3 — título duplicado:** o `<h1>` da subtela é o nome da seção; por isso os formulários extraídos **não** levam `SectionTitle`. `ProfilePhotoSection` ganha a prop opcional `hideTitle` (padrão `false`, mantém os testes atuais): com ela não renderiza o `<h2 id="perfil-foto-title">` **e** o `aria-labelledby="perfil-foto-title"` da `<section>` (hoje `profile-photo-section.tsx:95`) deixa de existir (sem referência órfã): o nome acessível aponta por `aria-labelledby` para o id do `h1` da tela (`ProfileSubpage` expõe esse id) ou a `<section>` fica sem nome (`perfil-foto-section` permanece). `/perfil/foto` usa `hideTitle`.
- **D4 — `/perfil` mantém `PlayerStatistics`, `Badges` e `ReceivedReviews`** (ver divergência na seção "Perguntas abertas"): ficam depois do menu, em grade `md:grid-cols-2` (estatísticas + emblemas | avaliações recebidas), sem mudança nos componentes. Reversível; confirmada pelas capturas.
- **D5 — erro de leitura na tela da foto:** `/perfil/foto` mostra `FormAlert data-testid="perfil-foto-load-error"` com `LOAD_ERROR_MESSAGE` quando a leitura do perfil falha (não reaproveita `perfil-dados-error`, para o testid seguir único por tela; **não** usa `perfil-foto-error`, que já é o erro de envio em `profile-photo-section.tsx:171`). Hoje esse caso simplesmente esconde a seção; o spec (R8) pede o alerta para perfil e preferências, e o único ajuste é tornar o erro visível na tela que passou a depender só dele. Registrar no relatório.
- **D6 — rótulos e testids do menu:** mantêm-se os textos atuais ("Minhas partidas", "Criar partida", "Meus grupos", "Mensagens", "Explorar partidas", "Trocar senha", "Assinatura de organizador") e os testids atuais; itens novos: "Foto de perfil" (`perfil-foto-link`, ícone `Camera`), "Dados pessoais" (`perfil-dados-link`, `UserRound`), "Preferências esportivas" (`perfil-preferencias-link`, `SlidersHorizontal`). Estrutura: **um único** `<nav aria-label="Menu do perfil">` com dois blocos, cada um com `<h2>` (`SectionTitle`) + `<ul class="grid gap-3 sm:grid-cols-2">`: "Minha conta" (`perfil-menu-conta`) e "Atalhos" (`perfil-menu-atalhos`) — não dois `nav`. Rótulos "Meus grupos" e "Explorar partidas" mantidos (menor risco; a spec diz "Grupos"/"Explorar"; para Bruno decidir). Alvo de toque: `Shortcut` já tem `min-h-14` (56 px ≥ 44), mantido e verificado em teste.
- **D7 — cabeçalho (R9):** `h1` troca `truncate` por `line-clamp-2 break-words`; o contêiner já tem `min-w-0`. `perfil-email` mantém `truncate`.
- **D8 — ordem das fatias:** segue a sugestão (Dados → Preferências → Foto → menu → fechamento). Motivo: cada fatia move uma seção inteira e seus testes mantendo `/perfil` funcional; para a seção movida continuar **alcançável** (e o E2E poder navegar até ela) a fatia acrescenta um `Shortcut` provisório na lista de atalhos atual, e a fatia 4 o substitui pelo menu final. A criação de `ProfileSubpage`, `use-me-profile.ts` e `me-profile.ts` na fatia 1 evita retrabalho nas seguintes. A fatia 3 (foto) vem depois das duas de formulário porque é a única que depende da releitura do cabeçalho (R9) e do `hideTitle`.
- **Dúvida em aberto:** nenhuma bloqueante (ver "Perguntas abertas"); as premissas da spec §11 valem (rotas em português; mesma estrutura no desktop; Voltar descarta sem confirmar; sem protótipo da tela Perfil).

## Abordagem

1. Fatia 1: criar `lib/me-profile.ts`, `lib/use-me-profile.ts`, `components/profile-subpage.tsx`; mover o formulário de dados para `PersonalDataForm`; criar `/perfil/dados`; remover o formulário e a leitura do perfil-para-formulário de `/perfil` (o cabeçalho passa a usar `useMeProfile`); `Shortcut` provisório "Dados pessoais". Migrar da suíte `perfil.test.tsx` os testes de dados pessoais para `tests/perfil-dados.test.tsx`; E2E de dados.
2. Fatia 2: mover preferências para `PreferencesForm` e `/perfil/preferencias`; remover de `/perfil` a leitura e o estado de preferências (R1); atalho provisório; migrar testes e E2E.
3. Fatia 3: `/perfil/foto` com `ProfilePhotoSection hideTitle` (+ erro de leitura, D5); remover a seção de `/perfil`; atalho provisório; E2E da foto com ida e volta (R4/R9); o `line-clamp-2` do cabeçalho fica na fatia 4.
4. Fatia 4: `ProfileMenu` com os dois grupos e a limpeza final de `perfil/page.tsx` (só cabeçalho, menu, estatísticas/emblemas/avaliações, Sair, Detalhes); nome em até duas linhas; testes de menu.
5. Fatia 5: `proxy-protected-routes`, `app-nav`, `global-navigation.spec.ts` (R12), E2E restantes e `password-recovery.spec.ts`, docs, capturas e gates.

## Fatias de implementação

Cada fatia termina com a suíte verde (`npx vitest run` dos arquivos afetados e o Playwright dos E2E tocados, `--workers=1`); `lint`/`tsc` completos no fim de cada fatia que cria arquivos.

| #   | Fatia                                                                                                                                                 | Requisitos                                 | Testes                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         | Status   |
| --- | ----------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------ | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------- |
| 1   | Extrair "Dados pessoais" → `/perfil/dados`; `useMeProfile`, `ProfileSubpage`; remover de `/perfil` (atalho provisório)                                | R5, R6, R7, R8, R10 (dados)                | Vitest: novo `tests/perfil-dados.test.tsx` (testes de dados migrados de `perfil.test.tsx` + Voltar/`h1`, redirect anônimo, erro de leitura) e `tests/profile-subpage.test.tsx`; `perfil.test.tsx` reduzido; `minhas-partidas-entradas.test.tsx` verde. Playwright: `profile-preferences.spec.ts` (testes de dados em `/perfil/dados`; helper dividido em `waitForDadosLoaded`/`waitForPreferenciasLoaded`)                                                                                                                                                                                     | concluída (2026-12-18): Vitest 89 arquivos / 1227 testes verdes; lint e `tsc` limpos; `npm run build` ok; Playwright `profile-preferences` 5 aprovados (3 de dados em `/perfil/dados`, navegação ida e volta, anônimo → login com redirect) |
| 2   | Extrair "Preferências esportivas" → `/perfil/preferencias`; `/perfil` deixa de ler preferências                                                       | R1 (parcial), R5, R6, R7, R8, R10          | Vitest: novo `tests/perfil-preferencias.test.tsx` (migrados + Voltar/`h1`/redirect/erro) e `perfil.test.tsx` afirmando que `/perfil` não chama `GET /me/preferences`; Playwright: `profile-preferences.spec.ts` (testes de preferências em `/perfil/preferencias`) e `global-navigation.spec.ts` (R12: espera `perfil-display-name`)                                                                                                                                                                                                                                                           | concluída (2026-12-18): Vitest 90 arquivos / 1233 testes verdes; lint e `tsc` limpos; `npm run build` ok; Playwright `profile-preferences` + `global-navigation` 34 aprovados; `/perfil` não lê mais `GET /me/preferences` |
| 3   | Extrair "Foto de perfil" → `/perfil/foto` (+ `hideTitle`, erro de leitura); cabeçalho relê `photoUrl`                                                 | R4, R6, R7, R8, R9 (releitura), R10 (foto) | Vitest: `profile-photo-section.test.tsx` (+ caso `hideTitle`), novo `tests/perfil-foto-page.test.tsx` (Voltar, `h1`, redirect, erro `perfil-foto-load-error`, `onChange` atualiza o avatar da página) e `perfil.test.tsx` (remontar com `photoUrl` novo → avatar novo). Playwright: `profile-photo.spec.ts` (fluxo em `/perfil/foto` + volta com avatar do cabeçalho; teste de escalação com `goto("/perfil/foto")`)                                                                                                                                                                           | pendente |
| 4   | Menu agrupado em `/perfil` (Minha conta/Atalhos), `<nav>`/`<h2>`, testids, alvos 44 px, Assinatura condicional; cabeçalho com nome em até duas linhas | R1, R2, R3, R6, R9, R10                    | Vitest: `perfil.test.tsx` (menu: um `nav` "Menu do perfil" com dois `h2`, itens e `href`, testids novos, `min-h-14`, cabeçalho `line-clamp-2`, Sair, `perfil-id`, sem formulários) e `tests/subscription.test.tsx`/novo caso de `ProfileMenu` com cobrança ligada/desligada (fetch de assinatura mockado); `minhas-partidas-entradas.test.tsx` verde. Playwright: `my-matches`, `match-creation`, `match-details`, `organizer-subscription` (atalhos por testid) verdes                                                                                                                        | pendente |
| 5   | Proxy, navegação, E2E restantes, docs, capturas e gates                                                                                               | R7, R11, R10, R6, R9                       | Vitest: `proxy-protected-routes.test.ts` (+3 rotas), `app-nav.test.tsx` (+subrotas); Playwright: `password-recovery.spec.ts`, `login.spec.ts`, `player-statistics`, `achievement-badges`, `match-reviews` e os demais E2E que só fazem login e conferem a URL `/perfil` (`direct-messages`, `friend-groups*`, `notifications`, `push-notifications`) — o ajuste de `global-navigation.spec.ts` (R12) já foi feito na fatia 2; capturas 390×844 e 1280×800 de `/perfil`, `/perfil/foto`, `/perfil/dados`, `/perfil/preferencias`; `lint`, `tsc --noEmit`, `vitest` completo, `prettier --check` | pendente |

### Detalhe das fatias

**Fatia 1 — Dados pessoais.** (E2E: dividir já `waitForPerfilLoaded` em `waitForDadosLoaded` e `waitForPreferenciasLoaded`; contrato de `PersonalDataForm`/hook em D2.) Criar `web/lib/me-profile.ts` (tipos e mensagens movidos do `page.tsx`), `web/lib/use-me-profile.ts`, `web/components/profile-subpage.tsx`, `web/components/profile-personal-data-form.tsx` (move `ProfileFormFields`, `toProfileFormFields`, `emptyToNull`, `updateProfileField`, `handleProfileCancel`, `handleProfileSubmit`, `useCepAutofill`, `profileDirty` e o JSX da seção, **sem** `SectionTitle`) e `web/app/perfil/dados/page.tsx` (`<ProfileSubpage title="Dados pessoais" route="/perfil/dados"><PersonalDataForm/></ProfileSubpage>`). Em `perfil/page.tsx`: remover estado/handlers/JSX de dados; o cabeçalho usa `useMeProfile`; o efeito de leitura mantém só `GET /me/preferences` (sai na fatia 2); acrescentar `Shortcut href="/perfil/dados" testId="perfil-dados-link"` na lista atual. Ajustar o comentário de cabeçalho do arquivo. `PersonalDataForm` mostra "Carregando…", `perfil-dados-error` (leitura) ou o formulário.

**Fatia 2 — Preferências.** `web/components/profile-preferences-form.tsx` leva `PreferencesData`, `PreferencesFormFields`, listas e rótulos (`SPORT_CATEGORIES`…), `toPreferencesFormFields`, `toggleValue`, `parseOptionalInt`, `OptionGroup`, `OptionPill`, handlers, `dirty` e a leitura. `web/app/perfil/preferencias/page.tsx`. Em `perfil/page.tsx` remove-se tudo de preferências e a leitura (R1), e o `useEffect` de leitura some (substituído pelo hook). Atalho provisório `perfil-preferencias-link`. Ajustar `global-navigation.spec.ts` (~313, caso "R12 da spec 0030"): esperar `perfil-display-name` em vez de `perfil-preferencias-form`.

**Fatia 3 — Foto.** `web/app/perfil/foto/page.tsx`: `ProfileSubpage` + `useMeProfile`; com perfil carregado renderiza `ProfilePhotoSection hideTitle name={headerName} photoUrl onChange={(u) => setProfile((prev) => …)}` (mesma atualização otimista de hoje, funcional), com `headerName = fullName ?? email.split("@")[0]` (regra atual, `page.tsx` ~600-601); `loading` → "Carregando…"; `error` → `perfil-foto-load-error`. Ajustar `profile-photo.spec.ts` (~256-265) com `goto("/perfil/foto")`. Remover de `perfil/page.tsx` a seção e o `onChange`; atalho provisório `perfil-foto-link`. R9 (releitura): coberta por teste de remontagem de `/perfil` com o `GET` devolvendo `photoUrl`.

**Fatia 4 — Menu final.** `web/components/profile-menu.tsx` (leva `Shortcut` e `SubscriptionShortcut` de `perfil/page.tsx`, sem alteração de lógica), com `<h2>` via `SectionTitle`. `perfil/page.tsx` fica: efeito de redirecionamento, `handleLogout`/`isLoggingOutRef`, cabeçalho (`line-clamp-2`), `<ProfileMenu/>`, grade de estatísticas/emblemas/avaliações, Sair e Detalhes (blocos copiados sem mudança). Remove os atalhos provisórios.

**Fatia 5 — Fechamento.** Itens abaixo em "Arquivos previstos"; docs; capturas (script avulso Playwright no scratchpad, fora do repositório, como na 0036), incluindo nome longo em 390 px (R9) e foco por Tab no menu.

## Arquivos previstos

**Produção (criar):**

- `web/lib/me-profile.ts` — tipos `ProfileData`/`FetchState`/`FormSubmitState`, mensagens de erro, `extractValidationMessages`.
- `web/lib/use-me-profile.ts` — hook `useMeProfile` (D2).
- `web/components/profile-subpage.tsx` — casca das subtelas (Voltar, `h1`, sessão).
- `web/components/profile-personal-data-form.tsx`, `web/components/profile-preferences-form.tsx`, `web/components/profile-menu.tsx`.
- `web/app/perfil/dados/page.tsx`, `web/app/perfil/preferencias/page.tsx`, `web/app/perfil/foto/page.tsx`.

**Produção (alterar):**

- `web/app/perfil/page.tsx` — reduzido a cabeçalho, menu, estatísticas/emblemas/avaliações, Sair, Detalhes.
- `web/components/profile-photo-section.tsx` — prop `hideTitle` (D3) e comentário (`/perfil` → `/perfil/foto`).

**Testes (criar):**

- `web/tests/perfil-dados.test.tsx` — destino dos testes de dados pessoais (carga, `PUT`, 400, rede, Cancelar, PII em console) + Voltar, `h1`, redirect, erro de leitura.
- `web/tests/perfil-preferencias.test.tsx` — destino dos testes de preferências (carga, desmarcar/marcar, 400) + Voltar, `h1`, redirect, erro de leitura.
- `web/tests/perfil-foto-page.test.tsx` — `/perfil/foto`: `h1`, Voltar, redirect, carregando, erro, avatar atualiza ao trocar.
- `web/tests/profile-subpage.test.tsx` — `ProfileSubpage` isolado (redirect com a rota recebida, "Carregando…", ordem Voltar → `h1`).

**Testes (alterar) e justificativa:**

- `web/tests/perfil.test.tsx` (495 linhas) — assumia dados e preferências em `/perfil` (`renderLoaded` espera `perfil-preferencias-form`; 13 dos 15 casos tratam de formulários). Os casos de formulário migram (nada é apagado); os casos 4–6 (~230-277, "uma seção não trava a outra") viram "erro de leitura sem formulário" em cada nova suíte — a garantia de independência entre seções deixa de existir **por construção** (cada tela lê só o seu dado); ficam: Sair (2 casos), cabeçalho (`perfil-display-name`, `perfil-email`, `perfil-header-avatar`), menu, ausência de formulários/foto e de `GET /me/preferences`, remontagem com `photoUrl` novo (R9). `renderLoaded` passa a esperar só `perfil-display-name`.
- `web/tests/profile-photo-section.test.tsx` — só o caso novo de `hideTitle`; o resto não muda (testa o componente isolado).
- `web/tests/proxy-protected-routes.test.ts` — nova `describe` "proxy: subrotas de /perfil (spec 0037)": anônimo em `/perfil/foto`, `/perfil/dados`, `/perfil/preferencias` redireciona para `/login?redirect=<rota>`; com cookie passa; `config.matcher` contém `/perfil/:path*` (R7).
- `web/tests/app-nav.test.tsx` — novo `it.each` com as três rotas novas (e `/perfil/senha`) afirmando `aria-current="page"` em `nav-bottom-item-perfil` e `nav-top-item-perfil` (R11); sem mudança de `lib/nav-items.ts`.
- `web/tests/minhas-partidas-entradas.test.tsx` e `web/tests/subscription.test.tsx` — **sem mudança esperada** (o primeiro só vê o link `minhas-partidas-link`, que continua; o segundo usa `SubscriptionLink`, intocado); rodam em cada fatia.
- **Redirect de anônimo (migração):** testes de componente esperam `router.replace("/login?redirect=/perfil/dados")` (sem codificar; idem `/perfil/foto`, `/perfil/preferencias`); os E2E de anônimo esperam `/login?redirect=%2Fperfil%2Fdados`. O teste "anônimo sem conteúdo e sem fetch" cobre as três telas.
- `web/e2e/profile-preferences.spec.ts` — `loginViaUi` cai em `/perfil` e `waitForPerfilLoaded` (~74-81) espera os dois formulários ali; é dividido na fatia 1 em `waitForDadosLoaded` e `waitForPreferenciasLoaded` (o teste de preferências ~137-168 não pode depender do formulário de dados). Passa a: testes de dados navegam a `/perfil/dados` (um deles pelo clique em `perfil-dados-link`, cobrindo o menu e o Voltar `perfil-voltar-link`), os de preferências a `/perfil/preferencias`; `page.reload()` recarrega a própria subtela; novo caso: anônimo em `/perfil/dados` vai a `/login?redirect=%2Fperfil%2Fdados` (R7).
- `web/e2e/profile-photo.spec.ts` — o teste da linha 138 usa `perfil-foto-*` e `perfil-header-avatar` logo após o login em `/perfil`. Passa a: clicar `perfil-foto-link`, fazer o fluxo em `/perfil/foto`, tirar o assert de `perfil-header-avatar` dali e, depois de Voltar (`perfil-voltar-link`), assertar o `src` do cabeçalho (R4/R9); `page.reload()` em `/perfil/foto`. O teste "a escalação do detalhe mostra a foto do confirmado" (~256-265) faz `goto("/perfil/foto")` antes de usar `perfil-foto-input`/`perfil-foto-status`.
- `web/e2e/password-recovery.spec.ts` — `trocar-senha-link` continua em `/perfil` (grupo "Minha conta"), `perfil-email` e `logout-button` também; o spec lista este E2E, mas a leitura indica que **nada quebra**: rodar e só alterar se o layout novo exigir (ex.: rolar até o link). Registrar o resultado.
- `web/e2e/global-navigation.spec.ts` — o caso "em página longa (/perfil) o último elemento fica acima da barra inferior (R12)" (linha ~313) espera `perfil-preferencias-form` como sinal de página carregada. Passa a esperar `perfil-display-name`, **na fatia 2** (é quando o formulário sai de `/perfil`) (e o assert de geometria segue valendo para o novo último filho de `<main>`: o bloco Sair/Detalhes). Divergência da spec (§7.5 diz que os demais só usam `/perfil` para login).
- Verdes sem mudança esperada (rodar): `login.spec.ts` (`perfil-email`, `logout-button`), `my-matches.spec.ts`, `match-creation.spec.ts`, `match-details.spec.ts`, `match-discovery-filters.spec.ts`, `match-listing.spec.ts`, `match-series.spec.ts`, `match-occurrence-edit.spec.ts`, `organizer-subscription.spec.ts` (`assinatura-link`), `player-statistics.spec.ts`, `achievement-badges.spec.ts`, `organizer-reservations-layout.spec.ts`, `match-reviews.spec.ts`, e os que só fazem login e checam a URL `/perfil`: `direct-messages`, `friend-groups*`, `notifications`, `push-notifications` (todos rodam na fatia 5).

**Docs:**

- `.docs/DESIGN_SYSTEM.md` — novo padrão "menu de conta agrupado + subtela com Voltar" (`ProfileMenu`, `ProfileSubpage`, `min-h-14`) e ajuste do parágrafo da seção "Foto de perfil" (`/perfil` → `/perfil/foto`).
- `.docs/DESIGN.md` — estrutura de telas do perfil, se descrita (a linha da navegação global menciona links em `/perfil`; ajustar só se ficar incorreta).
- `.specs/0037-profile-menu-sections.md` — status `implementada` e a linha de refinamento (D5 e a decisão sobre estatísticas/emblemas/avaliações); `.docs/AGENTS.md`/`ROADMAP.md` só se a sincronização de status for pedida (fora desta implementação).

## Testes

- **Vitest (componente):** como acima; mocks no mesmo padrão de `perfil.test.tsx` (`next/navigation`, `@/lib/auth-context`, `fetch` roteado por `"<METHOD> <path>"`). Casos novos mínimos por tela: `h1` por `getByRole("heading", { level: 1 })`, `perfil-voltar-link` com `href="/perfil"` e antes do `h1` na ordem do DOM, `router.replace("/login?redirect=<rota>")` com `auth.status` anônimo e nenhum conteúdo, "Carregando…", erro de leitura sem formulário.
- **Menu:** `getByRole("navigation", { name: "Minha conta" })`/`"Atalhos"`, `h2` de cada grupo, `href` de cada item, testids novos, `min-h-14`; com `fetchSubscription` mockado: `assinatura-link` só com `enabled: true`.
- **E2E (Playwright, `--workers=1`):** fluxos de dados, preferências, foto (ida e volta), troca de senha, redirecionamento anônimo, R12 de `global-navigation`.
- **Manual/capturas (viewport, não página inteira):** 390×844 e 1280×800 de `/perfil`, `/perfil/foto`, `/perfil/dados`, `/perfil/preferencias`; nome longo em 390 px (até 2 linhas, primeira palavra inteira); Tab percorrendo o menu com foco visível; medição dos alvos (≥ 44 px).
- **Gates (de `/web`):** `npm run lint`, `npx tsc --noEmit`, `npm run test`, `npx prettier --check` dos arquivos tocados. Sem mudança no back-end: `dotnet` não precisa rodar.

## Riscos e rollback

- **Mover 1000 linhas sem alterar comportamento:** mover por fatia, sem reescrever; os testes migrados mantêm asserts idênticos (só a rota/`render` muda); diff de cada fatia conferido contra o trecho original.
- **IDs de campo (`birthDate`, `phone`, `sport-Futsal`…) e testids únicos por tela:** continuam únicos porque cada formulário agora vive numa tela distinta; `perfil-foto-link` não colide com `perfil-foto-section` (ids de `Shortcut` só em `/perfil`).
- **Dois `GET /me/profile` em sequência** (ex.: `/perfil` e depois `/perfil/dados`): inevitável e desejado (R9); sem cache.
- **E2E que dependem de `/perfil` longo (R12 de `global-navigation`):** ajustado (acima).
- **Avatar do cabeçalho com `onError`** não deve regredir: `UserAvatar` inalterado.
- **Rollback:** `git revert` do PR; sem migration, sem contrato, sem `proxy.ts`.

## Critério de pronto

- [ ] R1–R11 atendidos; testids da seção R10 preservados e únicos por tela.
- [ ] Nenhum código de formulário duplicado (movido, não copiado): `perfil/page.tsx` sem referências a `useCepAutofill`, `OptionPill` e `PUT /me/...`.
- [ ] `npm run lint`, `npx tsc --noEmit`, `npm run test` e `prettier --check` verdes; Playwright (`--workers=1`) verde nos E2E de perfil e nos que passam por `/perfil` listados acima.
- [ ] Capturas de viewport em 390×844 e 1280×800 das quatro telas anexadas ao relatório.
- [ ] `DESIGN_SYSTEM.md` (e `DESIGN.md`, se aplicável) atualizados; status da spec `0037` atualizado.
- [ ] Sem atribuição de IA nos commits/PR; PR aberto, sem merge.

## Perguntas abertas

| Pergunta                                                                                                                                                                                                                                                                                                                   | Impacto                                                                                                                | Bloqueante? | Quem decide |
| -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------- | ----------- | ----------- |
| Divergência spec × código: `/perfil` hoje também mostra `PlayerStatistics`, `Badges` e `ReceivedReviews` (coluna direita), que a spec (R1, §1) não cita. Premissa adotada: **permanecem em `/perfil`**, abaixo do menu (nada some do que existe hoje)                                                                      | Altera o comprimento de `/perfil`; reversível; `player-statistics`/`achievement-badges` E2E dependem de que fiquem ali | Não         | Bruno       |
| Divergência spec × código: `global-navigation.spec.ts` (R12) usa `perfil-preferencias-form` em `/perfil`; a spec §7.5 diz que os demais E2E só usam `/perfil` para login. Ajuste previsto na fatia 2                                                                                                                       | Só teste                                                                                                               | Não         | —           |
| Rótulos atuais ("Meus grupos", "Explorar partidas") mantidos em vez de "Grupos"/"Explorar" da spec (os testids e destinos não mudam)                                                                                                                                                                                       | Só texto; reversível                                                                                                   | Não         | Bruno       |
| Erro de leitura em `/perfil/foto` mostra `perfil-foto-load-error` (hoje a seção some em silêncio)                                                                                                                                                                                                                          | Pequeno acréscimo de UI; mesma mensagem dos outros erros de leitura                                                    | Não         | Bruno       |
| O link "Completar perfil" (`match-details-view.tsx` ~367 e ~447, `href: "/perfil"`) permanece em `/perfil` nesta spec (premissa reversível; `match-details.test.tsx:1096`, `waitlist-details.test.tsx:451`, `e2e/reservation-request.spec.ts:462` seguem verdes). Sugestão de acompanhamento: apontar para `/perfil/dados` | Só navegação; um toque a mais para quem completa o perfil                                                              | Não         | Bruno       |
| Estatísticas, Medalhas e Avaliações recebidas permanecem em `/perfil` abaixo do menu (D4). Sugestão de acompanhamento: telas próprias; tirar agora quebraria `achievement-badges.spec.ts:188-267`, `player-statistics.spec.ts:176-233`, `match-reviews.spec.ts:272-278` e `global-navigation`                              | Comprimento de `/perfil`; reversível                                                                                   | Não         | Bruno       |
