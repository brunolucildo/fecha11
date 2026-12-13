# Segurança — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** implementado — specs `0001`–`0029` mescladas na `main` (assinatura do organizador desligada em produção até existir adaptador real de pagamento); itens A DEFINIR (resposta a incidentes, LGPD de exclusão de conta etc.) continuam marcados
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 (seção de autenticação atualizada em 2026-12-06 após a implementação das specs 0003 e 0004; nota de PII em trânsito — localização/endereço buscado manualmente — adicionada em 2026-12-07 após a implementação da spec 0008; exceção pública do preview e destino pós-auth adicionados em 2026-12-07 após a spec 0009) · sincronização de status em 2026-12-13 (specs 0001–0029), ainda sem revisão formal de Bruno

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

**PII em trânsito, mapa no navegador (spec 0016, ADR 0021 — implementado):** ao abrir o mapa, o navegador pede tiles ao provedor de tiles segundo a área visível e o zoom; o provedor passa a ver a **posição aproximada de visualização** e o IP do usuário (antes, só o back falava com serviços de mapa e o Google não via o usuário). Mitigações: o mapa só carrega ao abrir a visão Mapa; nenhuma localização do usuário é persistida nem vai para URL/storage; o provedor é configurável (`NEXT_PUBLIC_MAP_STYLE_URL`) e a escolha precisa de termos de uso confirmados antes da produção (`INTEGRATIONS.md`). Não há chave de mapa no bundle, então não há segredo de navegador a proteger.

**Nunca logar:** senha (atual ou nova, em nenhum dos 3 fluxos de autenticação — login, redefinição, troca), token de sessão (access token JWT e refresh token em texto puro, nas duas direções — nem no corpo da requisição/resposta nem no cookie), token de redefinição de senha (e o link de redefinição que o contém), endereço completo, data de nascimento completa, telefone (decidido, ver `OBSERVABILITY.md`).

## Detalhes da partida e preview público (spec 0009, ADR 0012)

