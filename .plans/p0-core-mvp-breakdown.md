# Breakdown — P0 Core MVP

- **Épico:** p0-core-mvp
- **Data:** 2026-12-05
- **Status:** specs criadas (P0 completo — Fase 1 e Fase 2)
- **Prompt original:** "Quebrar o P0 (Core MVP) do Fecha11 em specs pequenas e ordenadas", com o escopo do P0 listado em `.docs/ROADMAP.md`: fundação do projeto, autenticação, verificação de e-mail, perfil de usuário, preferências de usuário, criação de partida, listagem de partidas, descoberta por localização, detalhes da partida, solicitação de reserva, aprovação manual e automática, gestão de capacidade, gestão do organizador.

## 1. Objetivo

Sair de "zero código" para um produto onde um usuário se cadastra, verifica o e-mail, monta o perfil, descobre partidas perto dele, vê os detalhes e consegue solicitar e ter uma vaga aprovada (manual ou automaticamente), com a capacidade da partida nunca sendo violada mesmo sob concorrência.

## 2. Decisões compartilhadas

| Decisão                                           | Valor                                                                                                                                                                                                  | Origem                                                                                                                        |
| ------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------------- |
| Autenticação                                      | ASP.NET Core Identity, e-mail/senha, verificação de e-mail obrigatória, sem login social                                                                                                               | `SECURITY.md`, ADR 0002                                                                                                       |
| Multi-tenancy                                     | Nenhum — single-tenant                                                                                                                                                                                 | `BUSINESS.md`, ADR 0004                                                                                                       |
| Banco                                             | PostgreSQL + PostGIS (Supabase)                                                                                                                                                                        | ADR 0001                                                                                                                      |
| Stack                                             | Next.js/TS (front, `/web`) + ASP.NET Core/C# (back, `/src/Modules`)                                                                                                                                    | `ARCHITECTURE.md`                                                                                                             |
| Organização do código                             | Monólito modular por módulo, só contratos públicos entre módulos                                                                                                                                       | ADR 0003                                                                                                                      |
| Convenções de API                                 | REST `/api/v1`, Problem Details (RFC 7807), rotas em inglês kebab-case                                                                                                                                 | `API.md`                                                                                                                      |
| Idioma                                            | Identificadores de código em inglês; UI e conteúdo em pt-BR                                                                                                                                            | Entrevista R4b/R6                                                                                                             |
| Testes                                            | xUnit+integração obrigatório em regra de negócio crítica (banco real, nunca mock); Playwright nas jornadas críticas; sem meta de cobertura; sem TDD obrigatório                                        | `TESTING.md`, ADR 0006                                                                                                        |
| Design                                            | Paleta/tipografia em `BRAND.md`; tokens em `.docs/assets/tokens.css`; telas de referência em `.docs/assets/screens/`; logo em `.docs/assets/logo/`; WCAG AA; tema claro e escuro obrigatórios          | `DESIGN.md`, `DESIGN_SYSTEM.md`                                                                                               |
| Regra de negócio mais crítica                     | Capacidade nunca excedida; só reserva **confirmada** consome vaga; duas aprovações simultâneas não podem consumir a mesma última vaga (trava transacional)                                             | `BUSINESS.md`                                                                                                                 |
| Localização                                       | Aproximada (bairro/cidade/distância) antes da aprovação; endereço completo só ao participante confirmado                                                                                               | `BUSINESS.md`, `SECURITY.md`                                                                                                  |
| Fora do escopo do P0 (confirmado em `ROADMAP.md`) | Recorrência de partidas, upload de imagem, mapa interativo, lista de espera, notificações, compartilhamento (P1); reviews, push, chat, pagamentos, grupos, estatísticas, gamificação, assinaturas (P2) | `ROADMAP.md`                                                                                                                  |
| "Criação de partida" no P0                        | Só ocorrência única (sem recorrência); imagem sempre a de fallback da marca (sem upload)                                                                                                               | Premissa desta quebra, não contestada                                                                                         |
| Esquema de sessão                                 | JWT — access token de vida curta em memória no front, refresh token rotativo em cookie `httpOnly`/`Secure`/`SameSite=None`                                                                             | Decidido na spec `0003-login-session-protected-routes`, resolvendo a pendência de `API.md`; registrar ADR 0007 ao implementar |

