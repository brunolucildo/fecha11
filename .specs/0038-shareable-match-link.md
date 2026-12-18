# 0038 — Link de compartilhamento da pelada (link curto e página pública)

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída (2026-12-18). Implementada e mesclada na `main`; ADR 0038 aceita; Bruno fez as verificações manuais e deu a spec por finalizada.
- **Slug:** shareable-match-link
- **Data:** 2026-12-14
- **Atualizado em:** 2026-12-14
- **Owner:** Bruno Silva
- **Relacionados:** `0009-match-details` (R4 login no link, R5 compartilhar, R7 Open Graph — esta spec **substitui a parte "visitante vai ao login primeiro" de R4 para o link curto** e acrescenta local à prévia do link curto), `0013-match-recurrence-creation` (séries, `occurrenceId`, `OccurrenceSelection`), `0014-match-occurrence-independent-editing`, `0031-public-explore` (projeção anônima da listagem; a nota "detalhe continua exigindo sessão" não muda para `/matches/<id>`), `0033-prefilled-slots` (`availableSlots` já desconta vagas externas), `0012-my-matches`, `0030-global-navigation-home`, `.docs/SECURITY.md`, `.docs/BUSINESS.md` (regra 1), `.docs/BRAND.md` ("Chamar a galera"), ADR 0035 (explorar público); a ADR desta spec usa o próximo número livre em `.adrs/`

## 1. Escopo

### Dentro do escopo

- **Link curto e estável por partida**, no formato `<site>/p/<código>`, no lugar da URL longa com GUID (`/matches/<guid>`), para divulgar em WhatsApp, Instagram, Telegram, bio de rede social etc.
- **Página pública da pelada** em `/p/<código>`: o visitante sem sessão vê um resumo da partida (inclusive **bairro e cidade**) **sem precisar entrar primeiro**, com botão para entrar/criar conta e pedir vaga. Quem já está logado é levado direto ao detalhe completo (`/matches/<id>`).
- **Endpoint anônimo** que devolve a projeção pública da partida a partir do código, com limite de uso por IP e resposta uniforme (`404`) para código inexistente, código antigo, partida cancelada ou data inválida.
- **Pré-visualização do link** (Open Graph) servida no link curto, com nome, capa, categoria, data/hora e **bairro e cidade**.
- **Mais pontos de compartilhamento para o organizador**: além do detalhe da partida, em "Minhas partidas" (aba Organizadas) e no fluxo logo após criar a partida.
- **Painel de compartilhamento com atalhos por canal**: compartilhar nativo (quando o navegador oferece), WhatsApp, Telegram e copiar link.
- **Gerar novo link** (só o organizador): troca o código da partida e invalida o anterior, para tirar de circulação um link divulgado.
- Quando a partida é uma série, o link pode apontar para uma **data específica** (`?occurrenceId=`), mantendo o comportamento da `0013`.

### Fora do escopo

- Medir cliques no link e reservas originadas por ele.
- Link com expiração automática ou link secreto/privado (toda partida já é pública na listagem desde a `0031`).
- Domínio curto próprio (ex.: `fecha11.link`); fica no domínio do site.
- Imagem de compartilhamento personalizada (cartão para story do Instagram) e botão dedicado do Instagram (a plataforma não oferece intent web; cobre-se com o compartilhar nativo e copiar link).
- Indicação com recompensa, cupons, programa de afiliados.
- Indexação em buscadores (`robots: noindex` na página pública).
- Mostrar na página pública: rua, número, complemento, CEP, coordenadas (nem aproximadas), descrição, nome ou id do organizador, lista de participantes ou fotos. Ver R3.
- Qualquer ação de reserva sem conta: pedir vaga continua exigindo conta com e-mail verificado (`0010`).
- Alterar `/matches/<id>`: continua exigindo sessão, e links antigos com GUID continuam funcionando (inclusive a prévia sem local, ver R15).
- Compartilhar a partir de "Participações" em "Minhas partidas" (participante compartilha pelo detalhe, R9).

## 2. Contexto

O compartilhamento já existe, mas é mínimo (specs `0009` R5/R7): o botão aparece só no detalhe da partida, copia/compartilha a URL com GUID (`/matches/<guid>?occurrenceId=...`) e, para quem clica sem conta, a primeira coisa que aparece é a tela de login. A prévia Open Graph já funciona no WhatsApp.

Problemas para quem divulga fora do app:

1. A URL com GUID é longa e feia para bio, story e mensagens.
2. O destinatário que não tem conta cai numa tela de login sem saber do que se trata, o que derruba a conversão de "cliquei" para "pedi vaga".
3. O organizador só encontra o botão de compartilhar dentro do detalhe; não há atalho em "Minhas partidas" nem logo depois de criar a pelada, que é o momento natural de divulgar.
4. Não há atalhos por canal; o link sai pelo share sheet do aparelho ou por cópia manual.
5. Um link divulgado não pode ser desativado sem cancelar a partida.