- **Exceção pública, limitada (R7) — deixou de ser a única com a spec 0031 (ver "Listagem pública sem conta" abaixo):** `GET /api/v1/matches/{id}/preview` é anônimo e a rota `/matches/*` do front não é protegida pelo `proxy.ts`, para que bots de preview leiam o `<head>`. Campos permitidos: `name`, `sportCategoryId`, `startsAt`, `coverImageUrl` (e, derivado deles, a categoria e a data no `og:description`). **Nunca** descrição, organizador, nível, preço, localização. Inexistente e cancelada respondem `404` idêntico (sem enumeração de estado); rate limit por IP (`MatchPreview`). O conteúdo da página continua protegido: sem sessão, o `AuthProvider` redireciona para o login e o back (`GET /api/v1/matches/{id}`) exige token; o shell nunca recebe dado sem sessão. O shell leva `robots: noindex`.
- **Endereço e coordenadas (0009, estendido pela 0010):** a spec 0009 não devolvia rua/CEP; desde a spec 0010 (R10) `GET /api/v1/matches/{id}` devolve `address { street, zipCode }` **somente** quando o usuário do token é o organizador ou tem reserva `Confirmed` na ocorrência; reserva `Pending` não libera, e para os demais `address` é `null` (testes conferem o JSON bruto dos não confirmados: sem rua/CEP). **Coordenadas (latitude/longitude) reais nunca** aparecem em nenhuma resposta — **a única exceção é a listagem `GET /api/v1/matches`** (spec 0016, ADR 0022), que devolve `latitude`/`longitude` **aproximadas a 2 casas decimais** (≈ 1,1 km) só para o pin do mapa; detalhes, preview, `/me/matches` e `/me/reservations` seguem sem coordenada nenhuma. Também nunca e-mail, telefone ou `OrganizerId`. Sem a liberação, só bairro, cidade, UF e `distanceKm`. O preview anônimo continua com os 4 campos. O organizador aparece só pelo nome de exibição. A escalação mostra só `confirmedCount` (nenhum nome/foto dos confirmados, PII entre usuários).
- **Data de nascimento na reserva (spec 0010):** usada só no back para validar a faixa etária (`age-not-allowed`/`birth-date-required`); nunca devolvida em resposta nem logada (o log de criação de reserva traz só `ReservationId`, `UserId`, `OccurrenceId`, status).
- **Recorrência (spec 0013, ADR 0016):** nada novo de PII. `occurrences` (detalhes e resposta de criação) traz só `occurrenceId`, `startsAt`/`endsAt`, `status` e `availableSlots`, sem nomes, ids de usuário nem contagem por pessoa; o preview anônimo aceita só `occurrenceId` e devolve o `startsAt` da ocorrência escolhida, sem lista nem contagens, e `occurrenceId` inválido ou de outra partida é `404` idêntico ao de partida inexistente (não vaza existência). `organizerId` continua só do claim; os campos de recorrência do `POST` passam por validação por campo antes de qualquer consulta ou geocoding (mesmo rate limit `MatchMutations`; a série faz uma única chamada ao geocoder). Em `/me/reservations` as reservas do organizador nas próprias ocorrências deixam de ser listadas (P-6).
- **Edição e cancelamento por ocorrência/série (spec 0014, ADR 0017):** as quatro rotas novas (`PATCH`/`POST` em `/matches/{id}/occurrences/{occurrenceId}` e `/matches/{id}/series`) são só do organizador: `OrganizerId` sempre do claim, nunca do body; `403 not-organizer` para qualquer outro usuário (com `401` sem token e `403 email-not-verified`). A ordem `404` → `403` não distingue por existência: partida inexistente, ocorrência inexistente e ocorrência de **outra** partida respondem o mesmo `404 match-not-found` (sem vazar a existência de ocorrência alheia). O preview anônimo responde `404` idêntico também para ocorrência cancelada. A extensão `blockingOccurrences` do `409 match-frozen` traz só `occurrenceId` e `startsAt`: **nenhum nome, id de usuário ou contagem por pessoa** (revela, no máximo, ao organizador, que há confirmados naquelas datas, o que ele já vê no painel); mensagens de erro sem PII. Os dois `PATCH` têm rate limit `MatchMutations` (cota do Google Maps); `dryRun` não chama o geocoder. Cancelar não altera reservas (nenhum dado de terceiro é escrito).
- **Autorização de reserva:** `userId` sempre do claim; ids de partida/ocorrência que não se pertencem devolvem `404 match-not-found`. A integridade da capacidade é garantida no banco (`CHECK`, ADR 0013), não só no código.
- **Revisão de reservas e lista do organizador (spec 0011, ADR 0014):** aprovar, rejeitar, remover e listar são só do organizador da partida (`403 not-organizer`); cancelar é só do dono da reserva (`403 not-reservation-owner`), inclusive o organizador sobre a própria. `404` vem antes de `403` (reserva inexistente ou de outra ocorrência/partida é `reservation-not-found`; na lista, ocorrência de outra partida é `match-not-found`), para não distinguir por existência. `userId` sempre do claim; as rotas não têm corpo. **O organizador passa a ver o nome de exibição (formato "Rafa M.", `"Participante"` sem perfil) de solicitantes (`Pending`) e confirmados (`Confirmed`)**, dado que o organizador já precisa para decidir quem entra; **nunca** e-mail, telefone, data de nascimento nem `userId` (o item da lista tem só `reservationId`, `displayName`, `status`, `createdAt`, `isOrganizer`, e os testes conferem o JSON bruto; as respostas das ações têm só `reservationId` e `status`). A data de nascimento do solicitante é lida no back só para revalidar a faixa etária ao aprovar e nunca é devolvida nem logada. Os detalhes da partida ganham `myReservationId` (id da reserva do próprio usuário), `isOrganizer` (booleano) e `myLastOutcome`; nunca `userId` nem `OrganizerId`. O log das transições traz só ids (reserva, ocorrência, usuário que agiu), status e ação. Sem rate limit dedicado nas ações (igual à 0010): repetição é contida por estado condicional e idempotência do cancelamento.
- **Lista de espera (spec 0017, ADR 0018):** entrar e sair são só do próprio usuário (`userId` do claim; sair de reserva alheia é `403 not-reservation-owner`); ver a fila e convidar são só do organizador (`403 not-organizer`); `404` antes de `403`. A fila do organizador expõe só `displayName` (mesmo item da lista da 0011; nunca e-mail, telefone, data de nascimento nem `userId`, conferido no JSON bruto). A data de nascimento do convidado é lida só para revalidar a idade, sem ser devolvida nem logada; o log traz só ids. `GET /matches/{id}` mostra `myReservationStatus: "Waitlisted"` ao dono, sem `address` (o endereço continua só para `Confirmed`). Sem rate limit dedicado.
- **Minhas Partidas (spec 0012, ADR 0015):** `GET /me/reservations` e `GET /me/matches` filtram **sempre** pelo `userId` do claim (reservas do usuário; partidas com `OrganizerId` do usuário); nenhum parâmetro aceita `userId`. Isolamento coberto por testes com duas contas de organizador e duas de jogador (a reserva de B nunca aparece em `/me/reservations` de A); o inverso nas contagens (pedido de B não entra no `pendingCount`/`confirmedCount` de A) está em `MyMatchesTests`. As listas **não** expõem PII de terceiros nem endereço completo: só `city`/`state`, sem `userId`, `organizerId`, nomes, rua, CEP, bairro nem coordenadas (verificado no JSON bruto). Exigem e-mail verificado (`403` sem ele, também com `section` inválida). Sem rate limit dedicado. O log de truncamento (acima de 1.000 reservas) não registra identificador do usuário.
- **Risco residual de trilateração (listagem anônima: ver a seção "Listagem pública sem conta" abaixo, onde a premissa "exige conta" deixa de valer):** quem é autenticado pode chamar `GET /api/v1/matches/{id}` com pontos arbitrários e cruzar as distâncias para inferir a coordenada. Mitigação: `distanceKm` é arredondado a 1 casa decimal no back (decisão D6 da 0009), o que dificulta a inferência (ordem de 100 m) — **mitigação parcial**: o arredondamento a 0,1 km não impede trilateração adaptativa e `GET /matches/{id}` não tem rate limit próprio; o endpoint de detalhe exige conta com e-mail verificado (a listagem, desde a spec 0031, não exige). **Achado pré-existente, tratado na spec 0016:** a listagem `GET /api/v1/matches` (spec 0008) devolvia `distanceKm` **sem arredondar**. Desde a spec 0016 ela arredonda a 1 casa, **alinhando a listagem ao detalhe**; isso **não elimina** o risco residual (com três pontos de referência a trilateração a 0,1 km ainda localiza em dezenas de metros, mais fino que a célula de 2 casas das coordenadas expostas): o risco é **mantido**, no mesmo nível já aceito em `GET /matches/{id}`. O arredondamento das coordenadas não o reduz nem o agrava.
- **Destino pós-autenticação (D3):** guardado em `localStorage` (`fecha11_post_auth_redirect`) só como caminho relativo validado por resolução contra a origem (rejeita `//evil.com`, `/	/evil` etc.; mesma regra de `resolveSafeRedirectTarget`), sem PII, com validade de 24 h revalidada na leitura, `?redirect=` com precedência, apagado em todo login e no logout. Destino inválido cai em `/perfil`. Alternativa descartada: embutir o destino no link do e-mail (vetor de open redirect).
- **Coordenada de busca só em memória:** o detalhe reaproveita a última coordenada da `/explorar` (arredondada a 3 casas) por uma variável de módulo (`lib/search-location.ts`), nunca em URL (o compartilhar copia a URL) nem em storage; limpa no logout.

