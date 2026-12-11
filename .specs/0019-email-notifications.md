# 0019 — Email notifications

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** em implementação (ver plano `.plans/0019-email-notifications-plan.md`; PR a abrir)
- **Slug:** email-notifications
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p1-mvp-completion-breakdown.md`; `.specs/0018-in-app-notifications.md`, `.specs/0002-user-registration-email-verification.md` (infraestrutura de e-mail já criada); `.docs/BUSINESS.md` (PRD §3.14), `.docs/INTEGRATIONS.md`

## 1. Escopo

### Dentro do escopo

- Envio por e-mail (Resend) dos mesmos 8 eventos de `0018`, reaproveitando os mesmos gatilhos (não um novo conjunto de regras de "quando notificar").
- Template de e-mail por tipo de evento, no tom de voz de `BRAND.md`.
- Job Hangfire de envio assíncrono (reaproveitando a infraestrutura já criada em `0002`).

### Fora do escopo

- Qualquer gatilho novo que não exista em `0018` — esta spec só adiciona o canal, não novos eventos.
- Preferência do usuário de desativar e-mail por tipo de evento — não pedido.

## 2. Contexto

PRD pede os mesmos 8 eventos tanto in-app quanto por e-mail (`BUSINESS.md` §3.14). Em vez de duplicar a lógica de "quando notificar" (já resolvida em `0018`), esta spec só adiciona o canal de e-mail em cima da mesma fonte de eventos.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Qualquer usuário autenticado |
| Decisão ou ação que muda | Usuário fica sabendo de eventos importantes mesmo sem abrir o app |
| Resultado esperado | E-mail recebido para cada um dos 8 eventos, com conteúdo claro |
| Métrica de sucesso | Entregabilidade dos e-mails (taxa de envio bem-sucedido via Resend) |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | E-mail para cada um dos 8 eventos | Must | Given qualquer um dos eventos de `0018` (R1–R8), Then um e-mail correspondente é enfileirado para o destinatário certo |
| R2 | Template por tipo de evento | Must | Given um evento, Then o e-mail usa um template específico para aquele tipo (não um texto genérico "você tem uma notificação") |
| R3 | Envio assíncrono | Must | Given um evento disparado, Then o envio do e-mail não bloqueia a resposta da ação que o originou (ex.: aprovar uma reserva não espera o e-mail sair para responder ao organizador) |
| R4 | Falha de envio não quebra o evento original | Must | Given uma falha no envio do e-mail (Resend fora do ar), Then a ação original (ex.: aprovação da reserva) continua válida; só o e-mail falha, isoladamente |
| R5 | Conteúdo no tom de marca | Must | Given qualquer template, Then o texto segue o tom de voz de `BRAND.md` (vocabulário do futebol amador, não jargão de SaaS) |
| R6 | Link de volta ao recurso | Must | Given um e-mail de evento, Then ele contém um link direto para a partida/reserva relacionada, reaproveitando a exigência de login de `0009` |

## 5. Fluxos e estados

- **Caminho feliz:** evento ocorre (mesmo gatilho de `0018`) → e-mail enfileirado → Resend envia → usuário recebe com link para a partida.
- **Vazio:** não se aplica.
- **Carregando:** não se aplica (processo assíncrono, sem UI própria).
- **Erro:** falha de envio é registrada (log/observabilidade, `OBSERVABILITY.md`), sem expor erro técnico ao usuário e sem reverter a ação original.
- **Sucesso parcial:** não se aplica — cada e-mail é um envio independente por evento.
- **Cancelamento/retry:** reenvio não é exposto ao usuário nesta spec (diferente do e-mail de verificação, que tem reenvio manual); falha de e-mail de notificação não bloqueia nada, só não é reenviada automaticamente além da política padrão do job.

## 6. Acceptance Criteria

- [ ] Given cada um dos 8 eventos, When ocorrer, Then um e-mail correspondente é enfileirado para o destinatário certo, com o template certo.
- [ ] Given uma falha simulada do Resend, When um evento ocorre, Then a ação original (ex.: aprovação) continua funcionando normalmente.
- [ ] Given um e-mail de evento, Then o link leva à partida/reserva relacionada, exigindo login como qualquer link de `0009`.

## 7. O que fazer

1. Assinar o mesmo contrato/evento de `0018` (não duplicar a lógica de "quando notificar").
2. Templates de e-mail por tipo de evento (Resend + React Email ou equivalente), seguindo `BRAND.md`.
3. Job Hangfire de envio, reaproveitando a infraestrutura de `0002`.
4. Tratamento de falha isolado (log, sem propagar erro para a ação original).

## 8. O que não fazer

- Não criar uma segunda fonte de verdade de "quando notificar" — reaproveitar exatamente os gatilhos de `0018`.
- Não bloquear a ação original esperando o e-mail ser enviado.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Depende de `0018` (contrato de eventos) e da infraestrutura de e-mail de `0002` (Hangfire + Resend) | Ordem do mapa já garante isso — última spec do épico |
| Dependência | Resend precisa estar provisionado (`INTEGRATIONS.md` deixa cota/chave como passo manual) | Em teste automatizado, usar fake/stub (`TESTING.md`) |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo cada um dos 8 eventos gerando o e-mail certo (com fake do Resend), e o teste de falha isolada (R4).
- **Evidência esperada:** suíte de testes passando; e-mail real recebido em ambiente de teste/dev para ao menos um evento de cada tipo.
- **Comportamento observável:** aprovar uma reserva gera tanto a notificação in-app (`0018`) quanto o e-mail correspondente.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Agrupar múltiplos eventos próximos num único e-mail (digest) em vez de um e-mail por evento (premissa: um e-mail por evento, sem agrupamento nesta spec) | Baixo | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Sétima e última spec do épico `p1-mvp-completion` |
| 2026-12-05 | Auditada via `refine-spec`; sem achados que exigissem mudança | Checklist já estava satisfeito |
| 2026-12-11 | Planejada e implementada em `.plans/0019-email-notifications-plan.md`; ADR 0020 `proposto`. **Desvio da letra da spec ("Job Hangfire de envio"):** em vez de um job por e-mail, a linha de `Notification` funciona como outbox e um job recorrente (1 min) a envia, para cobrir os nove tipos (inclusive o lembrete, gravado por SQL cru) com uma fonte única do evento | Publisher síncrono sem hook "depois do commit"; ver ADR 0020 |
| 2026-12-11 | Premissas registradas: um e-mail por evento sem digest (P-1); sem opt-out (P-2, dívida LGPD/UX); sem backfill, linhas legadas `None` (P-3); hibernação do Render atrasa e-mails (P-4); remetente `Fecha11 <notificacoes@fecha11.app>` ainda a verificar no Resend (P-5); `FRONTEND_URL` https obrigatória fora de `Development`; retry com espera de 1 e 5 min entre as 3 tentativas, TTL 24 h, órfão 15 min. **Evidência "e-mail real recebido" (§10) é verificação manual do responsável** após provisionar o Resend e o domínio | Decisões do Advisor/Dev; cota do Resend continua A DEFINIR |
