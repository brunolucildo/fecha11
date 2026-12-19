# Negócio — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** implementado — regras de negócio das specs `0001`–`0039` em produção de código; assinatura do organizador desligada em produção (`Billing:Provider=None`; o adaptador Stripe da spec `0039` está implementado, sem evidência em sandbox)
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 · sincronização de status em 2026-12-18 (specs 0001–0039), ainda sem revisão formal de Bruno

## Problema

Muita gente gosta de jogar futebol recreativo mas não tem um grupo fixo para jogar. Organizadores de partidas, por outro lado, têm dificuldade de completar o time. O Fecha11 conecta essas duas pontas.

Hoje esse problema é resolvido por grupos de WhatsApp, indicação boca a boca e outros aplicativos genéricos (decidido, declarado pelo responsável em 2026-12-04).

## Proposta de valor

**Tagline:** "Faltou jogador? A gente fecha o time."

O Fecha11 é uma plataforma de descoberta, organização e participação em partidas de futebol amador (futsal, society e campo), com três níveis de competitividade: recreativo, rachão e campeonato.

O que o produto **não é** (decidido):

- Não é uma plataforma de gestão profissional de futebol.
- Não fazia parte do MVP (P0/P1) e foi **implementado depois como P2 (specs 0020–0029)**: reviews/reputação, notificações push, chat, mensagens diretas, grupos, estatísticas de jogador, emblemas (gamificação), controle manual de pagamento e assinatura de organizador (ver `ROADMAP.md`). Não há pagamento online da reserva. A assinatura de organizador (spec 0029) segue **desligada em produção** (`Billing:Provider=None`): o adaptador Stripe (spec 0039) está implementado, mas sem evidência em sandbox, até Bruno decidir ligá-lo.

## Usuários e papéis

Papel único: **Usuário** — qualquer pessoa cadastrada com e-mail verificado pode, no mesmo cadastro:

- **Organizar** partidas: criar, configurar, aprovar/rejeitar participantes, gerenciar vagas.
- **Participar** de partidas de outros organizadores: solicitar reserva, cancelar participação.

Não há conta de organizador separada (decidido, PRD §3.7).

**Single-tenant:** uma única base de usuários e partidas, sem isolamento por organização/empresa. Esta decisão foi confirmada depois de um esclarecimento — a primeira resposta objetiva apontava para "precisa de multi-tenancy", mas ao perguntar em aberto o que isso significaria no produto, o responsável esclareceu que não há necessidade real de isolamento por organização (decidido, 2026-12-04; ver `ADR 0004`).

## Conceitos do domínio (glossário curto)

| Termo                           | Significado                                                                                                                                                                                                                                                                                                                                                                                                                                                           |
| ------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Partida (Match)                 | Evento de futebol organizado, com categoria esportiva, nível de competição e configuração própria.                                                                                                                                                                                                                                                                                                                                                                    |
| Ocorrência (MatchOccurrence)    | Data/horário específico de uma partida (única ou de série recorrente), com capacidade e participantes próprios.                                                                                                                                                                                                                                                                                                                                                       |
| Categoria esportiva             | Futsal, Society ou Campo (arquitetura extensível para novas categorias).                                                                                                                                                                                                                                                                                                                                                                                              |
| Nível de competição             | Recreativo, Rachão ou Campeonato.                                                                                                                                                                                                                                                                                                                                                                                                                                     |
| Reserva (Reservation)           | Pedido de participação de um usuário numa ocorrência, com estado próprio (pendente/confirmada/rejeitada/cancelada/removida/em lista de espera).                                                                                                                                                                                                                                                                                                                       |
| Lista de espera (Waitlist)      | Fila de usuários aguardando vaga quando a ocorrência está lotada. Implementada (spec 0017, ADR 0018) como reservas `Waitlisted` (sem consumir vaga), em ordem de chegada; o organizador convida manualmente quem quiser (confirma a reserva com a mesma trava de capacidade) e o usuário pode sair a qualquer momento. Sem promoção automática; o convidado recebe notificação in-app (spec 0018), push (spec 0020) e e-mail (spec 0019, template `WaitlistInvited`). |
| Vagas já preenchidas (externas) | Spec 0033: o organizador informa, ao criar a partida ou editar uma data, quantas vagas já estão ocupadas por gente combinada fora da plataforma (incluindo ele mesmo). Ocupam vaga como as confirmadas, mas sem conta, nome ou rosto; aparecem só como contagem. Só o organizador vê o valor.                                                                                                                                                                         |
| Aprovação manual                | Toda reserva depende de aprovação do organizador.                                                                                                                                                                                                                                                                                                                                                                                                                     |
| Aprovação automática            | Reserva é confirmada automaticamente enquanto houver capacidade.                                                                                                                                                                                                                                                                                                                                                                                                      |

## Fluxo de valor

1. Usuário se cadastra e verifica o e-mail.
2. Completa perfil e preferências esportivas.
3. Descobre partidas próximas (por localização ou busca manual por cidade/bairro/endereço).
4. Filtra por categoria, nível, idade, preço, distância, data, dia da semana, horário, vagas disponíveis.
5. Solicita participação numa ocorrência.
6. Recebe aprovação (manual ou automática), rejeição, ou entra na lista de espera; é avisado por notificação in-app (sino), com lembrete antes da partida (spec 0018).
7. Participa da partida; organizador gerencia vagas e participantes; ambos podem cancelar (liberando a vaga).

