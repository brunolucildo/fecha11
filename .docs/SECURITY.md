# Segurança — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** parcialmente implementado — autenticação, sessão e recuperação/troca de senha (specs 0002/0003/0004) já existem de verdade; o restante continua sendo o alvo.
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 (seção de autenticação atualizada em 2026-12-06 após a implementação das specs 0003 e 0004; nota de PII em trânsito — localização/endereço buscado manualmente — adicionada em 2026-12-07 após a implementação da spec 0008; exceção pública do preview e destino pós-auth adicionados em 2026-12-07 após a spec 0009)

## Modelo de ameaças (resumido)

- Dados pessoais sensíveis: endereço residencial, data de nascimento, telefone, e-mail — nunca expostos publicamente por padrão.
- Capacidade de partida é um alvo de condição de corrida: duas aprovações simultâneas não podem consumir a mesma última vaga (ver `ARCHITECTURE.md`/`QA.md`).
- Conta de usuário é o principal ativo a proteger (acesso indevido a reservas, dados pessoais, criação de partidas em nome de outro usuário).
- Superfície pública (antes do login) é mínima: autenticação é exigida para ver detalhes de partida (inclusive via link compartilhado).

## Autenticação e autorização

- ASP.NET Core Identity, e-mail/senha, verificação de e-mail obrigatória (ADR 0002).
- Só usuários com e-mail verificado acessam as funcionalidades principais.
- Autorização por regra de negócio, não por papel fixo: qualquer usuário pode organizar ou participar; a autorização de uma ação (aprovar reserva, editar partida, remover participante) é sempre checada contra "este usuário é o organizador desta partida?" ou "esta reserva pertence a este usuário?".
- **Sessão (decidido e implementado, spec 0003, ADR 0009):** JWT de acesso (HS256, 15 min, só em memória no front) + refresh token opaco rotativo (30 dias absolutos por família, hash SHA-256 no banco, nunca o valor em texto puro). Reuso de um refresh token já revogado fora de uma janela de tolerância de 30s revoga a família inteira — mitiga roubo de refresh token. Login nunca diferencia externamente "conta inexistente", "senha errada" e "conta bloqueada" (sempre `401` genérico) e roda uma verificação de hash contra um valor fixo mesmo quando a conta não existe/está bloqueada, para não abrir um oráculo de tempo. `JWT_SIGNING_KEY` é fail-closed fora de `Development` (host não sobe sem uma chave de ao menos 256 bits).
- Rate limiting em endpoints sensíveis: `register`/`login`/`confirm-email`/`resend-verification`/`forgot-password`/`reset-password`/`change-password` (policy `AuthEndpoints`, mais restrita) e `refresh`/`logout`/`me` (policy `SessionMaintenance`, mais generosa) — limites configuráveis via `appsettings` (ver `API.md`). Criação de reserva (spec 0010) **não** tem rate limit dedicado, por decisão: a unicidade (índice único parcial) e a idempotência já bloqueiam repetição e o endpoint não chama serviço externo pago.
- **Recuperação e troca de senha (decidido e implementado, spec 0004, ADR 0009 item 8):** `forgot-password` sempre responde `202` com um piso fixo de tempo de resposta (200ms em todos os branches, inclusive o do throttle por e-mail de 60s) — nunca revela se um e-mail existe ou se a conta já confirmou o e-mail. O link de redefinição (token do Identity, provider "Default", 1h de vida) nunca é consumido numa tentativa rejeitada por política de senha (só por sucesso), e uma redefinição bem-sucedida também confirma o e-mail e limpa o lockout da conta (receber e usar o link prova posse do e-mail tanto quanto o link de verificação). Troca de senha autenticada roda a mesma sequência de lockout do login (`IsLockedOutAsync`/`AccessFailedAsync`/`ResetAccessFailedCountAsync`) em volta da checagem da senha atual — sem isso, um access token roubado (válido por até 15 min) permitiria adivinhar a senha atual sem nenhum lockout. Os dois fluxos revogam refresh tokens em massa (redefinição: todas as famílias; troca autenticada: todas exceto a da sessão que fez a troca) via `RefreshTokenRevoker`, que reaproveita o lock por família e o cache de graça do esquema de sessão (ADR 0009) para não abrir uma condição de corrida com uma rotação em andamento. O access token (JWT) da sessão atual continua válido até expirar naturalmente (até 15 min) mesmo após troca/redefinição de senha — mesma limitação já aceita para o logout, porque o JWT é stateless e não carrega `SecurityStamp`.

## Gestão de segredos

- Nenhum segredo (connection string, chave de API do Google Maps, chave do Resend, credenciais do Supabase) é commitado; tudo via variáveis de ambiente (ver `INFRASTRUCTURE.md`).
- `.gitignore` cobre arquivos de ambiente reais (`.env`, `.env.local`) desde a Fase 4.