A regra atual (`BUSINESS.md`, regra 1; `SECURITY.md`; spec `0031`) é que o detalhe da partida exige conta. Esta spec abre uma **exceção estreita**: uma página pública resumida, alcançada só pelo link curto, que expõe os campos que a listagem anônima de `/explorar` já expõe (projeção da `0031`) **mais bairro, cidade e UF** — decisão do responsável de 2026-12-14. Rua, número e coordenadas continuam sempre ocultos.

Fatos do código que moldam esta spec: a sessão é validada **no navegador** (token em memória + cookie `fecha11_refresh`; o `proxy.ts` só verifica a presença do cookie), e login e renovação de sessão **recusam conta sem e-mail verificado** — logo não existe usuário "logado e não verificado"; a seleção de ocorrência (`OccurrenceSelection`) e o preview anônimo da `0009` já têm regras próprias, reaproveitadas aqui; o limite do preview anônimo é por IP e generoso (300/min) porque quem o chama é o servidor do Next.

## 3. Necessidade de negócio

| Item                     | Descrição                                                                                                                                                             |
| ------------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Usuário/papel afetado    | Organizador (divulga e pode trocar o link), visitante sem conta (clica no link), participante confirmado ("Chamar a galera"), usuário logado (vai direto ao detalhe)    |
| Decisão ou ação que muda | O organizador divulga a pelada em qualquer canal com um link curto e pode desativá-lo; quem clica entende a pelada antes de criar conta e decide pedir vaga            |
| Resultado esperado       | Mais partidas fechando o time (métrica de `BUSINESS.md`), trazendo gente de fora para dentro do app a partir do canal onde o organizador já conversa com os jogadores |
| Métrica de sucesso       | Verificável por teste: link curto abre a página sem login (E2E), prévia correta no `<head>`, nenhum campo fora da lista pública no JSON, link antigo deixa de funcionar. Medição de uso: fora do escopo |

## 4. Requisitos

**Campos públicos (referência para R3):** `matchId`, `occurrenceId`, `name`, `sportCategoryId`, `competitionLevelId`, `startsAt`, `endsAt`, `isFree`, `pricePerParticipant`, `totalCapacity`, `availableSlots`, `coverImageUrl`, `organizerRating` (agregado, como na listagem anônima), `neighborhood`, `city`, `state`, `occurrenceStatus` (`Active`/`Cancelled`) e `nextOccurrenceId` (`null` quando não se aplica). Nada além disso.

