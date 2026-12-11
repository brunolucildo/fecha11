# 0018 — Lista de espera como status de reserva: checagem sob o lock da ocorrência, convite como aprovação com estado esperado e sem migration

- **Status:** proposto (aguarda decisão explícita de Bruno Silva; nunca `aceito` sem ela)
- **Data:** 2026-12-11

## Contexto

A spec `0017-match-waitlist` permite entrar na lista de espera de uma ocorrência lotada, o organizador ver a fila (ordem de chegada) e convidar manualmente (a reserva vira `Confirmed` com a mesma trava de capacidade da 0010/0011), e o usuário sair da fila. Não há promoção automática nem notificação (specs 0018/0019).

`MatchReservation` já modela o status `Waitlisted` (`varchar(20)`), sem produtor até aqui (ADR 0014, item 1, que este ADR substitui **em parte**: só a frase "`Waitlisted` continua sem produtor"). O índice único parcial `UX_MatchReservations_UserId_OccurrenceId_Active` cobre só `Pending`/`Confirmed` (ADR 0013, item 4); `/me/reservations` exclui `Waitlisted` (ADR 0015, tabela de classificação, linha 1); `IReservationStatusLookup.GetMyReservationAsync` ignorava `Waitlisted`. A documentação (`DATA.md`, `ARCHITECTURE.md`) citava uma entidade `MatchWaitlist` que nunca existiu.

Restrições herdadas: invariante do ADR 0014 (item 2): toda escrita em reserva ou contador exige o lock da ocorrência como primeiro passo da transação; transição condicional por `ExecuteUpdateAsync` sob o lock (item 4); módulos só se falam por contratos em `/Shared` (ADR 0003); um único `DbContext` (ADR 0008); Postgres real em teste (ADR 0006). Mudança de esquema que afete reservas ou capacidade é pendência bloqueante (`DEVELOPMENT.md`), então a solução deve evitar migration.

## Decisão

