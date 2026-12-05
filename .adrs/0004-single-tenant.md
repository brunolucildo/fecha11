# 0004 — Single-tenant (sem isolamento por organização)

- **Status:** aceito
- **Data:** 2026-12-04

## Contexto

O PRD não mencionava isolamento por organização/empresa. Ao confirmar decisões caras de reverter, a primeira resposta objetiva apontou "precisa de multi-tenancy". Como essa decisão afeta profundamente o modelo de dados e autorização, e o PRD não dava nenhum indício de "tenants" (arenas parceiras, ligas, franquias), foi necessário parar e perguntar em aberto o que isso significaria na prática antes de desenhar qualquer coisa.

## Decisão

O Fecha11 é **single-tenant**: uma única base de usuários e partidas, sem separação por conta/organização/empresa. Depois do esclarecimento aberto, o responsável confirmou que não há necessidade real de multi-tenancy.

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| Single-tenant (escolhida) | Modelo de dados mais simples; sem necessidade de isolamento confirmada pelo responsável | Não suporta, sem retrabalho, um cenário futuro de arenas/parceiros operando isolados | Nenhuma necessidade real identificada no MVP nem no roadmap |
| Multi-tenant | Permitiria isolar dados por organização, se um modelo B2B surgir | Complexidade de autorização e modelo de dados desde o início, sem necessidade confirmada | A resposta inicial foi esclarecida como engano; o responsável não tinha esse requisito de fato |

## Consequências

- **Positivas:** modelo de dados e regras de autorização mais simples; menos uma dimensão para testar desde o início.
- **Negativas:** se um cenário multi-tenant (ex.: arena parceira com conta própria) surgir no futuro, exigirá uma migração de dados e de autorização — tratado como decisão fora do MVP, a ser revisitada se e quando for pedida.
- **Impacto em código, operação e time:** nenhuma entidade carrega coluna de tenant/organização; todas as consultas assumem base única.
