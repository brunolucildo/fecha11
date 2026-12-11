# 0016 — Recorrência: série como `Match` com N `MatchOccurrence`, geração atômica na criação e guarda de série

- **Status:** proposto (aguarda decisão explícita de Bruno Silva; nunca `aceito` sem ela)
- **Data:** 2026-12-10
- **Nota (2026-12-11, spec 0014, ADR 0017):** a guarda do item 5 foi revista e a P-5 está **resolvida**: `409 series-not-supported` foi substituído por `409 series-scope-required` (editar/cancelar com mais de uma ocorrência exige escolher uma data ou a série) e a spec 0014 entregou as rotas `/occurrences/{occId}` e `/series`. A guarda (`MatchSeriesGuard`) permanece segura porque o conjunto de ocorrências continua imutável depois da criação. O texto abaixo é o histórico da decisão original, mantido sem reescrever.

## Contexto

A spec `0013-match-recurrence-creation` permite criar uma partida recorrente (diária, semanal, quinzenal, mensal) com limite por data final **ou** por quantidade. O modelo já separava `Match` (preço, aprovação, faixa etária, local) de `MatchOccurrence` (data, capacidade, `ConfirmedCount`, status) desde o ADR 0010, e reservas, listagem e `/me/*` já operavam por ocorrência. O que faltava era (a) gerar as ocorrências, (b) decidir como tornar a série utilizável de ponta a ponta (ver e reservar cada data) e (c) impedir, até a spec `0014`, operações que assumem "uma ocorrência por partida" (editar e cancelar). Também ficou pendente do ADR 0015 (item 10) o que fazer com a reserva automática do organizador em cada ocorrência da série.

Restrições herdadas: módulos só se falam por contratos em `/Shared` (ADR 0003); um único `DbContext` (ADR 0008); toda escrita em reserva ou contador exige o lock da ocorrência e a criação só insere linhas novas, por isso não trava (ADR 0013 e 0014, item 2); Postgres real em teste (ADR 0006); fuso fixo America/São Paulo, offset -03:00 (`DATA.md`).

## Decisão

1. **Série = `Match` com N `MatchOccurrence`, sem coluna e sem migration.** `POST /api/v1/matches` gera todas as ocorrências na mesma `SaveChangesAsync` da criação atual: 1 `Match`, 1 `MatchLocation`, N `MatchOccurrence` (cada uma com `TotalCapacity`/`MinimumPlayers` do template, `ConfirmedCount = 1`, `Status = Active`) e N reservas `Confirmed` do organizador via `IOrganizerReservationInitializer.Add` (spec 0010 R12, por ocorrência). Atomicidade: falhou o k-ésimo insert, nada persiste. Geocoding: uma chamada por criação. O **padrão de recorrência não é persistido** (P-3): a série é só o conjunto de ocorrências de um `Match`; se a 0014 precisar do padrão, adicionar uma coluna é aditivo. Essa decisão resolve a divergência de `DATA.md`, que listava "recorrência" como atributo de `Match` sem coluna correspondente.
2. **Regras de data** (função pura `RecurrenceSchedule`, sem I/O, testável sem banco):
   - Cada ocorrência `k` (0-based) é o início original deslocado `k` passos, nunca a anterior: `Daily` +1 dia, `Weekly` +7, `Biweekly` +14, `Monthly` `AddMonths(k)`. O mensal não deriva (31/01, 28/02, 31/03) e, em dia inexistente, cai no último dia do mês (P-2).
   - O cálculo usa o fuso fixo -03:00: `StartsAt` é convertido com `ToOffset(-03:00)` antes de somar e de obter a data local, e o resultado volta em UTC. `EndsAt` = início da ocorrência + a duração do template.
   - **Limite por data final** (`recurrenceEndDate`, `yyyy-MM-dd`): inclusivo, em data local (P-4); `2026-12-11T01:00Z` é dia 10 local. **Limite por quantidade** (`recurrenceCount`): inclui a primeira ocorrência.
   - Quantidade de ocorrências entre **2 e 52** (P-1): série de uma só data usa `Single`; a geração para em **53** (a 53ª só serve para recusar por exceder 52), o que evita lista arbitrária e estouro de `AddMonths` perto do ano 9999. `StartsAt` com ano acima de 9990 é recusado em qualquer tipo.
   - **Duração menor que o passo:** `EndsAt - StartsAt` precisa ser menor que o intervalo mínimo do tipo (1, 7, 14 dias; mensal usa 28, o mês mais curto) para as ocorrências não se sobreporem; senão `400` em `EndsAt`.
   - Ordem: `MatchFieldValidation` (campos e datas, inalterada e compartilhada com o PATCH) → `RecurrenceValidation` (só no Create) → categoria/nível → geocoding → gravação.