## Listagem pública sem conta (spec 0031, ADR 0035 `proposto`)

Decisão de Bruno Silva em 2026-12-13: o visitante sem conta vê a listagem de partidas. É uma **segunda exceção pública** (a primeira é o preview da 0009) e abre uma exceção à regra 1 de `BUSINESS.md`.

- **Rotas públicas:** `GET /api/v1/matches` e `POST /api/v1/matches/search-location` ganharam `[AllowAnonymous]`. O resto de `MatchesController` segue com `EmailVerified`. O front deixou `/explorar` fora de `PROTECTED_ROUTE_PREFIXES` e do `matcher` do `proxy.ts`; a rota leva `robots: noindex` (`web/app/explorar/layout.tsx`).
- **Projeção anônima sem coordenadas:** a resposta sem token usa tipos próprios (`PublicListMatchesResponse`/`PublicMatchListItemResponse`) com 16 chaves por item: **não** traz `latitude` nem `longitude` (nem a aproximação de 2 casas da 0016; a chave não existe no JSON, não vem `null`). `fromMyGroups` é sempre `false` e o parâmetro é ignorado. Nunca `organizerId`, endereço, descrição. O mapa não existe para o anônimo (depende das coordenadas). O contrato do logado não muda.
- **Token inválido nunca vira anônimo:** com cabeçalho `Authorization` presente e token inválido, expirado ou não-Bearer, a rota responde `401` (Problem Details `unauthenticated`, via `Challenge()`), para o front renovar a sessão; só a **ausência** do cabeçalho é anônimo. Token válido sem e-mail verificado: `403 email-not-verified`.
- **Cache:** `GET /api/v1/matches` responde `Cache-Control: no-store` e `Vary: Authorization` (a resposta depende de quem pergunta; nada de cache compartilhado).
- **Limite por IP:** policy `PublicMatchList` (`RateLimiting:PublicMatchList:PermitLimit`, padrão 60/min por IP) **só para anônimos**: com identidade válida não há limite; token inválido continua anônimo e consome a cota do IP (a partição não depende da mera presença do cabeçalho). A busca de endereço segue a policy `LocationSearch` já existente (por usuário; sem usuário, por IP). O endereço digitado nunca é logado nem persistido.
- **Risco residual de trilateração, agora sem conta:** a listagem anônima devolve `distanceKm` com 1 casa a partir de qualquer `lat`/`lng` enviado (GPS ou endereço da busca); com vários pontos de referência dá para inferir a posição de uma partida (dezenas de metros), mais fino que a célula de 2 casas das coordenadas que **não** são expostas ao anônimo. Antes o risco exigia conta com e-mail verificado; agora não. **Mitigação parcial:** limite por IP (60/min) e ausência de coordenadas; não impede trilateração lenta nem vinda de muitos IPs. Aceito por Bruno (`distanceKm` igual ao do logado), mantido no nível já aceito para o detalhe.
- **Risco: `X-Forwarded-For` forjável (pergunta aberta, não bloqueante):** com `ForwardLimit=2` e `KnownProxies` vazio, quem chama o Render **direto** (sem passar pela Vercel) pode forjar o cabeçalho e variar o IP visto pela API, **burlando o limite por IP** da listagem e do `search-location` (raspagem, trilateração e custo da Geocoding API do Google). A mitigação depende da topologia real Vercel/Render; **pergunta para Bruno:** validar a topologia ou restringir a origem do Render, junto do teto de gasto/cota diária da Geocoding API no Google Cloud (item manual).