| ID  | Requisito | Prioridade | Critério de aceite |
| --- | --------- | ---------- | ------------------ |
| R1  | Cada partida (`Match`; uma série inteira compartilha o mesmo) tem um **código de compartilhamento** único, aleatório e não sequencial: **exatamente 8 caracteres** de um alfabeto fixo de 31 símbolos (minúsculas e dígitos, **sem** `0`, `o`, `1`, `l`, `i`). É gerado na criação da partida e **preenchido para as partidas já existentes**. Não muda quando a partida ou uma ocorrência é editada (só muda por R18) e nunca deriva do GUID, do nome ou do organizador. A busca por código normaliza para minúsculas | Must | Given uma partida criada When consulto seus dados Then há um código de 8 caracteres do alfabeto permitido; Given duas partidas Then os códigos diferem; Given a partida é editada ou uma ocorrência remarcada Then o código não muda; Given partidas anteriores a esta spec Then todas têm código depois da migration; Given o código em maiúsculas Then a busca acha a mesma partida |
| R2  | A rota pública `/p/<código>` abre **sem sessão** e mostra o resumo da pelada (R3), com estados de carregando, erro e não encontrada. Não redireciona o visitante para login | Must | Given um visitante sem cookie de sessão When abre `/p/<código>` válido Then vê nome, capa, data/hora, esporte, nível, preço, vagas, bairro e cidade, sem passar pelo login |
| R3  | `GET /api/v1/matches/share/<código>` é **anônimo** e devolve só os campos públicos do quadro acima. **Nunca** devolve rua, número, complemento, CEP, coordenadas (nem aproximadas), descrição, `organizerId`, nome do organizador, participantes, fotos, contagem de pendentes, `confirmedCount`, vagas externas isoladas (spec `0033`; só `availableSlots` agregado) nem o próprio `shareCode`. Chave proibida não existe no JSON (não vem `null`) | Must | Given o JSON bruto da resposta anônima When comparo com a lista de chaves públicas Then é exatamente esse conjunto; Given a partida tem descrição, rua, vagas externas e participantes Then nenhum aparece; o teste inspeciona o JSON bruto |
| R4  | **Seleção da data (reaproveita `OccurrenceSelection`, sem regra nova):** sem `occurrenceId`, a página mostra a próxima ocorrência ativa e futura; sem nenhuma, a última não cancelada; se todas estiverem canceladas, a última. Com `occurrenceId` válido e da partida, mostra essa data. `occurrenceId` inválido ou de outra partida → `404` uniforme (R5). Se a data escolhida (ou a única/última) está **cancelada**, a API responde `200` com `occurrenceStatus: "Cancelled"` e `nextOccurrenceId` (próxima ocorrência ativa e futura, ou `null`); se a data está **encerrada** (ativa e já passada), responde `200` com `occurrenceStatus: "Active"` e `nextOccurrenceId` da próxima ativa futura (ou `null`). Nos demais casos `nextOccurrenceId` é `null` | Must | Given uma série com 3 datas futuras e link sem `occurrenceId` Then a página mostra a mais próxima; Given `occurrenceId` da 2ª data Then mostra a 2ª; Given `occurrenceId` de outra partida ou não-GUID Then `404`; Given a data pedida cancelada e outra data futura ativa Then `200` com `Cancelled` e `nextOccurrenceId` dessa data, e a página mostra "Essa data foi cancelada" com "Ver próxima data"; Given a data pedida encerrada Then a página mostra "Essa data já passou" e, havendo próxima data, "Ver próxima data"; Given nenhuma próxima data Then não há botão |
| R5  | **Indisponível:** a API responde `404` com corpo idêntico para código inexistente, **código substituído por R18**, partida cancelada (`Match.Status = Cancelled`) e `occurrenceId` inválido/de outra partida (não diferencia, evita enumeração). A página mostra, nesses casos, "Essa pelada não está mais disponível" com link para `/explorar`, nunca erro técnico | Must | Given código inexistente, código antigo, partida cancelada e `occurrenceId` de outra partida When chamo a API Then `404` com corpo idêntico nos quatro; Given a página nesses casos Then o estado dedicado aparece |
| R6  | **Chamada para entrar:** a página pública mostra o botão primário "Entrar para pedir vaga" e o secundário "Criar conta". Os dois levam a `/login` e `/cadastro` com `redirect` (query codificada) para `/matches/<id>?occurrenceId=<data mostrada>`, reaproveitando o destino pós-autenticação da `0009` R4 (inclusive o desvio cadastro → verificar e-mail → login). O visitante nunca consegue reservar a partir da página pública | Must | Given o visitante na página pública When clica em "Entrar para pedir vaga" Then chega a `/login` com `redirect` seguro para o detalhe da mesma partida e data e, após autenticar, abre o detalhe; Given que não tinha conta When completa cadastro, verificação e login Then volta ao detalhe da mesma pelada; Given a página pública Then não há botão que reserve vaga |
| R7  | **Usuário logado** que abre `/p/<código>` é levado a `/matches/<id>` (com `occurrenceId` quando o link tinha; sem ele, o detalhe escolhe a data como hoje). O redirecionamento acontece **no navegador**, depois que o estado de sessão resolve; enquanto está carregando a página mostra só o esqueleto (nunca o conteúdo público para quem está logado). Visitante sem cookie resolve na hora para "anônimo". Não existe estado "logado sem e-mail verificado" (login e renovação recusam essa conta) | Must | Given usuário logado When abre `/p/<código>` Then a URL final é `/matches/<id>` e o conteúdo público nunca é exibido; Given visitante sem cookie Then vê a página pública sem esperar chamada de renovação; Given sessão expirada com cookie presente Then, após a renovação falhar, vê a página pública |
| R8  | **Pré-visualização do link** (Open Graph) em `/p/<código>`: `og:title` = nome, `og:image` = capa (nunca a foto do Google, regra da `0015`), `og:description` = categoria, data/hora e **bairro e cidade**, `og:url` = o link curto (com `occurrenceId` quando houver). Falha ou código inexistente cai em metadados genéricos da marca. A página declara `robots: noindex`. Os campos além do local são os da `0009` R7 | Must | Given o link curto colado no WhatsApp (bot sem cookie) When o bot busca a URL Then recebe `og:title`, `og:image` absoluta, `og:description` com categoria, data/hora e bairro/cidade, e `og:url` do link curto; Given código inexistente ou antigo Then metadados genéricos; Given a página Then há `robots: noindex` |
| R9  | O **código de compartilhamento** vem apenas em respostas **autenticadas**: `GET /matches/{id}` (detalhes), resposta de criação de partida/série e itens de "Organizadas" em `/me/matches`. **Nunca** na listagem anônima, no preview anônimo da `0009`, em `/me/reservations` nem na resposta pública do próprio R3. O botão de compartilhar do detalhe e o "Chamar a galera" (participante confirmado) passam a usar o link curto, com `occurrenceId` quando houver data escolhida. Sem código (resposta antiga), cai no link `/matches/<id>` atual, sem quebrar | Must | Given o detalhe com data escolhida When compartilho Then a URL é `<site>/p/<código>?occurrenceId=<data>`; sem data escolhida Then `<site>/p/<código>`; Given resposta sem código Then o link antigo é usado; Given a listagem anônima, o preview anônimo e `/me/reservations` Then o JSON não contém `shareCode`; Given a resposta de criação Then contém `shareCode` |
| R10 | **Compartilhar em mais lugares (só organizador):** (a) cada cartão da aba "Organizadas" em "Minhas partidas" ganha a ação "Compartilhar"; (b) logo depois de criar a partida (única ou série), a tela de sucesso mostra a chamada "Divulgar sua pelada", que abre o mesmo painel. Cartões de "Participações" **não** têm a ação; participante compartilha pelo detalhe (R9) | Must | Given o organizador em "Organizadas" When toca em "Compartilhar" num cartão Then o painel abre com o link curto daquela partida (e da data do cartão, se for série); Given acabou de criar uma partida Then a tela de sucesso mostra "Divulgar sua pelada" com o link pronto; Given um cartão em "Participações" Then não há a ação |
| R11 | **Painel de compartilhamento** (componente único, reaproveitado por R9, R10 e R18): botões **Compartilhar** (share sheet nativo, só se `navigator.share` existir), **WhatsApp** (`https://wa.me/?text=<texto>`), **Telegram** (`https://t.me/share/url?url=<link>&text=<texto>`) e **Copiar link**. Texto de apoio informa que, para Instagram, basta copiar o link ou usar "Compartilhar". Cada ação dá retorno visível ("Link copiado", erro de cópia). Cancelar o share sheet não é erro. Funciona em 390 px e desktop, com `data-testid` em cada botão e acessível por teclado | Must | Given o painel aberto When clico em WhatsApp Then abre `wa.me` com o texto e o link curto codificados; Given Telegram Then abre `t.me/share/url` com link e texto; Given Copiar link Then o link curto vai à área de transferência e aparece "Link copiado"; Given navegador sem Web Share API Then o botão "Compartilhar" não aparece; Given falha ao copiar Then aparece "Não foi possível copiar o link" |
| R12 | **Texto compartilhado:** nome da partida, data e hora (fuso `America/Sao_Paulo`), **bairro e cidade**, o link curto e a tagline da marca ("Faltou jogador? A gente fecha o time."). **Nunca** rua, número, coordenadas, descrição ou nome de pessoa. A URL nunca leva latitude/longitude nem dado pessoal | Must | Given o texto gerado para uma partida com rua, número e organizador conhecidos Then contém nome, data/hora, bairro, cidade, link curto e tagline, e não contém rua, número nem nome do organizador (teste de unidade sobre a função que monta o texto) |
| R13 | **Limite de uso, cache e anti-enumeração:** a rota anônima tem rate limit por IP próprio (`RateLimiting:PublicShare:PermitLimit`, padrão **300/min por IP**, igual ao `MatchPreview`, porque quem a chama é o servidor do Next, que é um único IP; sobrescrito em `appsettings.Development.json`), com `429` em Problem Details como nas demais rotas. O servidor do Next consome a rota com cache de minutos por código (+ `occurrenceId`), na página e nos metadados, para bots de preview não esgotarem a cota; por isso `availableSlots` na página pública pode ter alguns minutos de atraso (o detalhe logado é sempre atual) | Must | Given um IP excede o limite When chama a rota Then `429`; Given a página e o `generateMetadata` repetidos para o mesmo código dentro da janela de cache Then a API é chamada no máximo uma vez por janela; Given token inválido no cabeçalho Then a rota responde anônima (não autentica) |
| R14 | **Documentação e decisão registrada:** `BUSINESS.md` (exceção à regra 1: a página pública do link curto), `SECURITY.md` (superfície pública nova, **bairro/cidade/UF públicos**, risco de raspagem pelo código, limite, caches de terceiros), `API.md` (rota nova, projeção, `shareCode` nas respostas autenticadas, ação de R18), `INFRASTRUCTURE.md` (variável de rate limit), `DATA.md` (coluna do código e índice único), `ARCHITECTURE.md` (decisão registrada), nota na `0009` (R7 passa a ter local **só no link curto**) e **uma ADR** que cita a decisão do responsável de 2026-12-14 | Must | Given a spec entregue When reviso os documentos Then cada um cita a exceção, os campos públicos, o limite e a decisão de 2026-12-14; a ADR existe com status `proposto` até o aceite de Bruno |
| R15 | **Compatibilidade:** `/matches/<id>` (com GUID) continua exigindo sessão e funcionando como hoje, inclusive com a prévia Open Graph **sem local** e o retorno pós-login. Links já divulgados não quebram | Must | Given um link antigo `/matches/<guid>` sem sessão Then o comportamento é o da `0009` R4 (login e retorno) e a prévia não traz local; Given com sessão Then abre o detalhe; os testes existentes da `0009` continuam passando |
| R16 | **Página pública fiel ao design:** mesma identidade visual do detalhe (capa, selos, tokens de `assets/tokens.css`), botão primário em verde da marca, tagline no rodapé. Estados "Lotada" (`availableSlots = 0`), "Essa data já passou" e "Essa data foi cancelada" existem e mantêm "Entrar para pedir vaga" quando a data ainda faz sentido | Should | Given `availableSlots = 0` Then a página mostra "Lotada" e mantém o botão de entrar; Given data encerrada ou cancelada Then mostra o texto do estado e, se existir, "Ver próxima data" (que abre `/p/<código>?occurrenceId=<próxima>`) |
| R17 | Logs e métricas **não** registram o código de compartilhamento junto de IP ou de qualquer dado pessoal; nenhum cookie ou identificador novo é criado para quem abre a página pública | Should | Given uma chamada anônima à rota When inspeciono os logs Then não há IP associado ao código nem cookie de rastreio na resposta |
| R18 | **Gerar novo link (só o organizador da partida):** no painel de compartilhamento (R11), o organizador vê "Gerar novo link". A ação pede confirmação ("Quem já recebeu o link antigo não vai conseguir abrir"), gera um código novo (R1), invalida o anterior imediatamente na API (passa a responder `404` uniforme, R5) e atualiza o painel com o novo link. Não organizador não tem a ação e a API a recusa. Tem rate limit por usuário. Não altera reservas, datas nem `/matches/<id>` | Must | Given o organizador confirma "Gerar novo link" When a ação conclui Then o painel mostra o novo link e `GET /matches/share/<código antigo>` responde `404` idêntico ao de código inexistente; Given o organizador cancela a confirmação Then nada muda; Given outro usuário tenta a ação Then é recusada com `403`, como nas demais ações do organizador, e o código não muda; Given excesso de chamadas Then `429`; Given o código antigo está em cache do servidor do Next Then a página pública deixa de abri-lo em até a janela de cache (R13) |