## PII — dados pessoais

| Dado | Onde fica | Exposição pública por padrão | Retenção |
|---|---|---|---|
| Nome completo | `UserProfile` | Nome de exibição, sim; demais campos, não | Anonimizado na exclusão de conta |
| E-mail | `User`/`UserProfile` | Não | Anonimizado na exclusão de conta |
| Data de nascimento completa | `UserProfile` | Não (idade pode ser derivada para filtros, não a data completa) | Anonimizado na exclusão de conta |
| Telefone/WhatsApp | `UserProfile` | Não | Anonimizado na exclusão de conta |
| Endereço residencial | `UserProfile` | Não, nunca | Anonimizado na exclusão de conta |
| Endereço da partida | `MatchLocation` | Aproximado (bairro/cidade/distância) antes da aprovação; completo só ao participante confirmado | Mantido (não é dado pessoal do organizador, é local do evento) — endereço residencial do organizador nunca é usado como endereço da partida sem ele confirmar que pode ser exibido |
| Destino pós-autenticação (`fecha11_post_auth_redirect`, spec 0009) | `localStorage` do navegador — só um caminho relativo validado (ex.: `/matches/{id}`) e `savedAt`, sem PII | Não se aplica (nunca sai do navegador) | 24 h de validade; apagado em todo login bem-sucedido e no logout |
| Localização do dispositivo (GPS) / endereço buscado manualmente na busca de partidas (`/explorar`, spec 0008) | Nunca persistida — só no estado da sessão de busca do navegador | Não se aplica (nunca chega a existir como dado armazenado no back) | Não se aplica (descartada ao fechar/recarregar a tela) |

**PII em trânsito (spec 0008):** localização do dispositivo (GPS) e endereço buscado manualmente na busca de partidas **nunca são persistidos no back** — vivem só no estado da sessão de busca do navegador. O endereço buscado manualmente pode ser PII do próprio usuário que está procurando (ao contrário do endereço de uma partida, que é do evento, linha acima) — por isso a geocodificação de busca manual é `POST /api/v1/matches/search-location` com corpo, nunca `GET`+query string (ver `API.md`/`INTEGRATIONS.md`). O front arredonda a coordenada resolvida (por GPS ou por busca manual) a **3 casas decimais** (~110 m de imprecisão, irrelevante para raios de 5–50 km) antes de reusá-la nas chamadas seguintes a `GET /api/v1/matches` — mitigação de vazamento de precisão em log de infraestrutura (Vercel/Render), mesmo que o próprio app nunca logue a linha de requisição completa (`Microsoft.AspNetCore` em `Warning`); não é um dado sensível armazenado, porque não há armazenamento.

**Nunca logar:** senha (atual ou nova, em nenhum dos 3 fluxos de autenticação — login, redefinição, troca), token de sessão (access token JWT e refresh token em texto puro, nas duas direções — nem no corpo da requisição/resposta nem no cookie), token de redefinição de senha (e o link de redefinição que o contém), endereço completo, data de nascimento completa, telefone (decidido, ver `OBSERVABILITY.md`).

## Detalhes da partida e preview público (spec 0009, ADR 0012)