## Capa da partida: upload e foto do local (spec 0015, ADR 0023)

- **Upload é entrada hostil:** só o organizador (checagem `404 → 403 → 409` **antes** de ler o corpo); o tipo é decidido pela **assinatura dos bytes** (nome e `Content-Type` do cliente são ignorados); limite de 5 MB (+ envelope multipart) imposto também no servidor, e `413` quando excedido; cabeçalho da imagem validado antes de decodificar (lado ≤ 8000 px, ≤ 16 MP) contra bomba de descompressão, com no máximo 2 decodificações simultâneas (Render, 512 MB); animados, SVG e GIF são recusados. Rate limit por usuário (`ImageUploads`).
- **EXIF/GPS nunca chega ao storage:** a imagem é regravada como JPEG novo (a foto do celular costuma carregar a localização de quem tirou); há teste que lê os bytes do objeto salvo. O objeto fica em um bucket público: qualquer pessoa com a URL vê a imagem, então ela só contém a foto.
- **Chave de serviço do Supabase** (`SUPABASE_STORAGE_KEY`) só no servidor, em variável de ambiente; erros do storage nunca expõem a chave do objeto nem a chave de serviço.
- **IDOR na foto do local:** o `PUT .../image/place` aceita **só** o `selectionToken` (Data Protection, validade de 10 min, amarrado a `{matchId, userId, placeId}`); o `placeId` nunca vem do cliente, então não dá para gravar o local de outra pessoa nem reaproveitar um token em outra partida.
- **Google:** o **endereço** da partida (rua, bairro, cidade, UF, CEP) é enviado ao Google Places na busca da foto — o nome da partida e dados de pessoas não vão. A chave vai em header (nunca na URL/log); o `photoUri` devolvido só é aceito se for `https` de um host do Google, e `place_id`/`photo.name` são validados antes de montar URLs (sem SSRF por id forjado); sem seguir redirects. Só o `place_id` é gravado; foto e atribuição não são copiadas nem cacheadas no servidor.
- **Logs:** nunca a chave do Supabase/Google, o endereço, a URL com chave nem o conteúdo do arquivo; só o tipo da falha e o id da partida.

## Notificações in-app (spec 0018, ADR 0019)

- **Isolamento:** `GET`/`POST /api/v1/me/notifications/*` filtram sempre pelo `userId` do claim; nenhuma rota aceita `userId`. `POST /{id}/read` de notificação de outro usuário ou inexistente devolve **`404` uniforme** (indistinguível, nada muda); `read-all` só toca as do claim. `401` sem token, `403 email-not-verified`.
- **Minimização de PII:** o banco guarda só ids e fatos não pessoais (`matchId`, `occurrenceId`, `actorUserId`, `occurrenceCount`); **nunca** nome de pessoa, nome livre da partida, e-mail, telefone, nascimento ou endereço. Texto e link são renderizados na leitura, com nomes resolvidos em lote ("Participante" para usuário anonimizado), então a anonimização LGPD continua valendo sem tocar a tabela. O JSON devolvido nunca traz o payload bruto nem ids de terceiros.
- **Links:** sempre relativos (`/matches/{id}...`) no back; o front só segue link que começa com `/` (e não `//`), evitando redirecionamento aberto.
- **Exclusão de conta (futura):** as notificações do próprio titular podem ser apagadas (`DATA.md`); retenção A DEFINIR.
- **Logs:** o job de lembrete loga só contagens e ids, nunca nomes (ver `OBSERVABILITY.md`).