3. **Contrato do POST** (`CreateMatchRequest : MatchFieldsRequest`, tipo separado do corpo do PATCH): `recurrenceType`, `recurrenceEndDate`, `recurrenceCount`, todos opcionais; ausentes = `Single`, comportamento idêntico ao anterior.
   - `recurrenceType` chega como `string` e é comparado contra os nomes do enum (`Single|Daily|Weekly|Biweekly|Monthly`, caixa não importa), **sem `Enum.TryParse`**: ele aceita número e listas como `"Daily,Weekly"`, que combinadas por OU binário viram outro membro válido do enum. Valor numérico ou inválido: `400`.
   - `Single` com `recurrenceEndDate` ou `recurrenceCount`: `400`. Série: exatamente um dos dois limites (nenhum ou ambos: `400`). `recurrenceEndDate` chega como `string?` e é lido por `DateOnly.TryParseExact("yyyy-MM-dd")`, com mensagem em PT; data anterior à data local de início: `400`; igual à data local da primeira: 1 ocorrência, `400` com a mensagem da P-1.
   - Respostas: o `201` mantém os campos atuais (da primeira ocorrência) e ganha `occurrenceCount` e `occurrences: [{ occurrenceId, startsAt, endsAt }]` ordenadas por `startsAt`. O `200` do PATCH também devolve `occurrenceCount` (1) e a lista de 1 item. O PATCH não aceita campos de recorrência: se enviados, são ignorados como qualquer propriedade desconhecida e nada muda.
4. **Detalhes e preview por `occurrenceId`** (A9, P-7): `GET /api/v1/matches/{id}` e `GET /api/v1/matches/{id}/preview` aceitam `?occurrenceId=`, recebido como `string?`. Inválido, vazio, inexistente ou de outra partida: **`404 match-not-found`** (convenção de leitura do projeto: nunca `400`; ignorar o parâmetro reservaria a data errada; não vaza a existência de ocorrência de outra partida). Sem o parâmetro: a próxima ocorrência `Active` com `StartsAt` no futuro; se não houver, a de maior `StartsAt` (partida única, passada ou cancelada continua exatamente como antes). Os detalhes ganham `occurrenceCount` e `occurrences: [{ occurrenceId, startsAt, status, availableSlots }]` (sempre presente, com 1 item na partida única, ordenada, **sem dados de terceiros**). O preview anônimo aceita só `occurrenceId` e devolve o `startsAt` da ocorrência escolhida, **sem** lista nem contagens (R7 da 0009). No front, a tela de detalhes fixa a ocorrência pela URL (`?occurrenceId=`), o seletor "Datas da partida" e os cards (`/explorar`, `/minhas-partidas`) linkam para `/matches/{matchId}?occurrenceId={occurrenceId}`.
5. **Guarda `series-not-supported` (`409`)** em `PATCH /matches/{id}` e `POST /matches/{id}/cancel` quando a partida tem **mais de uma** ocorrência (P-5). Ordem fixa e testada: `404` → `403` → `409 series-not-supported` → demais checagens (inclusive `400` de validação e geocoding). A guarda é um `Take(2)` `AsNoTracking` logo após o `403`, antes da transação, da validação e do geocoder: PATCH de série com corpo inválido responde `409` (não `400`) e nunca chama o geocoder. Partida de uma ocorrência: comportamento idêntico ao anterior.
   - **Por que é seguro fora do lock:** o conjunto de ocorrências de um `Match` é **imutável depois da criação** (o Create só insere linhas novas, ninguém acrescenta ou apaga ocorrência); logo a contagem lida sem trava não muda entre a guarda e o lock da ocorrência, e o invariante do ADR 0014 (item 2) segue intacto.
   - **Revisão obrigatória:** se alguma spec passar a adicionar ocorrências a um `Match` existente (estender série, por exemplo), esta guarda precisa ser revista.