1. **A espera é o status `Waitlisted` de `MatchReservation`: sem entidade nova e sem migration.** `Waitlisted` **não consome vaga** e nunca toca `ConfirmedCount`.
2. **Índice único parcial inalterado (não inclui `Waitlisted`).** A unicidade "no máximo uma espera por usuário e ocorrência" é garantida pela **checagem sob o lock da ocorrência**; é seguro porque todas as escritas em reservas de ocorrências existentes passam pelo lock (ADR 0014, item 2). Exceções seguras, sem concorrência possível: `OrganizerReservationInitializer` (só na criação da partida, ocorrência nova, grava `Confirmed` do organizador) e `MatchReservationBackfill` (só na migration, grava `Confirmed`). Coberto por teste de concorrência (entrar x entrar do mesmo usuário, repetido). **Evolução registrada:** incluir `Waitlisted` no filtro do índice por migration, como defesa em profundidade; gatilho verificável: qualquer novo ponto de código que grave `MatchReservation` (Add/ExecuteUpdate/ExecuteDelete) sem antes adquirir o lock da ocorrência, ou que grave `Waitlisted` fora de `JoinWaitlistUseCase`; a revisão de código deve conferir isso a cada mudança em `/Reservations`.
3. **Rotas** (base `api/v1/matches/{id}/occurrences/{occurrenceId}/reservations`, todas `EmailVerified`, sem corpo, `userId` do claim): `POST waitlist` (entrar, `201` `Waitlisted`), `POST waitlist/{reservationId}/invite` (organizador, `200` `Confirmed`), `POST waitlist/{reservationId}/leave` (dono, `200` `Cancelled`) e `GET ?status=Waitlisted` (fila do organizador, mesma lista da 0011, FIFO por `CreatedAt` e depois `Id`; qualquer outro valor de `status` continua `400`).
4. **O `cancel` da 0011 não aceita `Waitlisted`** (devolve `409 reservation-not-active`); sair é a ação própria **`Leave`** com estado esperado `Waitlisted`. Motivo: se o convite do organizador ganhar a corrida, `leave` encontra `Confirmed`, devolve `409 reservation-not-waitlisted` e **não cancela a vaga confirmada** (nem devolve vaga); com um `cancel` reaproveitado, "sair da fila" cancelaria, sem querer, uma vaga já confirmada.
5. **Ordem das checagens** (testada). *Entrar:* `404 match-not-found` → (sob o lock) `409 occurrence-closed` → `409 already-reserved` (`Pending`/`Confirmed`) → `409 already-waitlisted` → `422 age-not-allowed`/`birth-date-required` → `409 seats-available`. *Convidar:* `404 reservation-not-found` → `403 not-organizer` → (sob o lock) `409 reservation-not-waitlisted` → `409 occurrence-closed` → `422` idade/nascimento → `409 occurrence-full`. *Sair:* `404 reservation-not-found` → `403 not-reservation-owner` → já `Cancelled` é `200` idempotente → não `Waitlisted` `409 reservation-not-waitlisted`.
6. **Convite = Approve com estado esperado `Waitlisted`**, no `ReviewReservationUseCase` (ação `Invite`; reaproveitamento literal, spec §9): `TryConsumeAsync` (`Full` → `409 occurrence-full`, `Closed` → `409 occurrence-closed`), idade/nascimento do convidado relida sob o lock, transição `ExecuteUpdateAsync` condicional `WHERE Id AND Status = 'Waitlisted'` (0 linhas: rollback e `409 reservation-not-waitlisted`). A escolha do convidado é livre (não precisa ser o primeiro). **Não revalida o e-mail verificado do convidado nem o `ApprovalMode`** (mesmo padrão do Approve, ADR 0014 item 6). `422` mantém a pessoa na fila e o contador intacto.
7. **Entrar** (`JoinWaitlistUseCase`, novo): transação, `LockOccurrenceAsync` primeiro, abertura, reservas ativas/espera, elegibilidade por idade (mesma regra da solicitação) e, por fim, `seats-available` (`ConfirmedCount < TotalCapacity` lido sob o lock): com vaga, a pessoa deve pedir normalmente, o que evita furar a fila. Cria `Waitlisted` sem `TryConsume`. Vale nos dois modos de aprovação. `RequestReservationUseCase` passa a recusar com `409 already-waitlisted` quem já está na fila (depois do lock e antes de idade/`TryConsume`; o atalho sem lock existe, mas não substitui a checagem sob o lock).
8. **Contratos em `/Shared`:** `OccurrenceInfo` ganha `TotalCapacity` e `ConfirmedCount`, preenchidos em `OccurrenceInfoProvider` (`LockOccurrenceAsync` relê depois da trava); `ActiveReservationStatus` ganha `Waitlisted` e `ReservationStatusLookup.GetMyReservationAsync` dá prioridade `Pending`/`Confirmed` → `Waitlisted` → `lastOutcome` (nulo com `Waitlisted`). O nome `Active` do enum foi mantido por compatibilidade; a documentação diz "vigente". `GET /matches/{id}` devolve `myReservationStatus: "Waitlisted"` e `myReservationId`, sem `address` (só `Confirmed`) e sem `lastOutcome`. Novos problem types 409: `already-waitlisted`, `seats-available`, `reservation-not-waitlisted`.
9. **FIFO e relógio:** `CreatedAt` da entrada é lido **depois** do lock (a ordem da fila é a ordem de serialização); o desempate por `Id` já existe na lista da 0011.
10. **Sair com a ocorrência fechada ou cancelada é permitido** (a espera não tem efeito na vaga): diverge do padrão P-A do ADR 0014 (cancelar/remover só com ocorrência aberta). `Waitlisted` de ocorrência encerrada fica órfã, como as `Pending` da P-B do ADR 0014; edição e cancelamento da partida/ocorrência (0014/ADR 0017) deixam a fila intacta e não a congelam (`HasConfirmedOtherThanAsync` continua só `Confirmed`).
11. **Leituras:** `/me/reservations` continua **excluindo** a `Waitlisted` ativa (o usuário vê a espera na tela da partida); quem sai da fila (`Waitlisted → Cancelled`) aparece em Canceladas com `reason: Cancelled` (decisão do responsável; é a linha 2 da tabela do ADR 0015), e o convidado aparece em Confirmadas sem mudança. `OccurrencePendingCountLookup` continua só `Pending`. **Regra adicional:** quem tem `Waitlisted` ativa numa ocorrência não vê, em Canceladas, desfecho terminal antigo (`Cancelled`/`Rejected`/`Removed`) dessa mesma ocorrência (entrar → sair → entrar; confirmar → cancelar → entrar), do mesmo modo que `Pending`/`Confirmed` ativas escondem desfechos antigos.
12. **Front (decisão do responsável, B1):** com a ocorrência de aprovação manual lotada a tela mostra **só** "Entrar na lista de espera" (sem "Quero jogar"); a **API continua aceitando `Pending` no manual lotado como na 0010** (contrato e testes da 0010 inalterados). Em automático lotado o `409 occurrence-full` segue e a tela oferece a espera. Painel do organizador: terceira aba "Lista de espera" com "Convidar" (desabilitado sem vaga).
13. **Elegibilidade (idade/data de nascimento)** é exigida na entrada e revalidada no convite, para não deixar inelegível na fila.
14. **PII:** a fila do organizador expõe só `displayName` (mesmo item da 0011); nunca e-mail, telefone, data de nascimento nem `userId`. A data de nascimento só é lida para validar e nunca é devolvida nem logada.

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| Status `Waitlisted` em `MatchReservation`, checagem sob o lock, sem migration (escolhida) | Reaproveita modelo, lock, `TryConsume` e transição condicional; sem esquema novo; rollback = reverter código | Índice não protege a unicidade da espera; depende da disciplina "toda escrita sob o lock" | — |
| Entrada automática na espera no `409 occurrence-full` | Menos um clique | Ambígua com a spec ("pode escolher"); muda o contrato da 0010; obrigaria a decidir o caso manual lotado | Espera opt-in por rota própria (decisão 1 do responsável) |
| Entidade `MatchWaitlist` separada (como em `DATA.md` antigo) | Fila isolada de reservas | Tabela e migration (pendência bloqueante); duplicaria estado, lock e regras de unicidade; convite exigiria mover linha entre tabelas | A spec manda usar o estado já modelado |
| Incluir `Waitlisted` no filtro do índice único agora (migration) | Defesa em profundidade no banco | Mudança de esquema em reservas/capacidade = pendência bloqueante; o lock já serializa tudo | Adiado: evolução com gatilho (decisão 2) |
| Reaproveitar `cancel` para sair da fila | Menos código | `cancel` aceita `Confirmed` e devolve vaga: perder a corrida para o convite cancelaria a vaga confirmada | `Leave` com estado esperado `Waitlisted` (decisão 4) |
| Convidar em lote / promoção automática | Menos trabalho do organizador | Fora da spec; promoção automática foi adiada pelo PRD (§3.9) e notificações não existem | Não-objetivo |

