# 0021 — Match & organizer reviews

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.
> Escopo confirmado por Bruno em 2026-12-12 (reputação só como agregado na partida; comentário privado), ver seções 11 e 12.

- **Status:** concluída (plano `.plans/0021-match-organizer-reviews-plan.md`)
- **Slug:** match-organizer-reviews
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p2-future-breakdown.md`; `.specs/0006-match-creation.md`, `.specs/0010-reservation-request-auto-approval-capacity.md`, `.specs/0011-reservation-manual-review-cancellation.md`; `.docs/SECURITY.md`

## 1. Escopo

### Dentro do escopo

- Participante com reserva confirmada avalia a **partida/organizador** depois que a ocorrência termina: nota (1–5) + comentário opcional.
- Nota agregada do organizador, exibida nos cards/detalhes de suas partidas (sem perfil público e sem expor o `OrganizerId`) e, com as avaliações recebidas, no `/perfil` do próprio organizador.
- Editar a própria avaliação dentro de uma janela de tempo; não editar depois.

### Fora do escopo

- Avaliação entre jogadores (peer review) — risco de abuso/assédio sem um sistema de moderação; não incluído.
- Organizador avaliar participantes (ex.: marcar "não compareceu") — não pedido, fica como candidata de backlog.
- Resposta pública do organizador à avaliação — não pedido.

## 2. Contexto

"Reviews e reputação" está no `ROADMAP.md` (P2) sem detalhamento no PRD. Esta spec propõe o escopo mais simples e seguro: avaliação unidirecional de quem jogou para quem organizou, sem abrir a porta para avaliação entre pares (que exigiria moderação para não virar assédio).

## 3. Necessidade de negócio

| Item                     | Descrição                                                                                      |
| ------------------------ | ---------------------------------------------------------------------------------------------- |
| Usuário/papel afetado    | Participante que jogou; organizador sendo avaliado                                             |
| Decisão ou ação que muda | Outros usuários decidem participar de uma partida de um organizador com base na reputação dele |
| Resultado esperado       | Nota agregada confiável, baseada só em quem de fato participou                                 |
| Métrica de sucesso       | % de ocorrências encerradas que recebem ao menos uma avaliação                                 |

## 4. Requisitos

| ID  | Requisito                                               | Prioridade | Critério de aceite                                                                                                                                                                                                                                                                   |
| --- | ------------------------------------------------------- | ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| R1  | Avaliar após a ocorrência terminar                      | Must       | Given uma reserva confirmada numa ocorrência já encerrada, When o participante avalia, Then a nota (1–5) e o comentário opcional são salvos                                                                                                                                          |
| R2  | Só quem participou avalia, exceto o próprio organizador | Must       | Given um usuário sem reserva confirmada na ocorrência, When tentar avaliar, Then é recusado. Given o próprio organizador (que também tem uma reserva confirmada automática, `0010` R12), When ele tenta avaliar a própria partida, Then é recusado — ele não pode avaliar a si mesmo |
| R3  | Uma avaliação por participante por ocorrência           | Must       | Given uma avaliação já existente do mesmo usuário na mesma ocorrência, When tentar avaliar de novo, Then atualiza a existente, não cria uma segunda                                                                                                                                  |
| R4  | Nota agregada do organizador                            | Must       | Given avaliações existentes de um organizador, Then a média e o total aparecem nos cards e detalhes das partidas dele, e o organizador vê as avaliações recebidas em `/perfil`                                                                                                       |
| R5  | Editar dentro da janela                                 | Should     | Given uma avaliação enviada há menos de 7 dias, When o autor edita, Then a mudança é aplicada; depois disso, não                                                                                                                                                                     |
| R6  | Avaliação antes do término                              | Must       | Given uma ocorrência que ainda não terminou, When tentar avaliar, Then é recusado                                                                                                                                                                                                    |
| R7  | Comentário privado                                      | Must       | Given uma avaliação com comentário, Then só o organizador avaliado (sem o nome do autor) e o próprio autor o leem; a nota entra na média pública                                                                                                                                     |
| R8  | Ocorrência cancelada não é avaliável                    | Should     | Given uma ocorrência ou partida cancelada, When tentar avaliar ou editar, Then é recusado; avaliações já feitas continuam na média                                                                                                                                                   |

## 5. Fluxos e estados

- **Caminho feliz:** ocorrência termina → participante confirmado avalia → nota entra na média do organizador.
- **Vazio:** organizador sem nenhuma avaliação ainda não mostra nota (não mostra "0 estrelas", mostra "sem avaliações ainda").
- **Carregando:** formulário de avaliação mostra carregando ao enviar.
- **Erro:** tentar avaliar sem ter participado, ou antes do término — mensagens específicas.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** participante pode descartar a avaliação sem enviar.

## 6. Acceptance Criteria

- [ ] Given uma reserva confirmada numa ocorrência encerrada, When avaliar, Then a nota é salva e entra na média do organizador.
- [ ] Given um usuário sem reserva confirmada, When tentar avaliar, Then é recusado.
- [ ] Given o próprio organizador (com sua reserva automática confirmada), When tentar avaliar a própria partida, Then é recusado.
- [ ] Given uma ocorrência ainda não encerrada, When tentar avaliar, Then é recusado.
- [ ] Given um organizador sem avaliações, Then a partida mostra "sem avaliações ainda", não uma nota zerada.

## 7. O que fazer

1. Migration: `Review` (autor, ocorrência, organizador avaliado, nota, comentário, criado em).
2. Endpoints `POST /api/v1/matches/{id}/occurrences/{occurrenceId}/reviews`, `GET …/reviews/mine` e `GET /api/v1/me/reviews/received` (sem rota pública por organizador).
3. Cálculo de média agregada do organizador (consulta ou coluna desnormalizada, decisão de implementação).
4. UI de avaliação (prompt após a ocorrência passar), nota nos cards/detalhes e "Avaliações recebidas" em `/perfil`.

## 8. O que não fazer

- Não implementar avaliação entre jogadores.
- Não implementar resposta pública do organizador.
- Não permitir avaliação de quem não participou.

## 9. Riscos e dependências

| Tipo        | Descrição                                                                                   | Mitigação                                                                                                                                                                         |
| ----------- | ------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Dependência | Depende de `0010`/`0011` (saber quem tem reserva confirmada) e `0006` (organizador existir) | Ordem do mapa já garante isso                                                                                                                                                     |
| Risco       | Comentário de texto livre pode conter conteúdo abusivo                                      | Reaproveitar `UserReport`/moderação (`DATA.md`) para denunciar uma avaliação, se necessário — fora do escopo implementar agora, mas o modelo de dados não impede adicionar depois |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo avaliação válida, tentativa sem participação, tentativa antes do término, edição dentro/fora da janela.
- **Evidência esperada:** suíte de testes passando; nota agregada correta aparecendo no perfil de um organizador de teste.
- **Comportamento observável:** avaliar uma partida muda a média visível do organizador.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                           | Impacto | Bloqueante?                                                                            | Quem decide |
| ----------------------------------------------------------- | ------- | -------------------------------------------------------------------------------------- | ----------- |
| Escopo (reviews só de partida/organizador, sem peer review) | Alto    | Confirmado por Bruno em 2026-12-12 (junto com: sem perfil público; comentário privado) | Bruno       |
| Janela de edição de 7 dias (premissa)                       | Baixo   | Não                                                                                    | Bruno       |

## 12. Refinamento

| Data       | O que mudou                                                                                                                                                                                                                                                                                 | Motivo                                                                                                                                                      |
| ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote)                                                                                                                                                                                                                                               | Segunda spec do épico `p2-future`                                                                                                                           |
| 2026-12-05 | R2 reescrito para impedir o organizador de se autoavaliar                                                                                                                                                                                                                                   | Gap real: o organizador também tem reserva confirmada (`0010` R12), então "só quem participou avalia" permitiria auto-avaliação sem essa exclusão explícita |
| 2026-12-12 | R4 e AC de vazio falam da partida e de `/perfil`; rota pública por organizador trocada por `GET /me/reviews/received`; R7 (comentário privado) e R8 (cancelada) acrescentados; aviso de escopo não confirmado removido; rotas seguem a convenção `/matches/{id}/occurrences/{occurrenceId}` | Decisões do Bruno (quiz, implement-me) e revisão do Advisor (A1, A3)                                                                                        |
