# 0010 — Capacidade (`TotalCapacity`/`MinimumPlayers`) mora em `MatchOccurrence`, não em `Match`

- **Status:** aceito (por Bruno Silva em 2026-12-06)
- **Data:** 2026-12-06

## Contexto

A spec `0006-match-creation` cria o schema de `Match`/`MatchOccurrence`/`MatchLocation`. Duas colunas — `TotalCapacity` (vagas totais da ocorrência) e `MinimumPlayers` (mínimo de jogadores confirmados para a partida acontecer) — precisam de um lar: na entidade `Match` (a "série") ou na entidade `MatchOccurrence` (uma data/horário específico).

`.docs/DEVELOPMENT.md` registra que "mudança de schema que afete reservas, capacidade ou waitlist é pendência bloqueante por definição — exige ADR e teste automatizado específico antes de implementar". A spec 0006 não implementa nenhuma lógica de consumo de vaga ou trava de concorrência (isso é a spec de reservas, que ainda não foi implementada) — mas o desenho das colunas em si já é uma decisão de schema sobre capacidade, e já condiciona o que a spec de reservas poderá fazer depois sem precisar de uma migration destrutiva. Por isso, mesmo sem a lógica de consumo, esta decisão passa pela mesma régua do `DEVELOPMENT.md` e ganha ADR próprio, por decisão explícita do responsável do projeto.

O mecanismo de trava/concorrência (como a reserva decrementa vaga sem condição de corrida) **não é parte deste ADR** — será decidido e registrado em ADR próprio quando a spec de reservas for implementada.

**Nota de consistência documental:** `.docs/DATA.md` descrevia `Match` como "...preço, capacidade, instruções..." antes deste ADR — essa linha é corrigida (remove "capacidade") na mesma atualização de documentação da spec 0006, para não deixar `DATA.md` contradizendo a decisão abaixo.

## Decisão

1. **`TotalCapacity` e `MinimumPlayers` vivem em `MatchOccurrence`, não em `Match`.** `Match` representa a série (nome, descrição, categoria, preço, modo de aprovação — atributos que, quando a recorrência existir, são compartilhados por todas as ocorrências da série); `MatchOccurrence` representa uma data/horário específico, e é nela que mora tudo que pode variar por ocorrência — incluindo capacidade. Isso é consistente com o modelo já aprovado em `DATA.md` ("`MatchOccurrence`: Uma data/horário específico: capacidade e vagas próprias, participantes, status próprio") e com `MatchOccurrence` já ter sido modelada como entidade própria, em vez de um campo solto em `Match`, justamente para suportar recorrência sem migration destrutiva (P1, `ROADMAP.md`).
2. **Nenhuma lógica de consumo de vaga, aprovação ou waitlist nasce com esta spec.** `TotalCapacity`/`MinimumPlayers` são apenas colunas gravadas na criação da ocorrência, validadas apenas quanto à forma (`> 0`, `MinimumPlayers <= TotalCapacity`) — não há contagem de reservas confirmadas, não há trava transacional, não há verificação de vaga disponível. Isso é responsabilidade da spec de reservas.
3. **O mecanismo de concorrência é adiado, de propósito, para quando a spec de reservas o implementar de verdade**, com ADR e teste automatizado próprios (conforme a mesma regra de `DEVELOPMENT.md` que originou este ADR) — este ADR não escolhe entre otimista/pessimista, `SELECT FOR UPDATE`, serializable transaction ou qualquer outra estratégia; isso fica para lá.

**Teste automatizado específico que este ADR já exige (a parte de `DEVELOPMENT.md` que cabe aqui, não a de concorrência):** a Fatia 1 do plano de implementação da spec 0006 cobre a forma das colunas com testes dedicados — `TotalCapacity <= 0` rejeitado, `MinimumPlayers <= 0` rejeitado, `MinimumPlayers > TotalCapacity` rejeitado — provando que o schema em si não aceita um estado de capacidade sem sentido, mesmo antes de existir qualquer lógica de consumo de vaga.

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| Capacidade em `MatchOccurrence` (escolhida) | Cada ocorrência pode ter capacidade diferente quando a recorrência existir (ex.: um feriado com menos vagas); consistente com `DATA.md` já aprovado; não exige migration ao chegar a recorrência | Uma consulta de "capacidade da partida" sempre precisa navegar até a ocorrência, mesmo nesta spec com uma só ocorrência por partida | Nenhum — é o modelo já aprovado, e o único que não exige retrabalho quando a recorrência (P1) chegar |
| Capacidade em `Match` (compartilhada por todas as ocorrências da série) | Mais simples de consultar nesta spec (uma partida == uma ocorrência) | Quando a recorrência existir, obrigaria toda ocorrência da mesma série a ter a mesma capacidade, ou uma migration para mover a coluna depois (exatamente o cenário que este ADR existe para evitar) | Descartada — contradiz `DATA.md` e a justificativa de `MatchOccurrence` como entidade própria |
| Capacidade duplicada em `Match` **e** `MatchOccurrence` (um default de série + um override por ocorrência) | Flexibilidade máxima | Complexidade e superfície de bug maiores do que esta spec precisa; nenhuma spec até agora pede capacidade "padrão de série" distinta de capacidade "desta data" | Adiado — se a spec de recorrência (P1) precisar de um default de série, decide-se então, com esse requisito concreto |

## Consequências

- **Positivas:** a spec de reservas (e a de recorrência, mais adiante) não precisa de migration para mover `TotalCapacity`/`MinimumPlayers` de lugar; a leitura de "vagas de uma data específica" já está no lugar certo desde a primeira spec que cria o schema.
- **Negativas:** nenhuma consulta nesta spec precisa de capacidade "da série" (não existe o conceito ainda) — não há custo real hoje, só a navegação extra `Match → MatchOccurrence` que já existe de qualquer forma (toda partida tem uma ocorrência).
- **Impacto em código, operação e time:** a spec de reservas, ao implementar o mecanismo de concorrência, lê/escreve `MatchOccurrence.TotalCapacity`/`MinimumPlayers` diretamente, sem precisar negociar com `Match`.

## Confirmação

Confirmado por Bruno Silva em 2026-12-06, em resposta à pergunta bloqueante levantada durante a validação do plano da spec 0006 ("a regra de `DEVELOPMENT.md` sobre schema de capacidade se aplica já ao desenho das colunas, mesmo sem lógica de consumo, ou só a partir de quando o mecanismo de concorrência existir?") — decisão: "já vale na 0006, registrar um ADR curto agora".
