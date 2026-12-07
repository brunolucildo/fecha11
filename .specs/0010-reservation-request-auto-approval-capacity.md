# 0010 — Reservation request, automatic approval & capacity

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** em implementação (ver `.plans/0010-reservation-request-auto-approval-capacity-plan.md`)
- **Slug:** reservation-request-auto-approval-capacity
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-07
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p0-core-mvp-breakdown.md`; `.specs/0005-user-profile-preferences.md`, `.specs/0006-match-creation.md`, `.specs/0009-match-details.md`; `.docs/BUSINESS.md` (regra de negócio mais crítica), `.docs/DATA.md`, `.docs/QA.md`

## 1. Escopo

### Dentro do escopo

- Solicitar participação (reserva) numa ocorrência de partida.
- Validação de status da partida (não cancelada, ainda não encerrada), de faixa etária e de elegibilidade (não reservar a mesma ocorrência duas vezes).
- Caminho de **aprovação automática**: confirma a reserva na hora, se houver capacidade.
- **Trava transacional de capacidade**: a partida nunca excede a capacidade máxima, mesmo sob aprovações simultâneas (a regra de negócio mais crítica do produto, `BUSINESS.md`).
- Caminho de **aprovação manual**: cria a reserva como "pendente" (a ação de aprovar/rejeitar em si é da spec `0011`).
- Reservas pendentes não consomem vaga; só reservas confirmadas consomem.
- Revelação do endereço completo da partida ao participante com reserva confirmada (estende `0009-match-details`).

### Fora do escopo

- Ação do organizador de aprovar/rejeitar uma reserva pendente → `0011-reservation-manual-review-cancellation`.
- Cancelamento de reserva pelo participante ou remoção pelo organizador → `0011`.
- Lista de espera quando a partida está lotada em modo automático — **P1** (`ROADMAP.md`); nesta spec, pedido sem vaga em modo automático é recusado, não entra em espera.
- Notificação por e-mail/in-app do evento de reserva — **P1**.
- "Minhas Partidas" (telas agregadas) → `0012-my-matches`.

## 2. Contexto

Esta é a spec mais crítica do produto: "o backend deve garantir que duas aprovações simultâneas não possam consumir a mesma última vaga" (`BUSINESS.md`). Toda a proposta de valor do Fecha11 — "fechar o time" — depende desta trava funcionar corretamente.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Usuário autenticado solicitando vaga; organizador (modo automático não exige ação dele) |
| Decisão ou ação que muda | Usuário passa de "quer jogar" para "tem vaga garantida" (automático) ou "pedido enviado" (manual) |
| Resultado esperado | Reserva no estado correto, capacidade nunca violada |
| Métrica de sucesso | Tempo médio entre solicitação e confirmação de vaga; % de partidas que fecham o time (`BUSINESS.md`) |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Solicitar reserva numa ocorrência ativa e futura | Must | Given uma ocorrência não cancelada e com data futura, When o usuário solicita reserva, Then uma `MatchReservation` é criada |
| R2 | Recusa para partida cancelada/encerrada | Must | Given uma ocorrência cancelada ou cuja data já passou, When solicitar reserva, Then é recusado com mensagem clara |
| R3 | Validação de faixa etária | Must | Given a idade do usuário (calculada a partir da data de nascimento, `0005-user-profile-preferences`) fora da faixa min/max da partida, When solicitar, Then é recusado explicando o motivo |
| R4 | Não reservar a mesma ocorrência duas vezes | Must | Given uma reserva já existente (pendente ou confirmada) do mesmo usuário na mesma ocorrência, When solicitar de novo, Then é recusado (idempotente — não cria uma segunda reserva) |
| R5 | Aprovação automática com vaga disponível | Must | Given modo de aprovação automática e capacidade disponível, When solicitar, Then a reserva é criada já **confirmada** e a vaga é consumida |
| R6 | Aprovação automática sem vaga disponível | Must | Given modo automático e capacidade esgotada, When solicitar, Then é recusado com mensagem clara de partida lotada (sem lista de espera nesta spec) |
| R7 | Aprovação manual | Must | Given modo de aprovação manual, When solicitar, Then a reserva é criada como **pendente**, sem consumir vaga, aguardando a ação do organizador (`0011`) |
| R8 | **Concorrência na última vaga** | Must | Given uma ocorrência em modo automático com exatamente 1 vaga restante, When duas solicitações chegam simultaneamente para usuários diferentes, Then exatamente uma é confirmada e a outra é recusada por falta de vaga — nunca as duas confirmadas, nunca a capacidade excedida |
| R9 | Reserva pendente não consome vaga | Must | Given reservas pendentes existentes, Then elas não contam para o cálculo de "vagas disponíveis" em nenhuma tela (`0007`/`0008`/`0009`) |
| R10 | Endereço completo revelado após confirmação | Must | Given uma reserva confirmada (automática ou aprovada manualmente), When o participante vê os detalhes da partida, Then o endereço completo aparece (estende `0009`) |
| R11 | "Vagas disponíveis" recalculado de verdade | Must | Given reservas confirmadas existentes, Then `0007`/`0008`/`0009` passam a calcular vagas disponíveis a partir delas (capacidade total − confirmadas), substituindo o proxy "capacidade total" usado antes desta spec |
| R12 | Organizador conta como participante confirmado desde a criação | Must | Given uma partida criada (`0006`) a partir desta spec em diante, Then o organizador já existe como uma `MatchReservation` confirmada na própria ocorrência, consumindo 1 vaga da capacidade total — ele não precisa "solicitar" a própria partida. Esta spec também faz a migration de dados para as partidas criadas **antes** de `0010` existir (backfill: criar a reserva confirmada do organizador para elas também) |
| R13 | Edição da partida com reservas (0006 R8; adicionado em 2026-12-07) | Must | Given capacidade nova menor que as confirmadas, When o organizador edita, Then `409 capacity-below-confirmed`. Given confirmado além do organizador, When muda qualquer campo que não seja descrição, instruções adicionais ou capacidade (>= confirmadas), Then `409 match-frozen`; sem confirmado além do organizador, a edição é livre como na 0006 |

## 5. Fluxos e estados

- **Caminho feliz (automático, com vaga):** usuário solicita → sistema confirma na hora → vê "Você tá dentro!" e o endereço completo.
- **Caminho feliz (manual):** usuário solicita → vê "Pedido enviado, aguardando o organizador" → aguarda `0011`.
- **Vazio:** não se aplica.
- **Carregando:** botão de solicitar mostra carregando durante a chamada.
- **Erro:** partida cancelada/encerrada, fora da faixa etária, já reservado, sem vaga (automático) — cada um com mensagem específica, no tom de `BRAND.md`.
- **Sucesso parcial:** não se aplica — a confirmação (ou recusa) é atômica.
- **Cancelamento/retry:** não se aplica nesta spec (cancelamento é `0011`).

## 6. Acceptance Criteria

- [ ] Given uma ocorrência futura e ativa em modo automático com vaga, When solicitar, Then a reserva é confirmada na hora e a vaga é consumida.
- [ ] Given a mesma situação em modo manual, When solicitar, Then a reserva fica pendente, sem consumir vaga.
- [ ] Given uma ocorrência em modo automático sem vaga, When solicitar, Then é recusado.
- [ ] Given um usuário fora da faixa etária, When solicitar, Then é recusado.
- [ ] Given um usuário que já tem reserva na ocorrência, When solicitar de novo, Then é recusado sem criar segunda reserva.
- [ ] Given uma ocorrência com 1 vaga e duas solicitações simultâneas de usuários diferentes em modo automático, When ambas chegam ao mesmo tempo, Then exatamente uma é confirmada.
- [ ] Given uma reserva confirmada, When ver os detalhes da partida, Then o endereço completo aparece.
- [ ] Given reservas pendentes e confirmadas misturadas, Then "vagas disponíveis" conta só as confirmadas.
- [ ] Given uma partida nova criada após esta spec existir, Then o organizador já aparece como participante confirmado, sem precisar solicitar.
- [ ] Given partidas criadas antes desta spec existir (via `0006` isolada), When a migration de backfill desta spec rodar, Then o organizador delas também passa a ter uma reserva confirmada.

## 7. O que fazer

1. Migration: `MatchReservation` (estado: Pendente/Confirmada/Rejeitada/Cancelada/Removida/EmEspera — todos os estados do enum já modelados em `DATA.md`, mesmo que esta spec só produza Pendente/Confirmada), incluindo uma migration de dados (backfill) que cria a reserva confirmada do organizador para toda partida já existente (R12).
2. Ao criar uma partida (`0006`), passar a criar também a reserva confirmada do organizador na mesma transação (R12).
3. Endpoint `POST /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations`.
4. **Transação com trava de concorrência** (ex.: lock otimista por linha ou transação serializável sobre a contagem de confirmadas da ocorrência) garantindo R8 — este é o núcleo técnico da spec; o teste de integração que dispara duas solicitações concorrentes (R8/AC correspondente) é obrigatório e não pode ser dispensado.
5. Validações de elegibilidade (status da partida, faixa etária, duplicidade) na camada Application, antes de tentar consumir vaga.
6. Atualizar os endpoints de `0007`/`0008`/`0009` para calcular vagas disponíveis a partir de `MatchReservation` confirmadas, removendo o proxy documentado nessas specs.
7. Atualizar `0009-match-details` para revelar endereço completo quando houver reserva confirmada do usuário atual.
8. Botão de solicitar reserva na tela de detalhes (antes "em breve"/desabilitado em `0009`), agora funcional.

## 8. O que não fazer

- Não implementar lista de espera (P1).
- Não implementar a ação de aprovar/rejeitar pelo organizador (isso é `0011`).
- Não implementar notificação por e-mail/in-app do evento (P1).
- Não permitir, sob nenhuma circunstância, que a contagem de reservas confirmadas ultrapasse a capacidade total.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Precisa da data de nascimento do usuário (`0005`) para validar faixa etária | Adicionar `0005` como dependência explícita desta spec no mapa (ela não dependia antes) |
| Risco crítico | Condição de corrida na última vaga é a forma mais provável de a regra de negócio mais importante do produto falhar silenciosamente | Teste de integração dedicado disparando chamadas concorrentes reais contra o banco (não mock), como exigido por `TESTING.md`; revisão do Advisor (papel habilitado em `RULES.md` §10) focada especificamente neste ponto antes do commit |
| Risco | Mudar o cálculo de "vagas disponíveis" nas specs 0007/0008/0009 depois de implementadas pode exigir ajuste nelas | Já documentado como mudança esperada nos próprios riscos dessas specs; não é retrabalho surpresa |
| Dependência | `0006` ainda não cria `MatchReservation` (a entidade só nasce aqui) — por isso R12 inclui o backfill para partidas criadas antes de `0010` existir | Migration de backfill roda uma vez, na implementação desta spec |
| Risco | R6 (recusa simples quando lotado) é estendido por `0017-match-waitlist` (épico `p1-mvp-completion`), que adiciona a opção de entrar na lista de espera no mesmo ponto | Não é retrabalho surpresa — já registrado como dependência de `0017` |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo cada requisito, com destaque para o teste de concorrência (R8) contra banco real.
- **Evidência esperada:** suíte de testes passando, incluindo o teste de concorrência rodado múltiplas vezes (para reduzir a chance de um falso positivo por sorte de timing).
- **Comportamento observável:** solicitar reserva numa partida automática com vaga confirma na hora; numa com modo manual, fica pendente.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Mecanismo exato da trava de concorrência (lock otimista com retry vs. transação serializável vs. `SELECT ... FOR UPDATE`) | Médio — é uma decisão de implementação, não de comportamento observável | Não — qualquer um que satisfaça R8/AC serve; registrar a escolha real como ADR ao implementar (`RULES.md` §5, altera estratégia de dados). **Resolvida em 2026-12-07:** ADR 0013 (`proposto`) | Quem implementa, com revisão do Advisor |
| O organizador pode cancelar a própria reserva automática (R12) e continuar como organizador, sem jogar? (premissa: sim, é só mais uma reserva confirmada, cancelável como qualquer outra via `0011`) | Baixo | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Décima spec do épico `p0-core-mvp`, primeira da Fase 2 |
| 2026-12-05 | Adicionado R12 (organizador conta como participante confirmado, com backfill para partidas já criadas por `0006`); adicionada dependência explícita de `0005` (faixa etária); 2 novos itens de Acceptance Criteria; risco e pergunta aberta correspondentes | Gap descoberto durante o refinamento: nada definia se o organizador precisava "solicitar" a própria partida, nem de onde viria a data de nascimento para validar R3 |
| 2026-12-05 | Registrada nota cruzada de que `0017` (épico `p1-mvp-completion`) estende R6 | Rastreabilidade entre épicos, descoberta ao planejar o P1 |
| 2026-12-07 | Adicionado **R13** (edição da partida com reservas, 0006 R8): capacidade < `ConfirmedCount` → `409 capacity-below-confirmed` (checado antes do congelamento); havendo confirmado além do organizador, só descrição, instruções adicionais e capacidade (≥ confirmadas) mudam, o resto → `409 match-frozen`. **Leitura adotada, vetável pelo Bruno:** a capacidade **não** faz parte do congelamento e continua editável, porque a nota da 0006 R8 a lista em cláusula própria. A leitura de `ConfirmedCount` e da existência de confirmado além do organizador acontece sob a trava da ocorrência | A 0006 R8 deixou o congelamento por reservas para esta spec; o plano o incorporou |
| 2026-12-07 | Decisões do responsável (resposta explícita): **D1** entidade `MatchReservation` no módulo Reservations, `ConfirmedCount` em `MatchOccurrence` com `CHECK`, contrato em `/Shared` (alternativa "tudo em Matches" descartada); **P1** usuário sem data de nascimento em partida com `MinAge`/`MaxAge` recebe `422 birth-date-required`, sem limite de idade não exige; **0006 R8** a 0010 implementa o congelamento descrito em R13 | Pendências bloqueantes levantadas pelo Advisor ao validar o plano |
| 2026-12-07 | Refinamentos de implementação (detalhe no plano e no ADR 0013): R3 idade calculada na **data da ocorrência**, fuso America/Sao_Paulo (P5); a comparação de congelamento usa valores normalizados (trim do nome, UF maiúscula, horários em UTC, preço nulo se gratuita, enum sem diferenciar caixa), então reenviar o mesmo corpo não dá `409`; o endereço é comparado **ordinalmente** (trim só no nome); **`MinimumPlayers` também congela** com confirmado além do organizador (não estava na lista de campos livres; vetável); `capacity-exceeded` do exemplo de `API.md` passa a `occurrence-full`; organizador é reserva confirmada na criação (`CreateMatchUseCase`) e por backfill; sem rate limit novo (P3); escalação por contagem, sem nomes (P4); front: manual lotado mantém o botão habilitado, CEP exibido só com dígitos, `already-reserved` num retry tratado como sucesso | Decisões tomadas na implementação; as vetáveis estão listadas no ADR 0013 |
| 2026-12-07 | Mecanismo da trava registrado como ADR 0013 (`proposto`): contador + `CHECK` + `UPDATE` condicional atômico sob lock de linha (`FOR NO KEY UPDATE`) | Resolve a pergunta aberta da seção 11 (mecanismo exato da trava); ADR aguarda decisão do responsável |