## 5. Fluxos e estados

- **Caminho feliz (organizador):** cria a partida → vê "Divulgar sua pelada" → escolhe WhatsApp → o app abre `wa.me` com "Pelada do Sábado — sáb., 20/12, 19:00 — Vila Mariana, São Paulo — <link curto> — Faltou jogador? A gente fecha o time." → cola no grupo.
- **Caminho feliz (destinatário sem conta):** toca no link no WhatsApp → vê a prévia (capa, nome, data, local) → abre `/p/<código>` e vê o resumo sem login → toca "Entrar para pedir vaga" ou "Criar conta" → autentica (e verifica o e-mail, se for conta nova) → cai no detalhe da mesma pelada e data → pede a vaga (`0010`).
- **Caminho feliz (destinatário com conta):** toca no link logado → esqueleto breve → detalhe completo.
- **Trocar o link (organizador):** abre o painel → "Gerar novo link" → confirma → recebe o novo link; o antigo passa a mostrar "Essa pelada não está mais disponível".
- **Vazio:** não se aplica à página (o link sempre aponta para uma partida); "Organizadas" sem partidas não mostra a ação.
- **Carregando:** esqueleto da página enquanto a sessão resolve e enquanto a API responde; no painel, os botões nunca ficam bloqueados (o link já está no cliente); em R18, o botão mostra progresso até concluir.
- **Erro:** falha de rede ou `5xx` → "Não foi possível carregar essa pelada. Tente de novo" com "Tentar de novo"; `429` → "Muitas tentativas, aguarde um instante" com nova tentativa; `404` (código inexistente/antigo, partida cancelada, `occurrenceId` inválido) → "Essa pelada não está mais disponível", com link para `/explorar`; falha em R18 → mensagem e o link antigo continua válido.
- **Sucesso parcial:** data cancelada ou encerrada com outra data futura → estado dedicado com "Ver próxima data" (R4). Falha de cópia → mensagem e o link visível no painel para copiar manualmente.
- **Cancelamento/retry:** cancelar o share sheet nativo não mostra erro; cancelar a confirmação de R18 não muda nada; reabrir o link depois de autenticar mantém o destino (R6).