## 3. Specs (ordem de implementação)

### Fase 1 — criada nesta execução

| Ordem | Spec                                        | Capacidade                                                                                   | Depende de | Paralelo com | Tamanho | Status                                 |
| ----- | ------------------------------------------- | -------------------------------------------------------------------------------------------- | ---------- | ------------ | ------- | -------------------------------------- |
| 0001  | `0001-project-foundation`                   | Front-end + back-end rodando, banco conectado, CI com os gates básicos, tokens/logo copiados | —          | —            | G       | concluída                              |
| 0002  | `0002-user-registration-email-verification` | Cadastro + verificação de e-mail obrigatória                                                 | 0001       | —            | M       | concluída (mesclada na `main`, PR #9)  |
| 0003  | `0003-login-session-protected-routes`       | Login, logout, sessão, rotas protegidas                                                      | 0002       | —            | M       | concluída (mesclada na `main`, PR #10) |
| 0004  | `0004-password-recovery-change`             | Recuperação e troca de senha                                                                 | 0002       | 0003         | P       | concluída (mesclada na `main`, PR #11) |
| 0005  | `0005-user-profile-preferences`             | Perfil + preferências esportivas                                                             | 0002       | 0003, 0004   | M       | concluída (mesclada na `main`, PR #13) |
| 0006  | `0006-match-creation`                       | Criar partida (ocorrência única)                                                             | 0002       | —            | G       | concluída (mesclada na `main`, PR #14) |
| 0007  | `0007-match-listing`                        | Listagem paginada de partidas                                                                | 0006       | —            | M       | concluída (mesclada na `main`, PR #15) |
| 0008  | `0008-location-discovery-filters`           | Descoberta por localização, filtros e ordenação                                              | 0007       | —            | G       | concluída (mesclada na `main`, PR #16) |
| 0009  | `0009-match-details`                        | Página de detalhes da partida (local aproximado)                                             | 0007, 0008 | —            | M       | concluída (mesclada na `main`, PR #17) |

### Fase 2 — criada nesta execução (reservas)

| Ordem | Spec                                              | Capacidade                                                                                     | Depende de       | Paralelo com | Tamanho | Status                                                                                                                                                                                                                                                                                                                                     |
| ----- | ------------------------------------------------- | ---------------------------------------------------------------------------------------------- | ---------------- | ------------ | ------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| 0010  | `0010-reservation-request-auto-approval-capacity` | Solicitar reserva + aprovação automática + trava de capacidade (regra mais crítica do produto) | 0005, 0006, 0009 | —            | G       | concluída (mesclada na `main`, PR #18) — **desbloqueia 0011** (revisão manual/cancelamento reaproveita `IOccurrenceSeatGate`) **e 0012** ("Minhas Partidas" lê `MatchReservation`); também 0013/0014 (recorrência e edição por ocorrência passam pelo `ConfirmedCount` e pelo congelamento R13)                                            |
| 0011  | `0011-reservation-manual-review-cancellation`     | Aprovação manual, rejeição, cancelamento (participante) e remoção (organizador)                | 0010             | —            | G       | concluída (mesclada na `main`, PR #19) — **desbloqueia 0012** ("Minhas Partidas" lê reservas em todos os estados finais e precisa tratar `Pending` de partida cancelada/passada, P-B); qualquer spec futura que escreva em reserva ou em `ConfirmedCount` (ex.: lista de espera) deve seguir o invariante do ADR 0014 (lock da ocorrência) |
| 0012  | `0012-my-matches`                                 | "Minhas Partidas": participações e partidas organizadas                                        | 0006, 0010, 0011 | —            | M       | concluída (mesclada na `main`, PR #20) — **última spec do épico:** com ela, as 12 specs do `p0-core-mvp` estão implementadas (0010, 0011 e 0012 com código e testes concluídos, em implementação até o commit/PR, e ADRs 0013/0014/0015 aceitos; PRs mescladas)                                                                            |

## 4. Dependências

```mermaid
graph TD
  S0001 --> S0002
  S0002 --> S0003
  S0002 --> S0004
  S0002 --> S0005
  S0002 --> S0006
  S0006 --> S0007
  S0007 --> S0008
  S0007 --> S0009
  S0008 --> S0009
  S0005 --> S0010
  S0006 --> S0010
  S0009 --> S0010
  S0010 --> S0011
  S0006 --> S0012
  S0010 --> S0012
  S0011 --> S0012
```

## 5. Rastreabilidade do prompt

| Item do ROADMAP (P0)          | Spec                                                                                                  |
| ----------------------------- | ----------------------------------------------------------------------------------------------------- |
| Fundação do projeto           | 0001                                                                                                  |
| Autenticação                  | 0003 (login/sessão) + 0004 (senha)                                                                    |
| Verificação de e-mail         | 0002                                                                                                  |
| Perfil de usuário             | 0005                                                                                                  |
| Preferências de usuário       | 0005                                                                                                  |
| Criação de partida            | 0006                                                                                                  |
| Listagem de partidas          | 0007                                                                                                  |
| Descoberta por localização    | 0008                                                                                                  |
| Detalhes da partida           | 0009                                                                                                  |
| Solicitação de reserva        | 0010                                                                                                  |
| Aprovação manual e automática | 0010 (automática) + 0011 (manual)                                                                     |
| Gestão de capacidade          | 0010/0011 — não ganhou spec própria: é parte indissociável da regra de aprovação, automática e manual |
| Gestão do organizador         | 0011 (remoção) + 0012 (telas de gestão)                                                               |

## 6. Backlog (candidatas não criadas)

| Candidata                                                                                       | Por que ficou de fora                                                                                                                     | Quem decide |
| ----------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------- | ----------- |
| Spec própria para seed de `SportCategory`/`CompetitionLevel`                                    | Dado de referência pequeno (enum-like); não é uma capacidade observável por si, entra como parte de 0006 (primeira spec que precisa dele) | —           |
| Spec própria para "Gestão de capacidade"                                                        | Não é uma capacidade isolada — é a trava transacional que já faz parte da definição de pronto de 0010/0011                                | —           |
| Lista de espera, notificações, mapa interativo, upload de imagem, recorrência, compartilhamento | São P1 — fora do épico `p0-core-mvp`; entram no próximo épico (`p1-mvp-completion`)                                                       | Bruno       |

## 7. Perguntas abertas

| Pergunta                                                                                                                | Impacto                                                            | Bloqueante?                                                           | Quem decide                                                                                                                                                                                                     |
| ----------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------ | --------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Esquema de sessão: cookie vs. JWT Bearer                                                                                | Afeta 0003 e o front-end inteiro                                   | Não — resolvida dentro da spec 0003 como primeira decisão a confirmar | Bruno (dentro da spec 0003)                                                                                                                                                                                     |
| Onde mora a camada Presentation/API (centralizada vs. por módulo)                                                       | Afeta a estrutura de pastas de todas as specs de back-end          | Não — resolvida dentro da spec 0001                                   | Bruno (dentro da spec 0001)                                                                                                                                                                                     |
| Mecanismo exato da trava de concorrência de capacidade (lock otimista, transação serializável, `SELECT ... FOR UPDATE`) | Afeta a implementação de 0010/0011, não o comportamento observável | Não — qualquer mecanismo que atenda ao critério de aceite serve       | Quem implementa, com revisão do Advisor; registrar ADR. **Resolvida na 0010 (2026-12-07):** contador `ConfirmedCount` + `CHECK` + `UPDATE` condicional sob lock de linha, ADR 0013 (aceito); a 0011 reaproveita |
