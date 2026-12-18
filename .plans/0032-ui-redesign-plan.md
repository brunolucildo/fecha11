# Plano — Redesenho da interface (0032)

- **Status:** concluído (2026-12-18). Fatias 1–7 mescladas na `main` (PR #46). Verificação final em 2026-12-18: R1 e R2 conferidos por Bruno; R3 fechado com tokens de marca; R4: lint, `tsc` e Vitest (85 arquivos, 1194 testes) verdes e Playwright em banco limpo com 171 passando e só `push-notifications` falhando (permissão de notificação do navegador de teste, lógica do componente inalterada pelo redesenho; dívida do ambiente de teste).
- **Slug:** 0032-ui-redesign
- **Spec:** `.specs/0032-ui-redesign.md`
- **Data:** 2026-12-13

## Abordagem (fatias)
1. **Fundação:** `globals.css` (raios 6/12/16/20/22/26, sombras, movimento, utilitário `pitch` de gramado, cores semânticas registradas no Tailwind), `Button`/`Input` (alvo 44 px, pílula), primitivos (`Chip`, `StatusPill`, `FillBar`, `SlotDot`, `EmptyState`, `PageShell`, `PageTitle`, `Surface`), `Logo`, navegação (cabeçalho em faixa + barra inferior).
2. **Descoberta:** `MatchCard`, `/explorar` (faixa com local + dias, chips, folha de filtros), `MatchFilters`, mapa.
3. **Detalhe da partida:** capa + folha, faixa de status, resumo em 3 colunas, escalação, barra de ação.
4. **Conta e autenticação:** login, cadastro, e-mail, senha, perfil.
5. **Partidas do usuário:** Minhas partidas, Criar/Editar partida, formulários compartilhados.
6. **Social:** Mensagens, Grupos, Notificações, Assinatura, Home.
7. **Verificação:** capturas antes/depois nos dois temas, lint, tsc, vitest, E2E afetados, `web-design-guidelines`.

## Regras de execução
Só camada visual: não mudar `data-testid`, rótulos acessíveis, textos consultados por E2E, rotas, estado ou chamadas de API. Dúvida entre copy nova e copy testada: manter a testada.