## 6. Acceptance Criteria

- [ ] Given uma partida nova When consulto seu detalhe autenticado Then há `shareCode` de 8 caracteres do alfabeto de 31 símbolos; partidas antigas também têm, após a migration; a busca aceita maiúsculas.
- [ ] Given um visitante sem sessão When abre `/p/<código>` Then vê o resumo da pelada (com bairro e cidade) sem passar pelo login e sem nenhuma chamada autenticada.
- [ ] Given a resposta anônima da API When inspeciono o JSON bruto Then só há as chaves públicas do §4 (sem rua, número, coordenadas, descrição, organizador, participantes, vagas externas nem `shareCode`).
- [ ] Given a listagem anônima, o preview anônimo da `0009` e `/me/reservations` Then o JSON não contém `shareCode`; Given a resposta de criação, o detalhe e "Organizadas" Then contêm.
- [ ] Given uma série com várias datas When abro o link sem `occurrenceId` Then vejo a próxima data ativa futura; com `occurrenceId` válido vejo aquela; com `occurrenceId` de outra partida ou não-GUID recebo `404`.
- [ ] Given a data pedida cancelada Then a API devolve `200` com `Cancelled` e `nextOccurrenceId`, e a página mostra "Essa data foi cancelada" com "Ver próxima data" quando houver; Given data encerrada Then mostra "Essa data já passou" com a mesma regra.
- [ ] Given código inexistente, código substituído, partida cancelada ou `occurrenceId` inválido Then a API devolve `404` idêntico e a página mostra "Essa pelada não está mais disponível".
- [ ] Given o visitante clica em "Entrar para pedir vaga" Then vai a `/login` com `redirect` seguro para `/matches/<id>` (com a data) e, após autenticar, abre o detalhe; o mesmo vale para "Criar conta" passando por cadastro e verificação.
- [ ] Given um usuário logado abre `/p/<código>` Then termina em `/matches/<id>` sem exibir o conteúdo público; Given visitante sem cookie Then vê a página pública sem esperar renovação de sessão.
- [ ] Given um bot sem cookie busca `/p/<código>` Then recebe `og:title`, `og:image` (absoluta, nunca a foto do Google), `og:description` com categoria, data/hora e bairro/cidade, e `og:url` do link curto, e `robots: noindex`; código inexistente ou antigo recebe metadados genéricos.
- [ ] Given o detalhe da partida When compartilho Then a URL é `<site>/p/<código>` (com `?occurrenceId=` quando há data escolhida); "Chamar a galera" idem; sem código cai no link antigo.
- [ ] Given o organizador em "Organizadas" When toca em "Compartilhar" Then o painel abre com o link curto daquela partida; cartões de "Participações" não têm a ação.
- [ ] Given o organizador acaba de criar uma partida Then a tela de sucesso mostra "Divulgar sua pelada" com o painel e o link pronto.
- [ ] Given o painel de compartilhamento Then WhatsApp abre `wa.me` com texto e link codificados, Telegram abre `t.me/share/url`, Copiar link copia e mostra "Link copiado", e o botão nativo só aparece se `navigator.share` existir; cancelar o share sheet não mostra erro.
- [ ] Given o texto compartilhado Then contém nome, data/hora, bairro, cidade, link curto e tagline, e nunca rua, número, coordenadas, descrição nem nome de pessoa.
- [ ] Given o organizador confirma "Gerar novo link" Then o painel mostra o novo link e o código antigo responde `404` idêntico ao de código inexistente; cancelar a confirmação não muda nada; usuário que não é o organizador não vê a ação e a API a recusa com `403`.
- [ ] Given um IP excede o limite da rota Then `429`; Given página e `generateMetadata` repetidos para o mesmo código na janela de cache Then a API é chamada no máximo uma vez.
- [ ] Given um link antigo `/matches/<guid>` Then continua exigindo sessão e funcionando como na `0009`, com prévia sem local (testes da `0009` seguem verdes).
- [ ] Given `availableSlots = 0` Then a página pública mostra "Lotada" e mantém o botão de entrar.
- [ ] Os documentos do R14 foram atualizados e a ADR existe, citando a decisão de 2026-12-14.
- [ ] Testes do back-end (xUnit), do front (Vitest) e E2E em Playwright cobrem visitante, usuário logado e organizador; `dotnet test`, `dotnet format --verify-no-changes`, `npm run lint`, `npm run test`, `npm run build` e `npm run test:e2e` passam.

