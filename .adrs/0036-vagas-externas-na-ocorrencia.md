# 0036 — Vagas já preenchidas na ocorrência: coluna separada e CHECK da soma

- **Status:** aceito (por Bruno Silva em 2026-12-14)
- **Data:** 2026-12-13

## Contexto

O Fecha11 serve para completar o time, mas toda ocorrência nasce com `ConfirmedCount = 1` (só o organizador). Quem já tem 8 de 15 jogadores não consegue anunciar "faltam 7". `ConfirmedCount` é, por decisão da ADR 0013 (e pelo teste "contador = contagem real"), igual ao número de reservas `Confirmed`, e o banco tinha `CHECK "CK_MatchOccurrences_ConfirmedCount"` (`0 <= ConfirmedCount <= TotalCapacity`). Os jogadores de fora do app não têm conta nem reserva, então não cabem nessa invariante.

## Decisão

Adicionar `MatchOccurrence.ExternalConfirmedCount` (`int NOT NULL DEFAULT 0`), coluna **separada** de `ConfirmedCount`. Vagas abertas = `TotalCapacity - ConfirmedCount - ExternalConfirmedCount`.

- O `CHECK` antigo é substituído por `CK_MatchOccurrences_Capacity`: `ExternalConfirmedCount >= 0 AND ConfirmedCount >= 0 AND ConfirmedCount + ExternalConfirmedCount <= TotalCapacity`.
- A trava de reserva (`OccurrenceSeatGate.TryConsumeAsync`) passa a exigir `ConfirmedCount + ExternalConfirmedCount < TotalCapacity` no mesmo `UPDATE` condicional; a distinção `Full`/`Closed`/`NotFound` usa a mesma soma. Liberar vaga (`ReleaseAsync`) não muda e nunca toca os externos. `OccurrenceInfo` ganha `ExternalConfirmedCount` e a lista de espera considera "lotada" pela soma.
- **`ExternalConfirmedCount` não usa `SetAfterSaveBehavior(Ignore)`** (só `ConfirmedCount` continua com `Ignore`). Motivo: capacidade e externos serão alterados juntos pela edição da ocorrência (`SaveChanges`, um único `UPDATE`); com `Ignore` o externo ficaria fora desse comando e o `CHECK` da soma poderia ser violado por ordem de escrita. A trava de reserva não escreve nessa coluna, então não há risco de a edição sobrescrever um valor concorrente.
- **Ordem de deploy:** aplicar a migration `AddExternalConfirmedCount` **antes** do deploy do código (código novo sem a coluna dá `500`; código antigo com a coluna continua funcionando, pois o default é 0 e o `CHECK` novo é equivalente ao antigo quando os externos são 0).
- O `Down` remove o `CHECK` novo e a coluna e recria o `CHECK` antigo: **perde os externos** já gravados. Só rodar com confirmação do responsável se já houver partidas com externos.

## Alternativas consideradas

| Alternativa                            | Prós                              | Contras                                                                                     | Por que não                         |
| -------------------------------------- | --------------------------------- | ------------------------------------------------------------------------------------------- | ----------------------------------- |
| Somar os externos em `ConfirmedCount`  | Nenhuma mudança na trava          | Quebra "contador = reservas Confirmed" (ADR 0013); cancelamento e remoção passam a divergir | Invariante central do contador      |
| Criar reservas fantasma `Confirmed`    | Contador continua igual às linhas | Linhas sem usuário; quebra FK/regras de reserva, escalação, avaliações                      | Polui o modelo com dado inexistente |
| Reduzir `TotalCapacity` pelos externos | Zero mudança de schema            | Perde a capacidade real e o "X de Y"; edição fica ambígua                                   | Informação incorreta ao usuário     |
| Manter `Ignore` também nos externos    | Simetria com `ConfirmedCount`     | Edição conjunta capacidade+externos pode violar o `CHECK` por ordem de comandos             | Ver decisão                         |

## Consequências

- Positivas: o organizador anuncia o déficit real; a invariante do contador é preservada; o banco recusa a soma acima da capacidade mesmo se a aplicação errar.
- Negativas: todo ponto que calcula vagas por `TotalCapacity - ConfirmedCount` precisa passar a usar a soma (fatias seguintes da spec 0033); `Down` destrutivo para os externos.
- Impacto em código, operação e time: `MatchOccurrence`, `MatchOccurrenceConfiguration`, `OccurrenceSeatGate`, `OccurrenceInfo`/`OccurrenceInfoProvider`, `JoinWaitlistUseCase`, migration `AddExternalConfirmedCount`; ordem de deploy em `INFRASTRUCTURE.md`. Sem dado pessoal novo (número agregado).

## Riscos

- Esquecer um ponto de leitura que ainda use só `ConfirmedCount`: mitigado por testes por endpoint nas fatias seguintes.
- Aceite: esta ADR só passa a `aceito` com a decisão explícita de Bruno.