## Notificações por e-mail (spec 0019, ADR 0020)

- **Dados enviados ao Resend (terceiro):** endereço do destinatário, assunto e corpo (HTML e texto). O corpo contém o **nome de exibição de terceiros** ("Primeiro U.", ex.: quem pediu vaga) e o **nome da partida**. Nunca endereço completo, telefone, nascimento nem e-mail de terceiros.
- **E-mail do destinatário nunca é gravado em `Notification`:** vem do Identity por `IUserEmailLookup`, no momento do envio, e fica só em memória. **Entregável = `Email != null && EmailConfirmed`**; senão o item vira `Skipped`. A futura anonimização/exclusão de conta deve deixar o placeholder **não entregável** (hoje a anonimização não existe no código).
- **Escape e injeção:** todo dado dinâmico (inclusive `href`) passa por `HtmlEncoder`; assunto sem CR/LF e truncado em 150 caracteres (sem injeção de cabeçalho). Links só montados a partir de `FRONTEND_URL` validada (https, sem barra final, fail-closed fora de `Development`) e de ids; **nunca** `?redirect=` no link. Login continua exigido ao abrir a partida (spec 0009).
- **Endpoints de dev** (`last-notification-email`, `run-notification-emails`) só em `Development`, nunca em produção (coberto por teste).
- **Dívida, sem opt-out/preferência (LGPD/UX):** o usuário não consegue deixar de receber e-mails de notificação e o rodapé não tem link de descadastro; decisão de produto futura (não-objetivo da spec). Retenção das colunas de outbox acompanha a da `Notification` (A DEFINIR, `DATA.md`).
- **Logs:** nunca e-mail, assunto, corpo nem corpo de resposta do Resend (ver `OBSERVABILITY.md`).
- **Risco conhecido (aceito por ora):** uma URL digitada no nome da partida ou no nome do organizador vira link automático em clientes de e-mail (phishing por conteúdo de terceiros). O HTML escapa o texto, mas o cliente de e-mail pode linkificá-lo; sem mitigação nesta spec.

## Push no aparelho (spec 0020, ADR 0024)

- **Endpoint de push é segredo de capacidade:** quem o tem consegue enviar push àquele aparelho. Nunca vai para log, resposta de erro nem query string (o `DELETE` leva no corpo). Fica só na tabela `PushSubscriptions`.
- **Anti-SSRF:** o servidor faz `POST` no endpoint recebido; por isso só `https`, porta 443, hosts da allowlist exata (e subdomínios com fronteira de ponto), sem credencial na URL, sem IP, ≤ 2048 caracteres; revalidado no envio, sem redirecionamento.
- **Privacidade na tela de bloqueio:** o texto por tipo traz só nome da partida (texto livre do organizador, já público no preview; higienizado e truncado em 60) e data/hora; sem endereço nem nome de terceiros.
- **Isolamento:** assinatura é do usuário autenticado e verificado; `DELETE` só apaga a própria; o mesmo navegador em outra conta transfere a linha (upsert); logout remove a assinatura do aparelho.
- **VAPID fail-closed** fora de `Development`; chave privada só em variável de ambiente.
- **LGPD/retenção:** `PushSubscriptions` guarda `Cascade` ao apagar o usuário (exceção justificada: dado de dispositivo sem valor sem o dono). Como usuários são anonimizados e não apagados, **a futura rotina de anonimização deve apagar as assinaturas do titular**.

## Avaliações do organizador (spec 0021, ADR 0025)