## 7. O que fazer

1. Modelar o código de compartilhamento na partida (coluna única com índice único, gerador aleatório do alfabeto de 31 símbolos, nova tentativa em colisão), preenchendo as partidas existentes na migration; verificar a contagem de partidas antes de aplicar em produção (R1). Atualizar `DATA.md`.
2. Criar o endpoint anônimo `GET /api/v1/matches/share/<código>?occurrenceId=` reaproveitando `OccurrenceSelection`, com a projeção pública (R3), `occurrenceStatus`/`nextOccurrenceId` (R4) e o `404` uniforme (R5); criar a policy `PublicShare` (chave `RateLimiting:PublicShare:PermitLimit`, padrão 300, sobrescrita em `appsettings.Development.json`) (R13).
3. Expor `shareCode` só nas respostas autenticadas: detalhes, criação (única e série) e itens de "Organizadas" em `/me/matches`; garantir por teste que listagem anônima, preview e `/me/reservations` não o têm (R9).
4. Criar a ação de organizador "gerar novo código" (autorização igual às demais ações do organizador, rate limit por usuário, troca atômica do código) (R18).
5. Criar a rota `/p/[code]` no front: `generateMetadata` e corpo da página com a mesma busca em cache curto por código, página pública com estados, botões "Entrar para pedir vaga"/"Criar conta" com `redirect` seguro, redirecionamento no navegador para logado depois que a sessão resolve (esqueleto enquanto carrega), `robots: noindex`. Garantir que `/p` **não** entra em `PROTECTED_ROUTE_PREFIXES` do `proxy.ts` (a lista é de rotas protegidas; nada a liberar) (R2, R6, R7, R8, R16).
6. Extrair o **painel de compartilhamento** (WhatsApp, Telegram, copiar, nativo, "Gerar novo link" só para o organizador) a partir de `web/lib/share.ts` e do botão do detalhe, e a função que monta o link curto e o texto (R11, R12, R18). Reaproveitar `shareMatch` onde fizer sentido, sem duplicar.
7. Trocar o link do botão de compartilhar do detalhe e do "Chamar a galera" para o link curto (R9); adicionar "Compartilhar" nos cartões de "Organizadas" e "Divulgar sua pelada" na tela de sucesso da criação (R10).
8. Atualizar `BUSINESS.md`, `SECURITY.md`, `API.md`, `INFRASTRUCTURE.md`, `DATA.md`, `ARCHITECTURE.md`, a nota da `0009` e criar a ADR (R14); atualizar `.specs/README.md`.
9. Testes: xUnit (gerador do código, projeção, `404` uniforme, `occurrenceStatus`/`nextOccurrenceId`, rate limit, `shareCode` ausente das respostas públicas, troca de código e autorização), Vitest (painel, texto, página pública e estados, redirecionamento do logado), Playwright (visitante abre o link e vê o resumo; clica em entrar e volta à pelada; logado vai direto ao detalhe; compartilhar a partir de "Organizadas"; gerar novo link invalida o antigo).