- **Exceção pública, única e limitada (R7):** `GET /api/v1/matches/{id}/preview` é anônimo e a rota `/matches/*` do front não é protegida pelo `proxy.ts`, para que bots de preview leiam o `<head>`. Campos permitidos: `name`, `sportCategoryId`, `startsAt`, `coverImageUrl` (e, derivado deles, a categoria e a data no `og:description`). **Nunca** descrição, organizador, nível, preço, localização. Inexistente e cancelada respondem `404` idêntico (sem enumeração de estado); rate limit por IP (`MatchPreview`). O conteúdo da página continua protegido: sem sessão, o `AuthProvider` redireciona para o login e o back (`GET /api/v1/matches/{id}`) exige token; o shell nunca recebe dado sem sessão. O shell leva `robots: noindex`.
- **Endereço e coordenadas (0009, estendido pela 0010):** a spec 0009 não devolvia rua/CEP; desde a spec 0010 (R10) `GET /api/v1/matches/{id}` devolve `address { street, zipCode }` **somente** quando o usuário do token é o organizador ou tem reserva `Confirmed` na ocorrência; reserva `Pending` não libera, e para os demais `address` é `null` (testes conferem o JSON bruto dos não confirmados: sem rua/CEP). **Coordenadas (latitude/longitude) nunca** aparecem em nenhuma resposta; também nunca e-mail, telefone ou `OrganizerId`. Sem a liberação, só bairro, cidade, UF e `distanceKm`. O preview anônimo continua com os 4 campos. O organizador aparece só pelo nome de exibição. A escalação mostra só `confirmedCount` (nenhum nome/foto dos confirmados, PII entre usuários).
- **Data de nascimento na reserva (spec 0010):** usada só no back para validar a faixa etária (`age-not-allowed`/`birth-date-required`); nunca devolvida em resposta nem logada (o log de criação de reserva traz só `ReservationId`, `UserId`, `OccurrenceId`, status).
- **Recorrência (spec 0013, ADR 0016):** nada novo de PII. `occurrences` (detalhes e resposta de criação) traz só `occurrenceId`, `startsAt`/`endsAt`, `status` e `availableSlots`, sem nomes, ids de usuário nem contagem por pessoa; o preview anônimo aceita só `occurrenceId` e devolve o `startsAt` da ocorrência escolhida, sem lista nem contagens, e `occurrenceId` inválido ou de outra partida é `404` idêntico ao de partida inexistente (não vaza existência). `organizerId` continua só do claim; os campos de recorrência do `POST` passam por validação por campo antes de qualquer consulta ou geocoding (mesmo rate limit `MatchMutations`; a série faz uma única chamada ao geocoder). Em `/me/reservations` as reservas do organizador nas próprias ocorrências deixam de ser listadas (P-6).
- **Autorização de reserva:** `userId` sempre do claim; ids de partida/ocorrência que não se pertencem devolvem `404 match-not-found`. A integridade da capacidade é garantida no banco (`CHECK`, ADR 0013), não só no código.
- **Revisão de reservas e lista do organizador (spec 0011, ADR 0014):** aprovar, rejeitar, remover e listar são só do organizador da partida (`403 not-organizer`); cancelar é só do dono da reserva (`403 not-reservation-owner`), inclusive o organizador sobre a própria. `404` vem antes de `403` (reserva inexistente ou de outra ocorrência/partida é `reservation-not-found`; na lista, ocorrência de outra partida é `match-not-found`), para não distinguir por existência. `userId` sempre do claim; as rotas não têm corpo. **O organizador passa a ver o nome de exibição (formato "Rafa M.", `"Participante"` sem perfil) de solicitantes (`Pending`) e confirmados (`Confirmed`)**, dado que o organizador já precisa para decidir quem entra; **nunca** e-mail, telefone, data de nascimento nem `userId` (o item da lista tem só `reservationId`, `displayName`, `status`, `createdAt`, `isOrganizer`, e os testes conferem o JSON bruto; as respostas das ações têm só `reservationId` e `status`). A data de nascimento do solicitante é lida no back só para revalidar a faixa etária ao aprovar e nunca é devolvida nem logada. Os detalhes da partida ganham `myReservationId` (id da reserva do próprio usuário), `isOrganizer` (booleano) e `myLastOutcome`; nunca `userId` nem `OrganizerId`. O log das transições traz só ids (reserva, ocorrência, usuário que agiu), status e ação. Sem rate limit dedicado nas ações (igual à 0010): repetição é contida por estado condicional e idempotência do cancelamento.
- **Minhas Partidas (spec 0012, ADR 0015):** `GET /me/reservations` e `GET /me/matches` filtram **sempre** pelo `userId` do claim (reservas do usuário; partidas com `OrganizerId` do usuário); nenhum parâmetro aceita `userId`. Isolamento coberto por testes com duas contas de organizador e duas de jogador (a reserva de B nunca aparece em `/me/reservations` de A); o inverso nas contagens (pedido de B não entra no `pendingCount`/`confirmedCount` de A) está em `MyMatchesTests`. As listas **não** expõem PII de terceiros nem endereço completo: só `city`/`state`, sem `userId`, `organizerId`, nomes, rua, CEP, bairro nem coordenadas (verificado no JSON bruto). Exigem e-mail verificado (`403` sem ele, também com `section` inválida). Sem rate limit dedicado. O log de truncamento (acima de 1.000 reservas) não registra identificador do usuário.
- **Risco residual de trilateração:** quem é autenticado pode chamar `GET /api/v1/matches/{id}` com pontos arbitrários e cruzar as distâncias para inferir a coordenada. Mitigação: `distanceKm` é arredondado a 1 casa decimal no back (decisão D6 da 0009), o que dificulta a inferência (ordem de 100 m) — **mitigação parcial**: o arredondamento a 0,1 km não impede trilateração adaptativa e `GET /matches/{id}` não tem rate limit próprio; o endpoint exige conta com e-mail verificado. **Achado pré-existente (não corrigido nesta spec):** a listagem `GET /api/v1/matches` (spec 0008) devolve `distanceKm` **sem arredondar**, com a mesma exposição e sem a mitigação; sugestão: aplicar o mesmo arredondamento em `ListMatchesUseCase`.
- **Destino pós-autenticação (D3):** guardado em `localStorage` (`fecha11_post_auth_redirect`) só como caminho relativo validado por resolução contra a origem (rejeita `//evil.com`, `/	/evil` etc.; mesma regra de `resolveSafeRedirectTarget`), sem PII, com validade de 24 h revalidada na leitura, `?redirect=` com precedência, apagado em todo login e no logout. Destino inválido cai em `/perfil`. Alternativa descartada: embutir o destino no link do e-mail (vetor de open redirect).
- **Coordenada de busca só em memória:** o detalhe reaproveita a última coordenada da `/explorar` (arredondada a 3 casas) por uma variável de módulo (`lib/search-location.ts`), nunca em URL (o compartilhar copia a URL) nem em storage; limpa no logout.