6. **P-6 (resolve o item 10 do ADR 0015):** `GET /me/reservations` **não lista** as reservas do organizador nas ocorrências da própria partida (`summary.OrganizerId == userId` é descartado em memória, antes de classificar, paginar e contar). Ele vê as ocorrências em "Minhas Organizadas". O campo `isOrganizer` permanece no contrato dos itens, mas é **sempre `false`** (o selo "Você organiza" das participações deixa de aparecer). `GET /matches/{id}` continua devolvendo `isOrganizer: true` ao organizador. Motivo: a ocultação melhora a lista de "Confirmadas" (uma série de 52 datas não a enche). **Limite conhecido (dívida, ligada ao ADR 0015 item 4):** o descarte é em memória, depois do `Take(ReadCap+1)`, então essas reservas **ainda ocupam o teto de 1.000** (cerca de 20 séries de 52 datas já empurram participações reais antigas para fora e disparam o `LogWarning`). Evolução: filtrar no SQL por `OccurrenceId` das ocorrências organizadas, via contrato em `Shared`.
7. **Listagem (A8):** `ListMatchesUseCase` nas ordenações `Recent` e `Distance` acrescenta `StartsAt` da ocorrência antes do desempate por `Id`: as ocorrências de uma série têm o mesmo `CreatedAt` e o mesmo local, e sem isso a ordem entre datas seria arbitrária.
8. **Cada ocorrência é alvo independente de notificações** (spec 0018): nada aqui agrupa a série; lembretes, cancelamentos e avisos acontecem por `occurrenceId`.
9. **Concorrência e capacidade:** sem mudança de invariante. A criação não usa o gate (ocorrências novas, sem reservas de terceiros); `ConfirmedCount = 1` por ocorrência respeita o `CHECK`; reservar, aprovar ou cancelar numa data não toca as demais (testado). Aprovar/rejeitar/remover continuam por ocorrência (0011).

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| Série = `Match` com N ocorrências, padrão não persistido (escolhida) | Já é o modelo (ADR 0010); sem migration; rollback é reverter o código | Não dá para reconstruir o padrão a partir dos dados; edição de série na 0014 pode precisar dele | — |
| Coluna/tabela de série (`MatchSeries`, `RecurrenceRule`) | Padrão e vínculo explícitos, base para "editar a série" | Migration e entidade sem consumidor nesta spec; decide cedo um formato que a 0014 pode querer outro | Evolução aditiva se a 0014 precisar |
| Geração preguiçosa (materializar ocorrências sob demanda) | Série "infinita" | Reserva e capacidade exigem linha por ocorrência; contraria a spec (limite fixo, sem recorrência infinita) | Fora de escopo e complica o invariante de capacidade |
| `Enum.TryParse` para `recurrenceType` | Menos código | Aceita número e `"Daily,Weekly"` (OU binário vira outro membro) | Comparar contra `Enum.GetNames` é mais seguro |
| Mensal "pular o mês" quando o dia não existe | Mantém o dia do mês | Séries com buracos e contagem enganosa | P-2: último dia do mês, sem deriva |
| Mensal somando 1 mês à ocorrência anterior | Código simples | Deriva (31/01, 28/02, 28/03) | `AddMonths(k)` a partir do início original |
| Guarda de série dentro do lock da ocorrência | Alinhado ao padrão "tudo sob lock" | Trava e valida/geocodifica antes de recusar; trava qual ocorrência? | O conjunto é imutável após a criação; guarda barata antes de tudo |
| Editar/cancelar "só a primeira ocorrência" em série | Sem `409` | Silenciosamente errado: cancelaria uma data e deixaria as outras `Active` sob um `Match` cancelado | `409` explícito até a 0014 |
| Implementar editar/cancelar série já na 0013 | Série completa | É o escopo da 0014 | Fora de escopo |
| Agrupar a série em `/me/reservations` (um item por partida) | Lista enxuta | Muda a unidade de listagem (ocorrência, ADR 0015) e o contrato | P-6: ocultar as reservas do organizador é mais barato e suficiente |
| `occurrenceId` inválido ignorado, ou `400` | Mais permissivo / mais explícito | Ignorar reserva a data errada; `400` foge da convenção de leitura do projeto | `404 match-not-found` |
| Detalhes sempre na ocorrência de menor `StartsAt` (como antes) | Sem mudança | Uma série mostraria sempre a primeira data, mesmo passada | P-7: próxima ativa futura, com fallback |

## Consequências