## 8. O que não fazer

- Não expor rua, número, complemento, CEP, coordenadas (nem aproximadas), descrição, organizador, participantes, fotos de perfil, contagem de pendentes ou vagas externas na página pública ou no JSON anônimo.
- Não permitir reserva, lista de espera, chat ou qualquer ação com efeito por visitante sem conta.
- Não tornar `/matches/<id>` público nem mudar o gate de sessão do detalhe, nem incluir local na prévia dele.
- Não usar o GUID da partida como código de compartilhamento, nem um contador sequencial.
- Não indexar a página pública em buscadores (`noindex`).
- Não criar cookie, identificador ou medição de cliques para quem abre o link.
- Não incluir o nome do organizador, rua ou número no texto compartilhado.
- Não criar regra nova de seleção de data: reaproveitar `OccurrenceSelection`.
- Não implementar domínio curto próprio, expiração automática ou imagem para story.

## 9. Riscos e dependências

| Tipo        | Descrição | Mitigação |
| ----------- | --------- | --------- |
| Dependência | Depende de `0006`/`0013`/`0014` (partida, ocorrências e `OccurrenceSelection`), `0009` (destino pós-login, Open Graph), `0031` (projeção anônima e rate limit), `0033` (`availableSlots`), `0012` (cartões de "Organizadas") e `0030` (navegação global; `proxy.ts`) | Todas implementadas |
| Risco       | **Superfície pública nova:** a página expõe dados de partida, incluindo **bairro, cidade e UF**, a quem tem o link, mesmo sem conta (decisão do responsável de 2026-12-14, mudando uma regra de `BUSINESS.md`/`SECURITY.md`) | Projeção restrita (R3, teste de JSON bruto); rua, número e coordenadas nunca saem; ADR e documentos atualizados (R14); aceite formal de Bruno na ADR |
| Risco       | **Prévias em caches de terceiros** (WhatsApp, Telegram) guardam nome, data e local mesmo depois de "Gerar novo link" ou do cancelamento da pelada | Aceito; registrar em `SECURITY.md` que R18 invalida o link, não as prévias já geradas |
| Risco       | **Cache do servidor do Next** mantém uma página pública aberta por alguns minutos depois de R18 ou do cancelamento, e atrasa `availableSlots` | Aceito (janela de minutos, R13); a API responde `404` na hora; o detalhe logado é sempre atual |
| Risco       | Raspagem por varredura de códigos | 8 caracteres de 31 símbolos (≈ 40 bits), rate limit por IP (R13) e `404` uniforme (R5); a partida já é pública na listagem, então o ganho para um raspador é baixo |
| Risco       | O limite de 300/min por IP é do servidor do Next (um IP só); abuso direto à API não passa pelo cache | Limite por IP na API continua valendo contra chamadas diretas; revisar se aparecer abuso |
| Risco       | Conversão cai se a página pública exigir muitos passos | Um único botão primário; destino pós-autenticação preservado em todo o desvio (R6) |
| Risco       | Migration de preenchimento do código em tabela grande | Preencher em lote na migration; contar partidas antes de aplicar em produção |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** `dotnet test Fecha11.slnx`, `dotnet format Fecha11.slnx --verify-no-changes`, `npm run lint`, `npm run test`, `npm run build` e `npm run test:e2e` em `/web`. Verificação manual: janela anônima em 390×844 e 1280×800 abrindo `/p/<código>`; colar o link no WhatsApp Web para ver a prévia; gerar novo link e confirmar que o antigo mostra "não disponível".
- **Evidência esperada:** suítes verdes; E2E com visitante abrindo o link curto e vendo o resumo sem login, clicando em entrar e voltando ao detalhe da mesma pelada; teste que compara o JSON anônimo com a lista exata de chaves públicas; documentos e ADR atualizados.
- **Comportamento observável:** o organizador compartilha de três lugares com um link curto e atalhos por canal, e pode trocar o link; quem clica sem conta entende a pelada (inclusive onde fica, por bairro e cidade) antes de entrar; quem tem conta cai direto no detalhe; rua, número e coordenadas nunca aparecem fora do detalhe de quem tem vaga confirmada.

## 11. Perguntas abertas e premissas