## Isolamento entre tenants

Não aplicável — o Fecha11 é single-tenant (ADR 0004). Não há isolamento por organização a garantir.

## Dependências e atualização

- Nenhuma dependência nova sem justificar problema, alternativa e custo (ver `DEVELOPMENT.md`).
- ⚠ A DEFINIR: processo de atualização de dependências (ex.: Dependabot/Renovate) — impacto: baixo, não bloqueante — dono: Bruno, a decidir na Fase 4/instalação do fluxo.

## Resposta a incidentes

- ⚠ A DEFINIR: processo formal de resposta a incidente (ex.: vazamento de dados) — impacto: relevante para LGPD, mas sem volume de usuários reais ainda — dono: Bruno, a revisitar antes do lançamento em produção com usuários reais.
- Denúncias de usuário/partida (`UserReport`) alimentam a moderação administrativa (P0, ver `BUSINESS.md`/`ROADMAP.md`).

## LGPD — exclusão de conta

Ao usuário solicitar exclusão de conta: dados pessoais são **anonimizados** (nome, e-mail, telefone, endereço substituídos por um placeholder como "Usuário removido"), mas o histórico de partidas e reservas permanece, para não quebrar o histórico de outros participantes (decidido, rodada de fechamento R8, 2026-12-04).

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| Exceção pública do preview OG (4 campos) e destino pós-auth em `localStorage` (24 h) | decidido e implementado (ADR 0012 proposto) | Spec `0009-match-details`, 2026-12-07 | Única exceção a "autenticação sempre exigida"; risco residual de trilateração por `distanceKm` documentado acima | Bruno (ADR proposto) |
| Autenticação e verificação de e-mail obrigatória | decidido | PRD + ADR 0002 | Toda a autorização do produto | — |
| O que nunca pode ser logado | decidido | Rodada de qualidade/operação, 2026-12-04 | Regra de observabilidade em todo o código | — |
| LGPD: anonimizar em vez de excluir fisicamente | decidido | Rodada de fechamento (R8), 2026-12-04 | Define o fluxo de exclusão de conta | — |
| Single-tenant (sem isolamento a garantir) | decidido | ADR 0004 | Simplifica o modelo de segurança | — |
| Processo de atualização de dependências | A DEFINIR | Não decidido, não bloqueante | Baixo | Bruno |
| Processo formal de resposta a incidentes | A DEFINIR | Não decidido | Relevante para LGPD antes do lançamento real | Bruno |
| Esquema de sessão (JWT + refresh rotativo) e limites de rate limit de login/sessão | decidido e implementado | Spec 0003, ADR 0009, 2026-12-06 | Define autenticação e proteção contra força bruta/roubo de sessão | — |
| Recuperação/troca de senha: redefinição também confirma e-mail e limpa lockout; revogação em massa de refresh tokens reaproveitando o esquema de sessão | decidido e implementado | Spec 0004, ADR 0009 item 8, 2026-12-06 | Define o que acontece com sessões/estado da conta ao trocar a senha | — |
| Endereço completo só para organizador/`Confirmed`; coordenadas nunca; criação de reserva sem rate limit dedicado | decidido e implementado | Spec `0010-reservation-request-auto-approval-capacity`, 2026-12-07 | Reduz a exposição do local antes da confirmação; sem rate limit, repetição é contida por unicidade/idempotência | — |
| Organizador vê nome de exibição de solicitantes e confirmados (sem e-mail/telefone/nascimento/`userId`); `404` antes de `403` nas ações de reserva; sem rate limit dedicado | decidido e implementado | Spec `0011-reservation-manual-review-cancellation`, 2026-12-07 | PII mínima na lista do organizador | — |
| Listas "Minhas Partidas" filtradas só pelo claim, sem PII de terceiros nem endereço completo, `LogWarning` de truncamento sem PII | decidido e implementado (ADR 0015 proposto) | Spec `0012-my-matches`, 2026-12-10 | Evita vazamento horizontal entre usuários nas duas listas | — |