- **Quem avalia:** só reserva `Confirmed`, depois do término e nunca o próprio organizador; ocorrência de outra partida responde o mesmo `404`. O organizador do token é o dono do `OrganizerId` gravado; nada vem do corpo.
- **Comentário privado:** só o organizador avaliado (sem o autor) e o próprio autor o leem. Os payloads de detalhes/listagem trazem apenas `organizerRating`; `GET /me/reviews/received` filtra pelo claim, nunca por parâmetro, e não devolve o autor. A UI **não promete anonimato**: diz "o organizador lê o comentário, sem o seu nome". Na tela de "recebidas" a UI mostra só a data da avaliação, não o horário.
- **Higienização (A12):** o comentário é limpo **antes** do limite de 500 caracteres: remove caracteres de formato Unicode (bidi, largura zero), troca controles por espaço, colapsa espaços e vira `NULL` se ficar vazio. React escapa na renderização.
- **Anti-abuso:** política `ReviewMutations` por usuário (`RateLimiting:ReviewMutations:PermitLimit`, padrão 10/min); janela de edição de 7 dias a partir do primeiro envio. **Risco aceito:** o organizador pode cancelar a data antes de avaliações negativas para que ninguém avalie (cancelada não é avaliável), mas as notas já dadas permanecem na média.
- **Retenção/LGPD:** ver `DATA.md` (comentário zerado na anonimização do autor ou do organizador). Comentário nunca em log.
## Emblemas (spec 0023, ADR 0027)

- **Visibilidade:** só o próprio usuário (`GET /api/v1/me/badges`; `userId` vem do claim, nenhum parâmetro o aceita). Sem perfil público nem leitura por id. A resposta não traz ids de terceiros (testado).
- **GET com efeito colateral:** a chamada concede emblemas; é idempotente (índice único + `ON CONFLICT`), `Cache-Control: no-store` e rate limit `Badges` (30/min por usuário), pois cada abertura roda a agregação da spec 0022.
- **Notificação:** o payload guarda só `badgeId`/`badgeCount` (nunca nome nem dado pessoal).
- **Obrigação para a futura anonimização/exclusão de conta:** apagar os `UserBadges` do titular (FK `Restrict`).

## Grupos de amigos (spec 0024, ADR 0028)

- **Privacidade:** nenhuma resposta traz `userId` de terceiros (membros por `memberId` opaco). Quem não é membro (ou só foi convidado) recebe `404 group-not-found`, sem revelar a existência do grupo.
- **Enumeração:** o convite por e-mail/nome exato é um oráculo de existência de conta verificada; mitigado por rate limit `GroupInvites` (5/min por usuário), só o criador convida, sem listar candidatos e resposta idêntica para conta inexistente/não verificada. **Risco residual aceito:** o nome completo exato funciona como oráculo de `FullName`.
- **Concorrência:** operações de membership rodam em transação com `SELECT … FOR UPDATE` no grupo e UPDATE/DELETE condicionais; limite de criação com advisory lock por usuário.
- **Logs e saída:** a consulta (`query`) nunca vai para log; o nome do grupo é HTML-encoded no e-mail enviado ao Resend e o payload da notificação guarda só `groupId`.
- **Obrigação para a futura anonimização/exclusão de conta:** ver `DATA.md` (membros, grupos criados e busca por nome).

## Convite de grupo a uma partida (spec 0025, ADR 0029)

- **Reserva em nome de terceiros:** é a exceção a "`userId` sempre do claim" (SECURITY de reservas): só o convite de grupo cria reserva para outros, e só o organizador da partida que é membro confirmado do grupo. Ordem 404/403/404/409 para quem não é organizador nunca sondar `groupId`. O membro é notificado e pode cancelar; em automático passa a ver o endereço completo (consentimento direto, decisão de Bruno).
- **Privacidade do resultado:** só `memberId` opaco e nome. Idade, data de nascimento ausente e e-mail não verificado viram `not-eligible` (senão o organizador inferiria a faixa etária reconvidando com min/max diferentes). Nunca idade ou nascimento em resposta ou log.
- **Abuso:** rate limit `GroupMatchInvites` (5/min por usuário), pois uma chamada gera até 49 reservas; quem cancelou a própria reserva não é reconvidado. **Risco aceito:** quem sai do grupo durante o convite ainda pode receber a reserva (membership lida sem lock); notificação em massa sem opt-out (dívida já registrada).
- **Filtro `fromMyGroups`:** só o booleano por item; a lista de pares nunca sai do back-end e o id do organizador não é serializado.


- **Visibilidade:** qualquer usuário autenticado e verificado lê as agregadas de outro por id (decisão do responsável). Hoje nenhuma resposta da API expõe o `userId` de terceiros, então a leitura só é alcançável com um id obtido por fora; **no dia em que um recurso (perfil público, chat, grupos) expuser `userId`, essa leitura passa a valer de verdade** e deve ser reavaliada.
- **Inferência:** consultar os números de alguém em torno do fim de um jogo conhecido revela se a pessoa foi. Mitigação parcial: sem horário nas respostas, rate limit por usuário (`PlayerStatistics`, 30/min) e `Cache-Control: no-store`.
- **Conteúdo:** só contagens; nunca lista de partidas, ids de partida/ocorrência/participante ou nomes (testado no JSON bruto). Usuário inexistente → `404`.
- **Obrigação para a futura anonimização/exclusão de conta:** o usuário anonimizado deve devolver `false` em `IUserExistenceLookup` (logo `404`), para que o histórico de um titular apagado não continue legível.

