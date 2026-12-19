# Roadmap — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo (reflete o que o responsável definiu; não cria prioridade nova).
> **Status:** P0, P1 e P2 implementados (specs `0001`–`0039`); o adaptador Stripe (spec `0039`) está implementado no código, sem evidência em sandbox e desligado em produção até Bruno decidir; restam itens novos
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 · sincronização de status em 2026-12-18 (specs 0001–0039), ainda sem revisão formal de Bruno

Esta ordem foi definida pelo responsável no PRD inicial (decidido). Não implementar item de P2 sem pedido explícito.

## P0 — Core MVP

> Todos os itens de P0, P1 e P2 abaixo estão **implementados** (specs `0001`–`0039`, ver `.specs/README.md`). Exceção: _Assinaturas de organizador_ e _Pagamentos_ estão implementados só como controle manual/porta de gateway; o adaptador Stripe foi implementado na spec `0039`, mas ainda sem evidência em sandbox (roteiro em `QA.md`, aguarda a conta Stripe de Bruno) e a assinatura segue desligada em produção até Bruno decidir ligá-la.
>
> Entregas posteriores ao P2 (já mescladas, fora das listas abaixo): specs de UX `0030`–`0037` (navegação global, `/explorar` público, redesenho de UI, vagas pré-preenchidas, foto de perfil, edição de início e duração, polimento em 390 px, menu do perfil), link curto e página pública da partida (`0038`) e o adaptador Stripe (`0039`).

- Fundação do projeto.
- Autenticação.
- Verificação de e-mail.
- Perfil de usuário.
- Preferências de usuário.
- Criação de partida.
- Listagem de partidas.
- Descoberta por localização.
- Detalhes da partida.
- Solicitação de reserva.
- Aprovação manual e automática.
- Gestão de capacidade.
- Gestão do organizador.

## P1 — MVP completo

- Partidas recorrentes.
- Ocorrências individuais.
- Mapa interativo.
- Upload de imagens.
- Lista de espera.
- Notificações in-app.
- Notificações por e-mail.
- Compartilhamento de partida.

## P2 — Futuro (implementado; novos itens só com pedido explícito)

- Reviews e reputação.
- Notificações push.
- Chat.
- Pagamentos (controle manual de pagamento por reserva, spec 0028; processamento real de dinheiro fora do escopo).
- Grupos.
- Estatísticas de jogador.
- Gamificação.
- Assinaturas de organizador (spec 0029; adaptador Stripe implementado na spec 0039, sem evidência em sandbox e desligado em produção).

## Decisões e premissas

| Item                 | Estado    | Origem                                      | Impacto                                    | Dono (se pendente) |
| -------------------- | --------- | ------------------------------------------- | ------------------------------------------ | ------------------ |
| Ordem P0/P1/P2       | decidido  | PRD §9, declarado pelo responsável          | Ordem de especificação das primeiras specs | —                  |
| Prazo para cada fase | A DEFINIR | Não respondido; reversível, sem insistência | Não bloqueia o início do desenvolvimento   | Bruno              |
