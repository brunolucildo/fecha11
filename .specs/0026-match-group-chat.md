# 0026 — Match group chat

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída (mesclada)
- **Slug:** match-group-chat
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p2-future-breakdown.md`; `.specs/0006-match-creation.md`, `.specs/0010`, `0011`; `.docs/SECURITY.md`, `.docs/DATA.md`

## 1. Escopo

### Dentro do escopo

- Chat de grupo por ocorrência: organizador + todos os participantes com reserva confirmada.
- Enviar/ler mensagens de texto simples.
- Entrada/saída automática do chat conforme a reserva muda (confirmar entra, cancelar/remover sai).
- Histórico do chat disponível enquanto a ocorrência existir (sem expurgo nesta spec).

### Fora do escopo

- Mensagem direta entre dois usuários → `0027-direct-messages`.
- Envio de imagem/arquivo no chat — só texto.
- Moderação ativa (denúncia de mensagem) — o modelo de `UserReport` (`DATA.md`) já existe e pode ser estendido depois; não implementado nesta spec.

## 2. Contexto

"Chat" no `ROADMAP.md` (P2), confirmado por Bruno como cobrindo tanto chat por partida quanto DM. Esta spec cobre o chat por partida: o caso de uso real é combinar detalhes do dia ("vou chegar atrasado", "alguém traz bomba?").

## 3. Necessidade de negócio

| Item                     | Descrição                                                           |
| ------------------------ | ------------------------------------------------------------------- |
| Usuário/papel afetado    | Organizador e participantes confirmados de uma ocorrência           |
| Decisão ou ação que muda | Combinados do dia ficam num lugar só, dentro do contexto da partida |
| Resultado esperado       | Mensagem entregue só a quem está confirmado naquela ocorrência      |
| Métrica de sucesso       | % de ocorrências com ao menos uma mensagem trocada                  |

## 4. Requisitos

| ID  | Requisito                                           | Prioridade | Critério de aceite                                                                                                                                                                                                                                  |
| --- | --------------------------------------------------- | ---------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| R1  | Enviar mensagem                                     | Must       | Given um participante confirmado (ou o organizador) de uma ocorrência, When envia uma mensagem de texto, Then ela aparece no chat para todos os outros membros atuais                                                                               |
| R2  | Ler histórico                                       | Must       | Given um membro atual do chat, When abre a ocorrência, Then vê o histórico de mensagens já trocadas                                                                                                                                                 |
| R3  | Isolamento por ocorrência                           | Must       | Given um usuário sem reserva confirmada na ocorrência **e que não é o organizador dela**, Then ele não vê nem envia mensagens nesse chat                                                                                                            |
| R4  | Entrada automática                                  | Must       | Given uma reserva confirmada (nova ou vinda de aprovação/lista de espera), Then o usuário ganha acesso ao chat imediatamente                                                                                                                        |
| R5  | Saída automática (participantes, não o organizador) | Must       | Given uma reserva cancelada/removida de um participante que **não** é o organizador, Then ele perde acesso ao chat daquela ocorrência (mas o histórico de mensagens já enviadas por ele permanece visível aos demais)                               |
| R9  | Organizador sempre tem acesso                       | Must       | Given o organizador da ocorrência, Then ele sempre tem acesso ao chat, mesmo que cancele sua própria reserva automática (`0011` R6/R7) — acesso de organizador não depende do estado da própria reserva, só da identidade de organizador da partida |
| R6  | Validação de tamanho/conteúdo                       | Must       | Given uma mensagem vazia ou maior que o limite (premissa: 2000 caracteres), When tentar enviar, Then é recusada                                                                                                                                     |

## 5. Fluxos e estados

- **Caminho feliz:** ocorrência confirmada → participantes trocam mensagens → chat fica disponível até a ocorrência (ou indefinidamente, sem expurgo nesta spec).
- **Vazio:** chat sem mensagens mostra "nenhuma mensagem ainda, comece a conversa".
- **Carregando:** histórico mostra carregando ao abrir.
- **Erro:** falha ao enviar mostra erro, mensagem não enviada permanece no campo de digitação (não se perde).
- **Sucesso parcial:** não se aplica — cada mensagem é atômica.
- **Cancelamento/retry:** reenviar após falha.

## 6. Acceptance Criteria

- [ ] Given um participante confirmado, When envia uma mensagem, Then os demais membros a veem.
- [ ] Given um usuário sem reserva confirmada, Then ele não acessa o chat.
- [ ] Given uma reserva recém-confirmada, Then o acesso ao chat é imediato.
- [ ] Given uma reserva cancelada, Then o usuário perde o acesso, mas suas mensagens antigas continuam visíveis aos demais.
- [ ] Given o organizador cancelando sua própria reserva automática, Then ele continua com acesso ao chat (diferente de qualquer outro participante que cancela).

## 7. O que fazer

1. Migration: `MatchChatMessage` (ocorrência, autor, texto, criado em).
2. Verificação de acesso reaproveitando o estado de `MatchReservation` (confirmada = tem acesso) a cada requisição — não uma lista de membros própria e separada, para nunca dessincronizar de `0010`/`0011` — **mais uma checagem explícita de "é o organizador da partida?"**, independente da própria reserva (R9).
3. Endpoint de enviar/listar mensagens por ocorrência.
4. UI de chat na tela de detalhes/gestão da ocorrência.

## 8. O que não fazer

- Não implementar envio de imagem/arquivo.
- Não implementar denúncia/moderação nesta spec.
- Não manter uma lista de membros do chat separada do estado real das reservas (evita dessincronia).

## 9. Riscos e dependências

| Tipo        | Descrição                                                                                                  | Mitigação                                                                                                                                                                                                                                    |
| ----------- | ---------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Dependência | Depende de `0006` (ocorrência existir) e `0010`/`0011` (estado de reserva confirmada)                      | Ordem do mapa já garante isso                                                                                                                                                                                                                |
| Risco       | Conteúdo de mensagem pode incluir dado pessoal trocado voluntariamente entre participantes (ex.: telefone) | Isso é escolha do próprio usuário ao compartilhar; não é a mesma categoria de PII de `SECURITY.md` (que trata de dados do perfil expostos pela plataforma sem escolha do usuário) — registrar essa distinção no `SECURITY.md` ao implementar |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo envio/leitura, isolamento por ocorrência, entrada/saída automática por mudança de estado de reserva.
- **Evidência esperada:** suíte de testes passando; chat real funcionando entre participantes de teste.
- **Comportamento observável:** cancelar a própria reserva remove o acesso ao chat na próxima vez que o usuário tenta abri-lo.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                                                                                                             | Impacto                                                        | Bloqueante? | Quem decide |
| --------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------- | ----------- | ----------- |
| Limite de caracteres por mensagem (premissa: 2000)                                                                                            | Baixo                                                          | Não         | Bruno       |
| Mensagens em tempo real (websocket) ou só ao recarregar/abrir a tela (premissa: igual a `0018`, polling/recarregar, sem websocket nesta spec) | Médio — afeta a sensação de "chat de verdade", não a corretude | Não         | Bruno       |

## 12. Refinamento

| Data       | O que mudou                                                                              | Motivo                                                                                                                                                                  |
| ---------- | ---------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote)                                            | Sétima spec do épico `p2-future`                                                                                                                                        |
| 2026-12-05 | Adicionado R9: organizador sempre tem acesso ao chat, mesmo cancelando a própria reserva | Gap real: o acesso baseado só em `MatchReservation` confirmada faria o organizador perder acesso ao próprio chat ao cancelar sua participação (permitida por `0011` R7) |
