# 0027 — Direct messages

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída (mesclada)
- **Slug:** direct-messages
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p2-future-breakdown.md`; `.specs/0003-login-session-protected-routes.md`, `.specs/0005-user-profile-preferences.md`; `.docs/SECURITY.md`

## 1. Escopo

### Dentro do escopo

- Mensagem direta (1:1) entre dois usuários, independentemente de partida.
- Iniciar conversa **só por contexto compartilhado** (decisão de Bruno, 2026-12-12): com o organizador de uma partida, com um membro confirmado de um grupo em comum ou, sendo organizador, com um participante da própria partida; o destinatário é identificado por id opaco (não há perfil público). Depois de iniciada, a conversa existe por si.
- Aviso agregado de mensagem nova (feed e push, sem e-mail), como no chat da partida (R9).
- Bloquear um usuário (deixar de receber mensagens dele).
- Denunciar uma conversa/mensagem (reaproveitando `UserReport`, `DATA.md`).

### Fora do escopo

- Chat de grupo de partida → `0026` (spec separada).
- Grupo de DM com mais de 2 pessoas — só 1:1 nesta spec.
- Mensagem de imagem/arquivo — só texto.

## 2. Contexto

"Chat" no `ROADMAP.md` (P2), confirmado por Bruno como cobrindo DM além do chat de partida. DM tem uma superfície de abuso maior que o chat por partida (que é limitado ao contexto de quem já vai jogar junto), por isso esta spec já inclui bloqueio e denúncia desde o início, não como adição posterior.

## 3. Necessidade de negócio

| Item                     | Descrição                                                                                                                          |
| ------------------------ | ---------------------------------------------------------------------------------------------------------------------------------- |
| Usuário/papel afetado    | Qualquer usuário autenticado                                                                                                       |
| Decisão ou ação que muda | Usuários combinam detalhes fora do contexto de uma partida específica (ex.: perguntar algo a um organizador antes de se inscrever) |
| Resultado esperado       | Conversa privada, com controle de quem pode falar com quem                                                                         |
| Métrica de sucesso       | % de usuários que iniciam ao menos uma conversa                                                                                    |

## 4. Requisitos

| ID  | Requisito              | Prioridade | Critério de aceite                                                                                                                                                       |
| --- | ---------------------- | ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| R1  | Iniciar conversa       | Must       | Given dois usuários autenticados, When um inicia uma conversa com o outro, Then uma conversa 1:1 é criada (ou reaberta, se já existir uma entre eles)                    |
| R2  | Enviar/ler mensagem    | Must       | Given uma conversa existente, When um dos dois envia uma mensagem, Then o outro consegue lê-la                                                                           |
| R3  | Isolamento da conversa | Must       | Given um terceiro usuário, Then ele nunca acessa uma conversa da qual não faz parte                                                                                      |
| R4  | Bloquear usuário       | Must       | Given um usuário bloqueado, When ele tenta enviar uma nova mensagem, Then é recusado (mensagens antigas continuam visíveis para quem bloqueou, se ele quiser revisá-las) |
| R5  | Desbloquear            | Must       | Given um usuário bloqueado anteriormente, When quem bloqueou desfaz o bloqueio, Then mensagens voltam a ser possíveis                                                    |
| R6  | Denunciar conversa     | Must       | Given uma conversa, When um dos participantes denuncia, Then um `UserReport` é criado (reaproveitando `DATA.md`), para moderação futura                                  |
| R7  | Validação de conteúdo  | Must       | Given uma mensagem vazia ou maior que o limite (premissa: 2000 caracteres), When tentar enviar, Then é recusada                                                          |

## 5. Fluxos e estados

- **Caminho feliz:** usuário A inicia conversa com B → trocam mensagens.
- **Vazio:** lista de conversas vazia mostra estado dedicado; conversa sem mensagem ainda mostra "diga oi".
- **Carregando:** histórico mostra carregando ao abrir.
- **Erro:** tentar mensagem para quem bloqueou você — mensagem clara, sem revelar que foi bloqueado especificamente (evita retaliação; só diz "não foi possível enviar").
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** reenviar após falha.

## 6. Acceptance Criteria

- [ ] Given dois usuários, When um inicia conversa com o outro, Then a mesma conversa é reaberta se tentarem de novo (não duplica).
- [ ] Given um terceiro usuário, Then ele nunca acessa a conversa de outros dois.
- [ ] Given um usuário bloqueado, When tenta mandar mensagem, Then é recusado sem revelar o motivo exato ao bloqueado.
- [ ] Given uma denúncia de conversa, Then um `UserReport` é criado.

## 7. O que fazer

1. Migration: `Conversation`, `ConversationMessage`, `UserBlock`.
2. Endpoints de iniciar/listar conversas, enviar/ler mensagens, bloquear/desbloquear, denunciar.
3. Verificação de bloqueio antes de permitir o envio.
4. UI de lista de conversas + tela de conversa individual.

## 8. O que não fazer

- Não implementar grupo de DM com mais de 2 pessoas.
- Não revelar ao usuário bloqueado que ele foi especificamente bloqueado (mensagem genérica de falha).
- Não permitir que um terceiro acesse uma conversa alheia.

## 9. Riscos e dependências

| Tipo        | Descrição                                                                                                                                                   | Mitigação                                                                               |
| ----------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------- |
| Dependência | Depende de `0003` (sessão) e `0005` (nome de exibição do outro usuário); o contexto compartilhado usa `0010` (reservas), `0024` (grupos) e `0006` (partida) | Ordem do mapa já garante isso                                                           |
| Risco       | Maior superfície de abuso que o chat por partida (conversa não ligada a contexto de jogo)                                                                   | Bloqueio e denúncia fazem parte do escopo desde o início (R4/R6), não ficam para depois |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo início de conversa, envio/leitura, isolamento, bloqueio/desbloqueio e denúncia.
- **Evidência esperada:** suíte de testes passando; conversa real funcionando entre dois usuários de teste.
- **Comportamento observável:** bloquear um usuário impede novas mensagens dele imediatamente.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                                  | Impacto                                                                                                                                                                                                                                                                                           | Bloqueante?                   | Quem decide |
| ------------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------- | ----------- |
| Limite de caracteres por mensagem (premissa: 2000, igual a `0026`) | Baixo                                                                                                                                                                                                                                                                                             | Não                           | Bruno       |
| Quem pode iniciar DM com quem                                      | **Decidido (Bruno, 2026-12-12): só por contexto compartilhado** (organizador de partida, membro de grupo em comum, participante da própria partida do organizador); substitui a premissa "qualquer usuário com qualquer outro"                                                                    | Resolvido                     | Bruno       |
| `UserReport` (R6)                                                  | **Decidido (Bruno, 2026-12-12):** não existe no código; criar a tabela mínima `UserReports` com o texto denunciado preservado como evidência, sem tela de moderação. Retenção da evidência: A DEFINIR (Bruno), bloqueante para a spec de exclusão de conta e para o lançamento com usuários reais | Resolvido (retenção pendente) | Bruno       |
| R9 Aviso de mensagem nova                                          | **Decidido (Bruno, 2026-12-12):** aviso agregado (uma notificação por conversa até abrir; feed e push, sem e-mail, sem texto) e polling de ~10 s                                                                                                                                                  | Resolvido                     | Bruno       |

## 12. Refinamento

| Data       | O que mudou                                                                                                                | Motivo                                     |
| ---------- | -------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------ |
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote)                                                                              | Oitava spec do épico `p2-future`           |
| 2026-12-05 | Auditada via `refine-spec`; sem achados que exigissem mudança (bloqueio/denúncia já cobriam o principal risco de abuso)    | Checklist já estava satisfeito             |
| 2026-12-12 | Iniciar só por contexto compartilhado (sem perfil público), tabela `UserReports` criada por esta spec, aviso agregado (R9) | Decisões de Bruno no quiz da implementação |