Todas as premissas abaixo foram **confirmadas pelo responsável em 2026-12-14** (quiz do refinamento). Nenhuma pergunta bloqueante.

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
| ----------------- | ------- | ----------- | ----------- |
| **Decidido:** visitante sem conta vê **página pública** da pelada (não o login primeiro); muda a regra 1 de `BUSINESS.md` só para o link curto. Aceite formal na ADR é de Bruno | R2, R6, R14 | Não | Bruno |
| **Decidido:** a página pública, o texto compartilhado e a prévia do link curto mostram **bairro e cidade** (e UF na página); a prévia de `/matches/<id>` continua sem local | R3, R8, R12, R15 | Não | Bruno |
| **Decidido:** um código por partida (série inteira); a data vai em `?occurrenceId=` | R1, R9 | Não | Bruno |
| **Decidido:** o organizador pode **gerar novo link**, invalidando o anterior (prévias de terceiros já geradas não são invalidadas) | R18 | Não | Bruno |
| **Decidido:** data cancelada mostra estado amigável com "Ver próxima data"; `occurrenceId` inválido ou de outra partida dá `404` igual à `0009` | R4, R5 | Não | Bruno |
| **Decidido:** cache de minutos é aceitável para `availableSlots` na página pública | R13 | Não | Bruno |
| **Decidido:** logado é redirecionado no navegador, com esqueleto enquanto a sessão resolve | R7 | Não | Bruno |
| **Decidido:** link em `<site>/p/<código>`, sem domínio curto próprio | Escopo | Não | Bruno |
| **Decidido:** organizador compartilha em "Organizadas" e após criar e é o único a gerar novo link; participante só pelo detalhe; Instagram sem botão próprio | R10, R11, R18 | Não | Bruno |
| **Decidido:** medir cliques e reservas ficou de fora (pode virar spec própria, com revisão de LGPD) | Escopo | Não | Bruno |
| **Premissa técnica (para o plano):** o limite por usuário de R18 pode reaproveitar uma policy existente ou criar uma própria; o plano escolhe, sem o geocoder (a ação não chama o Google) | R18 | Não | Plano |

## 12. Refinamento

| Data | O que mudou | Motivo |
| ---- | ----------- | ------ |
| 2026-12-14 | Spec criada (rascunho) | Pedido de link de compartilhamento da pelada para divulgação em outros canais; o botão, o Open Graph e o retorno pós-login já existiam (`0009`) e a lacuna é o link curto, a página pública e os pontos de entrada |
| 2026-12-14 | R1: tamanho exato (8) e alfabeto fixo de 31 símbolos; busca normaliza para minúsculas | Critério "≥ 8 caracteres sem ambíguos" não era verificável |
| 2026-12-14 | R3: incluídos `matchId`, `occurrenceId`, `neighborhood`, `city`, `state`, `occurrenceStatus`, `nextOccurrenceId` | R6/R7 precisam de `matchId`/`occurrenceId`; bairro/cidade por decisão do responsável; estados de data por R4 |
| 2026-12-14 | R4/R5: seleção reaproveita `OccurrenceSelection`; `occurrenceId` inválido → `404`; data cancelada → `200` com `Cancelled` e próxima data; removido "série sem data futura → 404" | A versão anterior contradizia o código (`OccurrenceSelection`, preview da `0009`) e a si mesma (R5 × R16); decisões do quiz |
| 2026-12-14 | R7: redirecionamento do logado no navegador; removido o estado "logado sem e-mail verificado" | Login e renovação recusam conta não verificada, e a sessão só é validada no navegador (`auth-context`, `proxy.ts`) |
| 2026-12-14 | R8/R12: bairro e cidade na prévia e no texto compartilhado; R15: prévia de `/matches/<id>` segue sem local | Decisão do responsável no quiz |
| 2026-12-14 | R9/R10: `shareCode` também na criação e em "Organizadas" de `/me/matches`; compartilhar em "Organizadas" só para o organizador | Esses payloads não traziam o código; decisão do quiz sobre quem vê cada ponto |
| 2026-12-14 | R13: limite 300/min por IP (como `MatchPreview`); removido `Retry-After`; cache de minutos na página e nos metadados | O limite de 60/min proposto esgotaria com o servidor do Next (um IP só); `OnRejected` atual não envia `Retry-After` |
| 2026-12-14 | Novo R18 "Gerar novo link" (Must), com critérios, riscos e passos | Requisito novo pedido pelo responsável no quiz (antes estava fora do escopo) |
| 2026-12-14 | R18: recusa a não organizador explicitada como `403` | Alinhar ao padrão de `CancelMatchUseCase` ao planejar (`.plans/0038-shareable-match-link-plan.md`) |
| 2026-12-14 | §7: removido "liberar `/p/*` no `proxy.ts`"; §11: premissas viraram decisões; status `rascunho` → `pronta` | `proxy.ts` só lista rotas protegidas; premissas confirmadas, sem perguntas bloqueantes |
| 2026-12-18 | Status `pronta` → `concluída` | Bruno concluiu as verificações manuais e finalizou a spec |