## Chat da ocorrência (spec 0026, ADR 0030)

- **Quem lê e escreve:** só o organizador e o participante `Confirmed` da ocorrência. Qualquer outro caso (incluindo `Pending`/`Waitlisted`, ocorrência inexistente ou de outra partida) devolve o **mesmo** `404 chat-not-found`, para não vazar a existência da ocorrência nem o status da reserva. O acesso é conferido a cada requisição (quem cancela ou é removido perde o chat na hora; o organizador mantém o histórico).
- **Distinção da spec 0021/0022:** o chat expõe o **nome de exibição** dos autores (decisão do responsável), mas **nunca o `userId`**; a ressalva sobre "no dia em que um recurso expuser ids de terceiros" das estatísticas segue valendo e o chat **não** a aciona.
- **Conteúdo:** texto puro (React escapa; sem HTML interpretado), higienizado no servidor (controles e caracteres de formato Unicode removidos), 1–2000 caracteres. Sem denúncia nem moderação nesta spec (risco aceito: comportamento abusivo só é tratado fora da plataforma).
- **Abuso:** rate limit por usuário (`ChatMessages` 20/min no envio, `ChatReads` 60/min na leitura); GET com `Cache-Control: no-store`. O envio trava a ocorrência (mesma trava das reservas), serializando envios.
- **Efeito colateral do GET:** abrir o chat zera o aviso agregado e atualiza `LastSeenAt` (só quando velho, ~20 s). É idempotente e só toca o estado do próprio chamador.
- **Aviso agregado:** `MatchChatMessages` não leva texto, autor nem nome na notificação; o push mostra só nome e data da partida; não há e-mail (a linha nasce `Skipped`).

## Mensagens diretas (spec 0027, ADR 0031)

- **Quem inicia:** só por contexto compartilhado (organizador da partida, membros confirmados do mesmo grupo, organizador → participante da própria partida); o destinatário é id opaco e falha de contexto dá sempre o mesmo `404 target-not-found`. **Não aciona** a ressalva de "exposição de `userId`": nenhuma resposta traz o id de terceiros e não há perfil público.
- **Acesso:** só as duas partes da conversa; qualquer outro recebe `404 conversation-not-found` idêntico (nem a existência vaza).
- **Bloqueio:** é por quem bloqueia e nunca é revelado à outra pessoa (envio recebe `409 message-not-sent` genérico). Bloquear e enviar são serializados por trava de conversa. Bloquear não apaga o histórico.
- **Denúncia / evidência:** o texto denunciado é guardado (≤ 20 mensagens, sem nomes nem ids) em `UserReports`; é dado pessoal sensível ao contexto — acesso restrito (sem tela nem API de leitura nesta spec) e retenção **A DEFINIR**. Janela de 24 h evita duplicar denúncias.
- **Abuso:** rate limit por usuário (`DmMessages` 20/min, `DmReads` 60/min, `DmActions` 10/min). Risco aceito: um usuário pode iniciar muitas conversas dentro dos limites.
- **Efeito colateral do GET:** abrir a conversa zera o aviso agregado e atualiza `LastSeenAt` (só quando velho); idempotente e restrito ao chamador.
- **Aviso:** `DirectMessage` não leva texto nem autor; push genérico ("Nova mensagem"); sem e-mail.

## Pagamento manual (spec 0028, ADR 0032)

- **Sem dinheiro no app:** nada é cobrado, retido nem processado; o status é uma anotação do organizador. A UI diz isso ("O pagamento acontece fora do app. O Fecha11 só registra o status informado pelo organizador.").
- **Quem altera:** só o organizador da partida (`403 not-organizer`); o participante não marca o próprio pagamento. O participante vê **apenas o próprio** status; a lista e o resumo do organizador seguem sem `userId`, e-mail ou telefone.
- **Concorrência:** a escrita roda sob a trava da ocorrência, com `UPDATE` condicional em reserva `Confirmed`; não vence corrida com cancelar/remover. Idempotente.
- **Sem notificação** ao participante (decisão do responsável); logs só com ids.
- **Retenção/LGPD:** é dado de relação organizador–participante ligado à reserva; acompanha a reserva (a futura exclusão de conta anonimiza o titular e não precisa apagar o status).
- **LGPD:** obrigação da futura anonimização/exclusão de conta em `DATA.md` (apagar o texto e o estado de leitura do titular).

