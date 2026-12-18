# Plano — Redesenho da interface (0032)

- **Status:** mesclado na `main` (PR #46); fechamento formal das fatias e verificação manual pendentes de Bruno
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
