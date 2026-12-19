# Breakdown — P1 MVP Completion

- **Épico:** p1-mvp-completion
- **Data:** 2026-12-05
- **Status:** specs criadas
- **Prompt original:** "Quebrar o P1 (MVP Completion) do Fecha11", escopo listado em `.docs/ROADMAP.md`: partidas recorrentes, ocorrências individuais, mapa interativo, upload de imagens, lista de espera, notificações in-app, notificações por e-mail, compartilhamento de partida.

## 1. Objetivo

Completar o MVP com o que o P0 deliberadamente deixou para depois: recorrência de partidas, mapa, imagens reais, lista de espera e notificações — sobre a base de fundação, autenticação, partidas e reservas já entregue pelo épico `p0-core-mvp`.

## 2. Decisões compartilhadas

Herdadas de `p0-core-mvp-breakdown.md` (stack, organização por módulo, convenções de API, testes, design, idioma) — não repetidas aqui. Específicas deste épico:

| Decisão                                | Valor                                                                                                                                                                                                          | Origem                                         |
| -------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------- |
| "Compartilhamento de partida"          | Já entregue por `0009-match-details` (P0), patch nesta sessão (Web Share API/WhatsApp + Open Graph); o link curto e a página pública `/p/[code]` vieram depois, na spec `0038-shareable-match-link` (ADR 0038) | Achado durante esta quebra; não vira spec nova |
| Promoção automática da lista de espera | Fora do escopo — o próprio PRD (§3.9) já adia isso para "uma iteração futura"                                                                                                                                  | `BUSINESS.md`/PRD §3.9                         |
| Upload de imagem                       | Supabase Storage (já decidido em `INTEGRATIONS.md`)                                                                                                                                                            | `INTEGRATIONS.md`                              |

## 3. Specs (ordem de implementação)

| Ordem | Spec                                        | Capacidade                                                                                                                    | Depende de                   | Paralelo com           | Tamanho | Status                                                                                               |
| ----- | ------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------- | ---------------------------- | ---------------------- | ------- | ---------------------------------------------------------------------------------------------------- |
| 0013  | `0013-match-recurrence-creation`            | Configurar recorrência ao criar partida (diária/semanal/quinzenal/mensal), gerando N ocorrências independentes                | 0006, 0010                   | 0015, 0016, 0017       | G       | concluída (mesclada na `main`, PR #21)                                                               |
| 0014  | `0014-match-occurrence-independent-editing` | Editar uma ocorrência individual ou a série inteira, sem afetar as demais sem querer                                          | 0013                         | 0018                   | G       | concluída (mesclada na `main`, PR #22)                                                               |
| 0015  | `0015-match-image-upload`                   | Upload de imagem própria (a seleção de imagem do Google Places foi retirada em 2026-12-18, ADR 0039), substituindo o fallback | 0006                         | 0013, 0014, 0016, 0017 | M       | concluída (mesclada na `main`, PR #30; a foto do Google Places foi retirada em 2026-12-18, ADR 0039) |
| 0016  | `0016-interactive-map`                      | Mapa com pins das partidas descobertas, reaproveitando filtros de `0008`                                                      | 0008                         | 0013, 0014, 0015, 0017 | M       | concluída (mesclada na `main`, PRs #28 e #29)                                                        |
| 0017  | `0017-match-waitlist`                       | Entrar na lista de espera quando a partida está lotada; organizador convida manualmente quando libera vaga                    | 0010, 0011                   | 0013, 0014, 0015, 0016 | G       | concluída (mesclada na `main`, PR #23)                                                               |
| 0018  | `0018-in-app-notifications`                 | Feed de notificações in-app para os 8 eventos de `BUSINESS.md`/PRD §3.14                                                      | 0006, 0010, 0011, 0014, 0017 | —                      | G       | concluída (mesclada na `main`, PR #24)                                                               |
| 0019  | `0019-email-notifications`                  | Mesmos eventos de `0018`, entregues por e-mail (Resend)                                                                       | 0018                         | —                      | M       | concluída (mesclada na `main`, PR #25)                                                               |

Nota (2026-12-10): a 0013 desbloqueia a 0014 (editar ocorrência/série; precisa tratar o `409 series-not-supported` e decidir se persiste o padrão de recorrência, ADR 0016) e a 0029 (`.plans/p2-future-breakdown.md`: a série é 1 `Match`, o que casa com a regra de contar por partida). As specs 0015, 0016 e 0017 já podiam andar em paralelo com a 0013.

Nota (2026-12-11): a 0014 está implementada (código e testes concluídos; em implementação até o commit/PR; ADR 0017 aceito) e **desbloqueia a 0018** (as notificações de edição/cancelamento dependem da 0014 e da 0017). O `409 series-not-supported` da 0013 foi substituído por `series-scope-required`; o override por ocorrência (preço/aprovação/local por data) ficou como spec futura, sem item no mapa P1.

Nota (2026-12-11): a 0018 está implementada (código e testes concluídos; em implementação até o commit/PR; ADR 0019 aceito) e **desbloqueia a 0019** (e-mail): a 0019 deve reaproveitar os gatilhos já publicados pelos fluxos de reserva/partida, usando a linha de `Notification` como fonte única do evento (envio depois do commit por job com `notificationId`, ou outbox aditivo) e o `NotificationRenderer` como montador de texto reaproveitável. Também estende o contrato os futuros push (0020) e 0023. Premissas P-1 a P-10 e a hibernação do Render free no ADR 0019.

## 4. Dependências

```mermaid
graph TD
  S0006 --> S0013
  S0010 --> S0013
  S0013 --> S0014
  S0006 --> S0015
  S0008 --> S0016
  S0010 --> S0017
  S0011 --> S0017
  S0006 --> S0018
  S0010 --> S0018
  S0011 --> S0018
  S0014 --> S0018
  S0017 --> S0018
  S0018 --> S0019
```

## 5. Rastreabilidade do prompt

| Item do ROADMAP (P1)                             | Spec                                                                                                                                                                                     |
| ------------------------------------------------ | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Partidas recorrentes                             | 0013                                                                                                                                                                                     |
| Ocorrências individuais (editar uma vs. a série) | 0014                                                                                                                                                                                     |
| Mapa interativo                                  | 0016                                                                                                                                                                                     |
| Upload de imagens                                | 0015                                                                                                                                                                                     |
| Lista de espera                                  | 0017                                                                                                                                                                                     |
| Notificações in-app                              | 0018                                                                                                                                                                                     |
| Notificações por e-mail                          | 0019                                                                                                                                                                                     |
| Compartilhamento de partida                      | **Já entregue em `0009-match-details` (P0)**, patch nesta sessão — não gerou spec nova neste épico; o link curto e a página pública vieram depois, pela spec `0038-shareable-match-link` |

## 6. Backlog (candidatas não criadas)

| Candidata                                                  | Por que ficou de fora                                                   | Quem decide                                         |
| ---------------------------------------------------------- | ----------------------------------------------------------------------- | --------------------------------------------------- |
| Promoção automática da lista de espera                     | O próprio PRD (§3.9) adia isso para depois; não é P1                    | Bruno — quando/se quiser puxar para um épico futuro |
| Preferência do usuário de desativar notificações por canal | Não pedido no ROADMAP; entra como melhoria futura, não como parte do P1 | Bruno                                               |

## 7. Perguntas abertas

| Pergunta                                      | Impacto | Bloqueante? | Quem decide |
| --------------------------------------------- | ------- | ----------- | ----------- |
| Nenhuma pergunta nova bloqueante nesta quebra | —       | —           | —           |