## Assinatura do organizador (spec 0029, ADR 0033)

- **Sem dados de pagamento:** o Fecha11 guarda só o estado da assinatura; cartão e cobrança ficam no gateway. Ids do gateway nunca saem pela API.
- **Webhook anônimo:** a autenticação é a assinatura HMAC-SHA256 (`Billing:WebhookSecret`, segredo de ambiente nunca registrado em log), comparada em tempo constante, com janela de 5 min contra replay, corpo bruto ≤ 64 KB e limite por IP. O corpo **não** é confiado: após assinatura válida o estado é consultado no gateway; o usuário só vem do que o servidor gravou no checkout. Idempotente por `EventId` (violação da PK concorrente → 200).
- **Fail-closed:** provedor desconhecido, `Stripe` (ainda sem adaptador), `Fake` fora de `Development` ou provedor ligado sem segredo derrubam a inicialização; o endpoint de checkout simulado só é mapeado em `Development` com `Fake`.
- **Acesso por prazo:** o direito expira por data (fim do período + carência), mesmo sem webhook ou job.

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
| Exceção pública do preview OG (4 campos) e destino pós-auth em `localStorage` (24 h) | decidido e implementado (ADR 0012 aceito) | Spec `0009-match-details`, 2026-12-07 | Exceção a "autenticação sempre exigida" (deixou de ser a única com a 0031); risco residual de trilateração por `distanceKm` documentado acima | — (ADR aceito) |
| Coordenada aproximada (2 casas) na listagem, só para o pin do mapa; `distanceKm` com 1 casa; demais endpoints sem coordenada; risco residual de trilateração mantido | decidido e implementado (ADR 0022 `proposto`) | Spec `0016-interactive-map`, decisão B1 de Bruno Silva (opção A), 2026-12-11 | Pin ≈ 1 km do local real; endereço exato continua só para o participante confirmado | — |
| Listagem pública sem conta: `GET /api/v1/matches` e `search-location` anônimos, sem `latitude`/`longitude`, limite 60/min por IP só para anônimo, token inválido = `401`, `no-store` + `Vary: Authorization`; trilateração por `distanceKm` sem conta aceita como risco residual | decidido e implementado (ADR 0035 `proposto`) | Spec `0031-public-explore`, decisão de Bruno Silva, 2026-12-13 | Segunda exceção pública; limite por IP é a única mitigação, e é burlável com `X-Forwarded-For` forjado se o Render for chamado direto | Bruno (validar topologia Vercel/Render ou restringir a origem; teto de gasto no Google Cloud) |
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
| Lista de espera: entrar/sair só do dono, ver fila/convidar só do organizador, fila com só `displayName`, endereço só para `Confirmed` | decidido e implementado (ADR 0018 aceito) | Spec `0017-match-waitlist`, 2026-12-11 | Sem PII nova de terceiros | — |
| Listas "Minhas Partidas" filtradas só pelo claim, sem PII de terceiros nem endereço completo, `LogWarning` de truncamento sem PII | decidido e implementado (ADR 0015 aceito) | Spec `0012-my-matches`, 2026-12-10 | Evita vazamento horizontal entre usuários nas duas listas | — |
| Rotas de edição/cancelamento por ocorrência e série só do organizador (`403 not-organizer`), `404` uniforme para partida/ocorrência inexistente ou alheia, `blockingOccurrences` sem PII, `MatchMutations` nos dois `PATCH` | decidido e implementado (ADR 0017 aceito) | Spec `0014-match-occurrence-independent-editing`, 2026-12-11 | Sem dado novo de terceiros exposto; mesma superfície de abuso do `PATCH` legado | Bruno (aceite do ADR) |
| Notificações por e-mail: endereço lido só no envio e nunca gravado, entregável = confirmado, nome de terceiros e da partida vão ao Resend, `HtmlEncoder` + assunto sanitizado, `FRONTEND_URL` https fail-closed, sem opt-out (dívida) | decidido e implementado (ADR 0020 aceito) | Spec `0019-email-notifications`, 2026-12-11 | LGPD: terceiros no Resend e ausência de descadastro | Bruno |
| Notificações in-app: isolamento pelo claim, `404` uniforme para notificação alheia, payload só com ids, texto/link renderizados na leitura, links relativos | decidido e implementado (ADR 0019 aceito) | Spec `0018-in-app-notifications`, 2026-12-11 (P-1 vetável no ADR) | Sem nome de terceiro congelado no banco; anonimização preservada | Bruno (aceite do ADR) |
