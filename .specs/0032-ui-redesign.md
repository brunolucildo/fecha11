# 0032 — Redesenho da interface conforme DESIGN/DESIGN_SYSTEM e telas aprovadas

- **Status:** concluída (2026-12-18). Mesclada na `main` (PR #46); Bruno conferiu R1 e R2; R3 fechado com tokens de marca (`brand-on-band`, `brand-on-band-muted`, `brand-on-lime`, `brand-ink`); R4 verificado (lint, tsc, Vitest, E2E).
- **Slug:** 0032-ui-redesign
- **Data:** 2026-12-13
- **Owner:** Bruno Silva
- **Relacionados:** `.docs/DESIGN.md`, `.docs/DESIGN_SYSTEM.md`, `.docs/BRAND.md`, `.docs/assets/screens/`, `.docs/assets/tokens.css`

## 1. Escopo

### Dentro do escopo
- Camada visual de todas as telas do `/web`: cabeçalho em faixa, navegação inferior com "Criar" elevado, Explorar (local + faixa de dias + chips), card de partida, detalhe da partida (capa + folha + escalação), autenticação, Minhas partidas, Perfil, Criar partida, Mensagens, Grupos, Notificações, Assinatura, Home.
- Primitivos de UI (botão, campo, chip, selo, barra de vagas, vaga vazia tracejada, estado vazio) e escalas de raio/sombra/movimento.

### Fora do escopo
- Qualquer regra de negócio, contrato de API, rota, `data-testid`, rótulo acessível ou texto que os testes E2E consultem.
- Novas funcionalidades. Troca de bibliotecas.

## 2. Contexto
O app implementado divergiu das telas aprovadas (mistura A + B, 2026-12-05): controles de 32 px, filtros ocupando a tela de Explorar, cards genéricos de SaaS, sem faixa de marca, sem escalação com vagas tracejadas, formulários sem hierarquia. Os tokens de cor/fonte já estão certos; o desvio está nos componentes e nas telas.

## 4. Requisitos
| ID | Requisito | Prioridade | Aceite |
|---|---|---|---|
| R1 | Telas seguem `assets/screens/*.png` nos dois temas, 390 px | Must | Captura lado a lado sem desvio de hierarquia/medidas |
| R2 | Alvo de toque ≥ 44 px, foco visível, `prefers-reduced-motion` respeitado | Must | Revisão `web-design-guidelines` sem violação |
| R3 | Nenhuma cor/fonte hardcoded; só tokens | Must | grep |
| R4 | Zero mudança de comportamento: `npm run lint`, `tsc`, `npm run test` verdes; E2E não regridem | Must | gates |
| R5 | Escalas de raio, sombra e movimento definidas e documentadas | Should | `DESIGN_SYSTEM.md` atualizado |

## Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-18 | Status `concluída`; 26 cores hexadecimais fixas viram tokens de marca | R3 (nenhuma cor hardcoded) não estava atendido |