## Consequências

- **Positivas:** o invariante "confirmadas = `ConfirmedCount` ≤ capacidade" segue valendo para convite (mesmo `TryConsume`, mesma transição condicional, mesmo lock); sem migration e sem tabela nova; rollback é reverter o commit (linhas `Waitlisted` já criadas são inofensivas: ignoradas por todas as leituras exceto a fila). Cobertura com Postgres real: entrar x entrar, dois convites pela última vaga, convite x aprovar, convite x solicitar, convite x sair (duas ordens, com conexão externa segurando o lock) e cancelar ocorrência x entrar/convidar sem deadlock.
- **Negativas e dívidas:**
  - **Índice sem `Waitlisted`:** duplicata da espera só é impedida pela checagem sob o lock; um escritor futuro fora do lock a quebraria (gatilho da evolução do item 2).
  - **Sem limite de tamanho da fila, sem posição persistida ou exibida**, sem rejeitar ou remover alguém da fila pelo organizador (a spec só prevê convidar e sair).
  - **Sem notificação** (specs 0018/0019): o usuário só descobre o convite ao abrir a tela.
  - **R7 deixa quem está na fila em desvantagem** sobre quem está fora: quem espera não pode pedir vaga (`already-waitlisted`); precisa sair da fila e pedir, ou esperar o convite. Decisão do responsável.
  - **`leave` é idempotente para qualquer `Cancelled`** (inclusive uma reserva cancelada por outro caminho): devolve `200` sem tocar nada.
  - **Mensagem de `occurrence-closed` do convite** é herdada do Approve (texto sobre aprovar/rejeitar), não específica da espera.
  - **E-mail verificado do convidado não é revalidado** no convite (mesmo padrão do Approve).
  - **Testes de concorrência por timing** nas corridas livres (repetições não provam sozinhas que uma corrida seria detectada); a serialização é provada pelos testes determinísticos com lock externo. Rodada negativa (sem a trava) não executada.
  - **Sem `lock_timeout`** (herdado): disputa forte segura conexões do pool.
  - **`Waitlisted` de ocorrência encerrada fica órfã** (como a P-B do ADR 0014).
