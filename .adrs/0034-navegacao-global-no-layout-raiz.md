# 0034 — Navegação global no layout raiz: lista única de itens, cabeçalho responsivo e barra inferior no celular

- **Status:** aceito (Bruno Silva, 2026-12-18)
- **Data:** 2026-12-13

## Contexto

As telas existentes só eram alcançáveis por URL: o layout raiz (`web/app/layout.tsx`) não tinha navegação, a home era a tela de fundação da spec `0001`, e `/grupos` e `/mensagens` não tinham link em lugar nenhum. Cada tela montava o próprio topo e repetia o `NotificationBell` (`/explorar`, `/minhas-partidas`, `/partidas/criar`, `/perfil`, detalhe da partida). A navegação do PRD §6 (Explorar, Mapa, Criar Partida, Minhas Partidas, Perfil) não cobria Mensagens, e Bruno Silva decidiu em 2026-12-13 trocar Mapa por Mensagens (o Mapa segue pela alternância Lista/Mapa de `/explorar`). Restrições: `/explorar` é rota protegida (`web/proxy.ts`), então o anônimo não ganha Explorar nesta spec (spec `0031`); o detalhe da partida tem barra de reserva `fixed` no rodapé; cada página já tem o seu `<main>`; ao virar `anonymous`, telas protegidas disparam `router.push("/login?redirect=...")`.

## Decisão

Montar a navegação **no layout raiz**, dentro do `AuthProvider`, com **uma lista única de itens** (`web/lib/nav-items.ts`: rótulo, rota, ícone, sessão em que aparece, presença na barra inferior, regra de item ativo, `requiresBilling`) lida pelas duas apresentações. `web/components/app-nav.tsx` tem `AppHeader` (cabeçalho fino no celular, barra superior em `md:`, >= 768 px, com a única instância do sino e do alternador de tema) e `AppBottomNav` (barra inferior do celular), cada um num `Suspense` com esqueleto porque `usePathname` pode suspender. Os dois só decidem a variação (itens, ausência da barra inferior em rotas de autenticação, cabeçalho do detalhe) depois de hidratar (`useSyncExternalStore` com snapshot de servidor `false`) e com a sessão resolvida; antes disso mostram o esqueleto neutro, o que evita mismatch de hidratação quando o `AuthProvider` resolve a sessão antes de um `Suspense` desidratado hidratar. O layout não cria novo `<main>`. A altura da barra inferior é a variável CSS `--app-bottom-nav-h` (`globals.css`): o conteúdo ganha `padding-bottom` por ela e a barra de reserva do detalhe da partida sobe por ela, ficando logo acima da barra global. **Sair** usa navegação completa para `/` depois de `logout()` (`web/lib/logout-redirect.ts`), porque `router.push` perderia a corrida contra os redirecionamentos `/login?redirect=` das telas protegidas.

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
| ----------- | ---- | ------- | ----------- |
| Cabeçalho único com menu hambúrguer | Uma só barra em todos os tamanhos | Esconde os destinos principais atrás de um toque; foge da barra inferior da tela aprovada | A tela aprovada e o uso no celular pedem barra inferior sempre visível |
| Navegação montada por tela | Sem mudança no layout raiz | Repete código e sino em cada tela; esquece telas novas; já gerou sinos duplicados | É o problema que a spec resolve |
| Barra inferior com Mapa, como no PRD §6 | Segue o documento original | Deixa Mensagens (já implementada) sem entrada; o Mapa já existe em `/explorar` | Decisão de Bruno em 2026-12-13 |
| `router.push("/")` no Sair | Sem recarga | Corrida perdida contra `/login?redirect=` das telas protegidas | Navegação completa vence a corrida e descarta o estado do cliente |

## Consequências

- Positivas: toda tela tem navegação coerente com a sessão; um sino e um alternador de tema por tela; habilitar Explorar para o anônimo (spec `0031`) é mudar uma entrada de `nav-items.ts`; barra de reserva e barra global não se sobrepõem.
- Negativas: o layout raiz passa a depender de `useAuth` e `usePathname` (cliente); o Sair recarrega a página; no detalhe da partida o desktop não mostra o sino na barra superior (o sino local fica na capa); a ordem das barras no detalhe ainda precisa de confirmação visual.
- Impacto em código, operação e time: só front-end (`web/lib/nav-items.ts`, `web/components/app-nav.tsx`, `web/app/layout.tsx`, `web/app/globals.css`, home e telas que perderam o topo próprio); sem mudança de API, banco ou infraestrutura; rollback por reverter o commit. Docs atualizados: `DESIGN.md`, `DESIGN_SYSTEM.md`, `QA.md`, `TESTING.md`.
- **Nota de consequência (spec 0031, ADR 0035, 2026-12-13):** o anônimo passa a ter o item Explorar (`session: "any"` em `nav-items.ts`), na ordem Explorar, Entrar, Criar conta; a barra inferior do anônimo passa de 2 para 3 colunas. A decisão original (lista única de itens) não muda; só a premissa "o anônimo não tem Explorar" caiu.
