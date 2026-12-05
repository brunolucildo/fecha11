# 0003 — Estilo arquitetural: Monólito Modular, organizado por módulo

- **Status:** aceito
- **Data:** 2026-12-04

## Contexto

O PRD já recomendava "Monólito Modular, evitando microsserviços prematuros", com módulos sugeridos (Identity, Users, Matches, Reservations, Discovery, Notifications, Media, Administration) e camadas (Domain/Application/Infrastructure/Presentation). Era preciso decidir se a organização interna seria por módulo (vertical) ou por camada (horizontal), e qual regra de dependência vale entre módulos.

## Decisão

Monólito modular organizado **por módulo** (vertical): cada módulo de negócio tem suas próprias camadas Domain/Application/Infrastructure, sob `src/Modules/<Módulo>`. Módulos só se comunicam entre si por **contratos públicos** (interfaces expostas em `/Shared` ou eventos de domínio) — nunca acessando diretamente o `DbContext` ou entidades internas de outro módulo. Essa regra terá verificação automática via NetArchTest, como gate de CI.

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| Por módulo, vertical (escolhida) | Isola melhor os módulos; alinhado ao conceito de "Monólito Modular"; facilita eventual extração futura | Um pouco mais de estrutura de pastas no início | — |
| Por camada, horizontal | Mais simples de navegar no início | Acopla todos os módulos numa só Domain/Application/Infrastructure; dificulta isolar regras de negócio por módulo | Contraria o objetivo de "modular" do PRD |
| Híbrido (camada no topo, módulo dentro) | Meio-termo | Mistura dois critérios de organização sem ganho claro | Sem necessidade identificada |

Regra de dependência: "só contratos públicos" foi escolhida sobre "acesso direto permitido", porque o acoplamento direto dificultaria separar módulos depois, contrariando o próprio objetivo do estilo escolhido.

## Consequências

- **Positivas:** módulos testáveis isoladamente; caminho mais simples para uma eventual extração de serviço no futuro, se necessário; regra de dependência verificável automaticamente.
- **Negativas:** mais disciplina exigida ao definir contratos entre módulos (ex.: `Reservations` precisa de um contrato público de `Matches` para saber a capacidade, não pode consultar a entidade `Match` diretamente).
- **Impacto em código, operação e time:** `src/Modules` é a pasta raiz usada pela skill `refactor-slices`, quando ela for instalada; toda spec que cruzar módulos precisa definir o contrato antes de implementar.
