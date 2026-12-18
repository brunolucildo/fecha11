# 0020 — Push notifications

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída (2026-12-18). Implementada em 2026-12-12 (ADR 0024 aceito); Bruno gerou o par VAPID de produção, configurou as variáveis no Render e deu a spec por finalizada.
- **Slug:** push-notifications
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p2-future-breakdown.md`; `.specs/0018-in-app-notifications.md`; `.docs/BUSINESS.md` (PRD "push notifications são melhoria futura")

## 1. Escopo

### Dentro do escopo

- Terceiro canal de entrega para os mesmos 8 eventos já definidos em `0018` (nenhum evento novo).
- Opt-in de notificação push (permissão do navegador/PWA), já que o Fecha11 é uma PWA, não um app nativo — usa a Push API web (ou FCM por trás dela).
- Desativar push a qualquer momento (opt-out).

### Fora do escopo

- Qualquer evento novo que não exista em `0018`.
- Push nativo de app de loja (iOS/Android) — o Fecha11 é PWA; a Push API web é o mecanismo, compatível com os navegadores/SOs que a suportam.

## 2. Contexto

PRD já previa "notificações push são um aprimoramento futuro" — este é o momento de entregá-las, reaproveitando os gatilhos de `0018` em vez de redefini-los.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Qualquer usuário autenticado que opte por push |
| Decisão ou ação que muda | Usuário recebe o evento mesmo com o app fechado |
| Resultado esperado | Push entregue para quem optou, silenciosamente ignorado para quem não optou |
| Métrica de sucesso | % de usuários que ativam push; tempo de reação ao evento |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Opt-in de push | Must | Given um usuário sem push ativado, When ele aceita a permissão do navegador, Then o dispositivo é registrado para receber push |
| R2 | Push para os 8 eventos de `0018` | Must | Given qualquer um dos eventos de `0018`, When o usuário tem push ativado, Then ele recebe uma notificação push correspondente |
| R7 | Texto da notificação nunca expõe dado sensível | Must | Given qualquer evento (ex.: reserva confirmada, que em `0010` R10 libera o endereço completo), When o texto do push é montado, Then ele nunca inclui endereço completo, telefone ou outro dado de `SECURITY.md` — a notificação push aparece na tela de bloqueio do dispositivo, visível a qualquer um por perto; o dado completo só aparece depois de abrir o app autenticado |
| R3 | Sem push para quem não optou | Must | Given um usuário sem push ativado, Then nenhuma tentativa de push é feita para ele (ele continua recebendo in-app/e-mail normalmente) |
| R4 | Opt-out | Must | Given um usuário com push ativado, When ele desativa, Then para de receber, sem perder os outros canais |
| R5 | Múltiplos dispositivos | Should | Given um usuário logado em mais de um dispositivo/navegador, Then cada um pode ativar push independentemente |
| R6 | Falha de entrega não quebra o evento | Must | Given uma falha ao entregar o push (token expirado, navegador bloqueou), Then a ação original que gerou o evento não é afetada |

## 5. Fluxos e estados

- **Caminho feliz:** usuário ativa push → evento ocorre → recebe a notificação push, mesmo com a aba fechada.
- **Vazio:** não se aplica.
- **Carregando:** não se aplica (processo em segundo plano).
- **Erro:** permissão negada pelo navegador — UI explica que push não vai funcionar, sem travar o resto do app.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** opt-out a qualquer momento (R4).

## 6. Acceptance Criteria

- [ ] Given um usuário que ativou push, When qualquer um dos 8 eventos ocorre, Then ele recebe a notificação push.
- [ ] Given um usuário sem push, Then nenhuma tentativa de envio é feita para ele.
- [ ] Given um token de push expirado/inválido, When o envio falhar, Then o evento original (ex.: aprovação de reserva) continua funcionando normalmente.
- [ ] Given o evento de reserva confirmada (que libera endereço completo em `0010`), When o push é montado, Then o texto não contém o endereço completo nem outro dado sensível.

## 7. O que fazer

1. Registro de dispositivo/token de push (tabela própria, associada ao usuário, suportando múltiplos tokens por usuário).
2. Assinar o mesmo contrato de eventos de `0018` (sem duplicar a lógica de "quando notificar").
3. Serviço de envio via Web Push API (VAPID) ou FCM por trás dela.
4. UI de opt-in/opt-out (configuração de notificações).

## 8. O que não fazer

- Não criar evento novo fora dos 8 já definidos em `0018`.
- Não notificar quem não deu permissão.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Depende do contrato de eventos de `0018` já existir | Ordem do mapa já garante isso |
| Dependência | Provedor de push (VAPID/FCM) precisa de chaves provisionadas | Em teste automatizado, usar fake/stub do envio |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração verificando que cada evento de `0018` dispara uma tentativa de push só para usuários com opt-in.
- **Evidência esperada:** suíte de testes passando; push real recebido num navegador de teste.
- **Comportamento observável:** desativar push para de gerar notificações, sem afetar in-app/e-mail.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Provedor exato (Web Push API direta com VAPID vs. Firebase Cloud Messaging) | Baixo — decisão de implementação | Não | Quem implementa |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Primeira spec do épico `p2-future` |
| 2026-12-05 | Adicionado R7: texto do push nunca expõe dado sensível | Gap real: push aparece na tela de bloqueio, visível a terceiros; o evento de reserva confirmada (`0010`) libera endereço completo, que não pode vazar nesse contexto |
| 2026-12-18 | Status `concluída` | Bruno provisionou as `VAPID_*` no Render e finalizou a spec |
