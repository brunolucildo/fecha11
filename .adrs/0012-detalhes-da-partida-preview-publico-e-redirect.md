# 0012 — Detalhes da partida: preview público (Open Graph), destino pós-autenticação e contrato de nome do organizador

- **Status:** aceito (por Bruno Silva em 2026-12-11)
- **Data:** 2026-12-07

## Contexto

A spec `0009-match-details` entrega `/matches/{id}` e traz três decisões estruturais que se tocam: (1) o link compartilhado exige login (R4), mas bots de preview (WhatsApp, Telegram etc.) não têm sessão e precisam ler as meta tags Open Graph (R7, exceção explícita e limitada a R4); (2) quem não tem conta precisa voltar à partida depois de cadastro + verificação de e-mail + login (R4), atravessando um desvio por e-mail; (3) a tela mostra o nome de exibição do organizador, calculado no módulo Users, mas o módulo Matches não pode importar entidades de outro módulo (ADR 0003/0008).

## Decisão

**D2 — Exceção pública só para o preview.** A rota `/matches/*` **não** entra em `PROTECTED_ROUTE_PREFIXES` do `proxy.ts`: o HTML do shell (e o `<head>` com as meta tags) é servido sem cookie. A proteção do **conteúdo** passa a ser a camada 2 (cliente, `AuthProvider`: anônimo é redirecionado para `/login?redirect=/matches/{id}`) somada à API autenticada (`GET /api/v1/matches/{id}` exige token). As meta tags vêm de um endpoint anônimo dedicado, `GET /api/v1/matches/{id}/preview`, que devolve só `name`, `sportCategoryId`, `startsAt` e `coverImageUrl`, com rate limit por IP (política `MatchPreview`) e `404` idêntico para inexistente e cancelada.

**D3 — Destino pós-autenticação carregado pelo front.** O destino viaja em `?redirect=` entre login e cadastro e é guardado em `localStorage` (`fecha11_post_auth_redirect`, `{path, savedAt}`: só caminho relativo validado, sem PII, validade de 24 h, `?redirect=` tem precedência, apagado em todo login bem-sucedido e no logout, revalidado na leitura). Sobrevive ao desvio do e-mail quando o link é aberto no mesmo navegador. O contrato de `register`/`resend` e o e-mail de verificação não mudam.

**D4 — Nome do organizador por contrato em `/Shared`.** `Fecha11.Shared.Contracts.Users.IUserDisplayNameLookup` (`GetDisplayNameAsync(Guid, CancellationToken)` devolve `string?`), implementado em `Users/Application` (usa `UserProfile.FullName` + `DisplayNameFormatter`) e registrado no DI do módulo Users, mesmo molde de `IUserProfileInitializer`. Matches nunca importa `UserProfile`. Sem perfil ou sem nome, devolve `null` e a resposta usa "Organizador".

## Alternativas consideradas

| Decisão | Alternativa | Prós | Contras | Por que não |
| --- | --- | --- | --- | --- |
| D2 | Proteger `/matches/*` no `proxy.ts` e detectar bots por User-Agent | Shell nunca público | UA é falsificável e a lista de bots muda; falha silenciosa quebra o preview | Frágil; o shell sem dado não é sensível |
| D2 | Servir o OG a partir do endpoint autenticado (bot com token de serviço) | Um endpoint só | Segredo compartilhado, complexidade, bots não executam isso | Desproporcional |
| D3 | Embutir o destino no link do e-mail de verificação | Funciona em outro dispositivo | Altera contratos de `register`/`resend`/`SendVerificationEmailJob`; cria vetor de open redirect num link enviado por e-mail | Risco de segurança e escopo maior que o ganho |
| D3 | `sessionStorage` | Escopo por aba | O link do e-mail abre em outra aba e perde o destino | Não sobrevive ao desvio |
| D3 | Cookie | Visível ao servidor | Vai a toda requisição; exige `SameSite`/flags; sem necessidade no servidor | `localStorage` basta e não trafega |
| D4 | `ProjectReference` de Matches para Users | Simples | Viola ADR 0003/0008 | Proibido |
| D4 | Matches lê `UserProfile` pelo `DbContext` compartilhado | Sem contrato novo | Importa entidade de outro módulo | Proibido por ADR 0008 |
| D4 | Gravar o nome do organizador em `Match` | Sem dependência em runtime | Duplica dado e fica obsoleto | Dado de outro módulo, fonte única |

## Consequências

- **Positivas:** bots recebem preview sem cookie e o conteúdo continua protegido; o retorno pós-cadastro funciona sem tocar no fluxo de e-mail da Identity; o módulo Matches segue sem acoplamento com Users.
- **Negativas:** o shell de `/matches/{id}` fica público (só HTML sem dado); a existência de uma partida por id é inferível pelo `preview` (Guid não enumerável, rate limit, `404` igual para cancelada); se o e-mail for aberto em outro navegador/dispositivo, a pessoa volta ao destino padrão (`/perfil`); a imagem OG é a capa SVG de fallback até a spec 0015 e muitos apps de preview não renderizam SVG; o timeout de 5 s do `fetchPreview` é menor que o cold start do Render, então o bot recebe o metadado genérico e o próprio WhatsApp guarda essa prévia do lado dele (o Next **não** guarda falhas no cache: elas lançam dentro do `'use cache'`); `distanceKm` em `GET /matches/{id}` é arredondado a 0,1 km (decisão D6 do plano), uma **mitigação parcial** de trilateração: o arredondamento não impede trilateração adaptativa e `GET /matches/{id}` não tem rate limit próprio; a listagem da 0008 continua devolvendo a distância sem arredondar (achado pré-existente, fora do escopo).
- **Impacto em código, operação e time:** sem migration. Variável nova do front `SITE_URL` (server-side); `API_ORIGIN` passa a ser usada também em runtime de servidor; `htmlLimitedBots` do `next.config.ts` ganha `TelegramBot`; nova política de rate limit `MatchPreview`.
