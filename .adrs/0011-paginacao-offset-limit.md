# 0011 — Paginação por offset/limit na listagem de partidas

- **Status:** aceito (por Bruno Silva em 2026-12-11)
- **Data:** 2026-12-07

## Contexto

`.docs/API.md` registrava a estratégia de paginação como `⚠ A DEFINIR`, com uma recomendação já escrita ("offset/limit é suficiente para a escala pequena do MVP"), a decidir "quando essa spec for escrita". A spec `0007-match-listing` é essa spec: precisa de paginação para `GET /api/v1/matches` (R2) e a spec de descoberta (`0008-location-discovery-filters`) vai reaproveitar o mesmo endpoint/estratégia, adicionando filtros e localização por cima.

## Decisão

Paginação por **offset/limit** (`page`, `pageSize`, ambos 1-based), não cursor-based. Resposta traz `page`, `pageSize`, `totalCount` e `hasNextPage` (booleano), sem cursor opaco. `page`/`pageSize` inválidos (≤ 0, não numéricos) caem no default (`1`/`20`); `pageSize` acima de `50` é limitado a `50` — nunca `400`, por ser um endpoint de leitura sem efeito colateral.

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
| --- | --- | --- | --- |
| Cursor-based (keyset, ex. `startsAt`+`id` como cursor opaco) | Estável sob inserção concorrente; eficiente em volumes grandes | Mais complexo de implementar e de consumir no front; sem ganho perceptível na escala do MVP (`DATA.md`: "escala inicial esperada: pequena") | Complexidade não justificada agora; pode ser revisitado se o volume real exigir |
| Sem paginação (devolver tudo) | Mais simples | Não atende R2 (critério de aceite explícito da spec); não escala, nem para o MVP, assim que houver dezenas de partidas | Viola requisito `Must` da spec |

## Consequências

- **Positivas:** resolve o `⚠ A DEFINIR` de `API.md`; contrato simples de consumir no front (`page`/`pageSize` em vez de cursor opaco); reaproveitável pela spec 0008 sem mudança de estratégia.
- **Negativas:** offset/limit degrada em paginação profunda com volume alto (não é o caso do MVP) e pode duplicar/pular itens sob escrita concorrente entre páginas (aceitável: criação de partida é um evento raro comparado à leitura, e o pior caso é cosmético, não uma inconsistência de dado).
- **Impacto em código, operação e time:** define o contrato de `GET /api/v1/matches` que a spec 0008 vai estender; nenhuma migration nem mudança de schema.