- **Impacto em código, operação e time:** `JoinWaitlistUseCase` novo; ações `Invite`/`Leave` no `ReviewReservationUseCase`; `RequestReservationUseCase`, `ListReservationsUseCase` (filtro `Waitlisted`), `ReservationStatusLookup`, `OccurrenceInfoProvider` e `GetMatchDetailsUseCase` ajustados; três rotas novas no `ReservationsController`; contratos `OccurrenceInfo` e `ActiveReservationStatus` em `/Shared`; front em `match-details-view.tsx` e `organizer-reservations-panel.tsx`; **sem migration**.

## Decisões vetáveis para o Bruno

Cada uma reverte mudando só código (nenhuma exige migration); P-1 a P-4 e P-9 já têm resposta do responsável ou seguem a spec, o resto é premissa.

1. **P-1: espera opt-in por rota própria** (confirmada). Alternativa: entrar automaticamente no `409 occurrence-full`.
2. **P-2: manual lotado mostra só a espera na tela; a API aceita `Pending` como na 0010** (resposta B1). Alternativa: a API também recusar `Pending` no manual lotado (muda o contrato da 0010).
3. **P-3: sair da fila permitido com a ocorrência fechada ou cancelada** (diverge do P-A do ADR 0014). Alternativa: exigir ocorrência aberta.
4. **P-4: `/me/reservations` exclui a `Waitlisted` ativa; quem sai aparece em Canceladas.** Alternativa: nova seção "Em espera" (contrato novo).
5. **P-5: elegibilidade exigida na entrada e revalidada no convite.** Alternativa: só no convite.
6. **P-6: `seats-available` recusa a entrada quando há vaga.** Alternativa: permitir entrar mesmo com vaga.
7. **P-7: `already-waitlisted` impede solicitar de novo enquanto na fila** (R7, spec).
8. **P-8: sem limite de fila, sem posição, sem rejeitar da fila pelo organizador** (spec).
9. **P-9: sem regra especial para o organizador:** vale a regra de `Request` (já `Confirmed` e, portanto, `already-reserved`).
10. **Índice com `Waitlisted` (migration)** adiado; decidir quando surgir escritor fora do lock.
11. **Copy** da espera (botão, banner, aba, mensagens) escrita pelo Dev e **não conferida contra o `BRAND.md`** (que traz só uma frase proposta, sem tela de referência).
