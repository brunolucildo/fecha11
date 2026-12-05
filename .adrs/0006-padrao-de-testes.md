# 0006 — Padrão de testes: pirâmide pragmática, Playwright no E2E, sem TDD obrigatório

- **Status:** aceito
- **Data:** 2026-12-04

## Contexto

O PRD já definia as ferramentas (xUnit, testes de integração, Vitest, Playwright), mas não a estratégia: o que é obrigatório testar, se TDD é exigido, e que papel o E2E cumpre, considerando uma equipe pequena/solo e orçamento zero.

## Decisão

- Sem meta percentual rígida de cobertura.
- Toda regra de negócio crítica (reservas, concorrência de capacidade, lista de espera, aprovação manual/automática) tem teste automatizado **obrigatório** (xUnit + testes de integração).
- Playwright cobre as **jornadas críticas** de ponta a ponta (cadastro → login → descoberta → reserva → aprovação), não todas as telas.
- TDD não é obrigatório: testes acompanham a implementação, sem exigir que sejam escritos antes do código.
- E2E é sempre Playwright (regra fixa do fluxo Spec Driven, sem exceção para este projeto).

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| Pirâmide pragmática, sem TDD obrigatório (escolhida) | Equilíbrio entre rigor nas regras críticas e velocidade para equipe pequena | Menos disciplina formal do que TDD estrito | Alinhado ao perfil da equipe (pequena/solo) e ao estágio do produto |
| TDD obrigatório em todo o domínio | Mais rigor desde o início | Mais lento para validar um MVP ainda em descoberta de produto | Não escolhido pelo responsável |
| Meta de cobertura percentual rígida (ex.: 80%) | Métrica simples de acompanhar | Incentiva testes triviais só para bater número, sem focar no que é crítico | Preferiu-se focar em regras de negócio críticas, não em percentual |

## Consequências

- **Positivas:** esforço de teste concentrado onde o risco é maior (concorrência de capacidade, estados de reserva); Playwright garante que as jornadas principais nunca quebrem silenciosamente.
- **Negativas:** sem meta de cobertura, pode haver código não crítico pouco testado — aceito conscientemente.
- **Impacto em código, operação e time:** `QA.md` lista os gates obrigatórios; `TESTING.md` detalha a pirâmide e como escrever cada tipo de teste.