## Escopo (MVP)

Baseado no roadmap que o responsável definiu (detalhamento completo em `ROADMAP.md`):

**Must (P0 — MVP core):** fundação do projeto, autenticação com verificação de e-mail, perfil e preferências, criação e listagem de partidas, descoberta por localização, detalhes da partida, solicitação de reserva, aprovação manual e automática, gestão de capacidade (com consistência transacional), gestão do organizador.

**Should (P1 — MVP completo):** partidas recorrentes e ocorrências individuais, mapa interativo, upload de imagens, lista de espera, notificações in-app e por e-mail, compartilhamento de partida.

**P2 (implementado nas specs 0020–0029):** reviews/reputação, notificações push, chat, mensagens diretas, grupos, estatísticas de jogador, emblemas, controle manual de pagamento e assinaturas de organizador (esta última desligada em produção, `Billing:Provider=None`). **Won't (ainda fora do escopo):** pagamento online da reserva e qualquer item novo sem pedido explícito do responsável.

## Métricas de sucesso (hipóteses a validar)

Decidido pelo responsável; sem medição ainda, porque o produto não existe:

- Número de partidas criadas.
- % de partidas que atingem o mínimo de jogadores necessário (fecham o time).
- Tempo médio entre a solicitação de reserva e a confirmação de vaga.

## Regras de produto que o código deve respeitar

1. Só usuários com e-mail verificado acessam as funcionalidades principais da plataforma. **Exceção (spec 0031, ADR 0035, decisão de Bruno em 2026-12-13):** o visitante sem conta vê a **listagem de partidas** (`/explorar`, sem coordenadas, sem mapa), filtra e busca por localização (GPS ou endereço digitado), com limite de uso por IP. Reservar, lista de espera, chat, mensagens, grupos, avaliações, estatísticas, detalhe da partida e mapa seguem exigindo conta com e-mail verificado; ao clicar numa partida, o visitante vai ao login e volta ao detalhe depois de entrar. A exceção anterior (preview anônimo para bots, spec 0009) não muda. **Exceção estreita adicional (spec 0038, ADR 0038 aceito por Bruno Silva em 2026-12-18; decisão do responsável em 2026-12-14):** quem tem o **link curto** de uma partida (`/p/<código>`) vê, sem conta, só um resumo com os campos definidos na spec (nome, categoria, nível, data e hora, preço, vagas disponíveis, capa, nota agregada do organizador e **bairro, cidade e UF**); nunca o endereço completo (rua, número, CEP, coordenadas), a descrição, o organizador nem os participantes. Reservar e o detalhe completo continuam exigindo conta com e-mail verificado (o logado é redirecionado ao detalhe). Aceite formal de Bruno pendente.
2. Uma partida/ocorrência nunca pode exceder sua capacidade máxima — apenas reservas **confirmadas** e as **vagas já preenchidas externas** (spec 0033) consomem vaga; reservas pendentes não consomem. Confirmadas + externas nunca passam da capacidade.
3. Um usuário não pode reservar a mesma ocorrência mais de uma vez.
4. Organizadores não podem aprovar reservas depois que a ocorrência estiver fechada ou cancelada.
5. Antes da aprovação, a localização exibida é aproximada (bairro, cidade, mapa aproximado, distância); o endereço completo só é revelado ao participante confirmado. O endereço residencial do organizador nunca é exposto publicamente.
6. Ao excluir a conta, dados pessoais são anonimizados, mas o histórico de partidas/reservas permanece, para não quebrar o histórico de outros participantes (decisão de retenção LGPD — ver `SECURITY.md`).
7. Usuários reservam ocorrências individuais, não a série recorrente inteira por padrão.

## Decisões e premissas

| Item                                                | Estado                                | Origem                                                      | Impacto                                                            | Dono (se pendente) |
| --------------------------------------------------- | ------------------------------------- | ----------------------------------------------------------- | ------------------------------------------------------------------ | ------------------ |
| Problema, público, proposta de valor                | decidido                              | PRD inicial do responsável                                  | Base de todo o produto                                             | —                  |
| Single-tenant (sem isolamento por organização)      | decidido                              | Esclarecido em 2026-12-04, após resposta inicial ambígua    | Define o modelo de dados de usuários/partidas; ver ADR 0004        | —                  |
| Papel único de usuário (organizador = participante) | decidido                              | PRD §3.7                                                    | Simplifica o modelo de autorização                                 | —                  |
| MVP Must/Should/Won't (P0/P1/P2)                    | decidido                              | PRD §9                                                      | Define a ordem de especificação das primeiras specs                | —                  |
| Métricas de sucesso                                 | decidido (hipótese, ainda não medida) | Resposta aberta do responsável, 2026-12-04                  | Nenhuma medição existe ainda; revisitar após o primeiro lançamento | Bruno              |
| Prazo e tamanho de equipe                           | A DEFINIR                             | Não respondido; reversível, sem insistência                 | Pode afetar a ordem de execução das specs, não a arquitetura       | Bruno              |
| Como o problema é resolvido hoje (concorrência)     | decidido                              | Resposta aberta: grupos de WhatsApp, indicação, outros apps | Contexto competitivo; não bloqueia desenvolvimento                 | —                  |