- **Positivas:** série utilizável de ponta a ponta (criar, ver cada data, reservar cada data de forma independente) sem migration; falha na criação não deixa nada parcial; partida única inalterada (regressão coberta); sem dados de terceiros em `occurrences`; contratos aditivos.
- **Negativas e riscos:**
  - **O organizador não consegue cancelar nem editar a série até a spec 0014.** Quem errar a série fica com ela; mitigação: participantes ainda cancelam a própria vaga e o organizador aprova/rejeita/remove por ocorrência (0011). Prioridade da 0014. Não há UI de edição/cancelamento de partida no front; a guarda `409` é só de back/API.
  - **Padrão não persistido:** quem ler o banco vê N ocorrências sem saber que formam uma série "semanal"; a 0014 pode precisar de coluna.
  - **Guarda lida fora do lock:** vale enquanto o conjunto de ocorrências for imutável (item 5).
  - **Operação mais pesada:** até 52 inserts e 52 reservas numa `SaveChanges`; volume do MVP aceito pela spec. A atomicidade é provada com `MaxBatchSize(1)` no teste e falha injetada no 1º INSERT de `MatchLocations`/`MatchOccurrences` e no 5º de `MatchReservations` (nada persiste).
  - **Mensal com duração de 28 dias exatos** (piso conservador) sem teste dedicado; o piso evita sobreposição em fevereiro.
  - **Prévia no front** é cálculo equivalente ao do back apenas para exibição; o back é a fonte de verdade das datas.
  - **`isOrganizer` sem valor em `/me/reservations`:** campo morto até o contrato ser revisto.
  - **Teto de leitura em `/me/reservations` (P-6):** o descarte das reservas do organizador é em memória, após o `Take(ReadCap+1)`; elas ainda consomem o teto de 1.000 (dívida do ADR 0015 item 4; evolução: filtro no SQL por `OccurrenceId`).
  - **Feed:** uma série de 52 datas vira 52 cards seguidos em `/explorar` (agrupar no feed é futuro).
  - **Erros de recorrência:** "nenhum ou ambos os limites" vai sempre para `RecurrenceEndDate` (invisível se o campo estiver oculto; hoje o `required` previne); erros de recorrência só aparecem depois dos demais campos válidos (duas rodadas de validação).
  - **Payload:** detalhes e preview carregam até 52 ocorrências inteiras (projeção possível).
- **Impacto em código, operação e time:** novos `RecurrenceType`, `RecurrenceSchedule`, `RecurrenceValidation`, `OccurrenceSelection`, `MatchSeriesGuard` em Matches; `CreateMatchUseCase`, `GetMatchDetailsUseCase`, `GetMatchPreviewUseCase`, `UpdateMatchUseCase`, `CancelMatchUseCase`, `ListMatchesUseCase` e `MatchesController` alterados; `ListMyReservationsUseCase` (Reservations) descarta reservas do organizador; front: `web/lib/recurrence.ts`, formulário de criação (Repetição, "Terminar por", prévia, sucesso com N datas), seletor "Datas da partida" na tela de detalhes e links com `occurrenceId` nos cards; **sem migration** (rollback é reverter o código; séries já criadas continuam partidas válidas com N ocorrências).

## Resolução de divergências

- `DATA.md` (linha de `Match`): listava "recorrência" como atributo do `Match` sem coluna. Passa a dizer "série = `Match` com N `MatchOccurrence`; padrão de recorrência não persistido (ADR 0016)".
- ADR 0015, item 10 (agrupar por série ou ocultar): decidido pela 0013 (P-6), ocultar.
- `API.md`/`DESIGN_SYSTEM.md`/spec 0012 mencionavam o selo "Você organiza" nas participações do organizador: deixou de ocorrer (nota curta nos documentos, sem reescrever o histórico).

## Decisões vetáveis para o Bruno

Cada uma reverte mudando só a parte indicada; nenhuma apaga ou altera dado (sem migration).

1. **P-1: mínimo de 2 ocorrências** (série de 1 data usa `Single`; a spec só fixa o máximo de 52). Reverter: aceitar `Count == 1` em `RecurrenceValidation`.
2. **P-2: mensal em dia inexistente cai no último dia do mês, sem deriva.** Alternativa: pular o mês. Reverter: `RecurrenceSchedule.AddSteps`.
3. **P-3: padrão da recorrência não é persistido.** Alternativa: coluna ou tabela de série; aditivo, via migration quando a 0014 pedir.
4. **P-4: limite por data final inclusivo, em data local America/São Paulo.** Reverter: comparação em `RecurrenceSchedule.Generate`.
5. **P-5: editar/cancelar partida com mais de uma ocorrência devolve `409 series-not-supported` até a 0014.** Alternativas: operar só na primeira (silenciosamente errado) ou implementar já (escopo da 0014). Reverter: remover `MatchSeriesGuard` de `UpdateMatchUseCase`/`CancelMatchUseCase`.
6. **P-6: ocultar reservas do organizador nas próprias ocorrências em `/me/reservations`.** Alternativas: agrupar por série ou manter e aceitar a lista cheia. Reverter: remover o descarte em `ListMyReservationsUseCase`.
7. **P-7: detalhes sem `occurrenceId` mostram a próxima ocorrência ativa futura (fallback: a de maior `StartsAt`).** Reverter: `OccurrenceSelection.Choose`.
8. **Textos novos** (mensagens de validação em PT, "Repetição", "Terminar por", "Datas da partida", "Série criada com N datas") foram escritos pelo Dev e devem ser conferidos contra o `BRAND.md` antes de aceitar.
