# 0009 — Match details page

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída — mesclada na `main` (PR #17)
- **Slug:** match-details
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-07
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p0-core-mvp-breakdown.md`; `.specs/0007-match-listing.md`, `.specs/0008-location-discovery-filters.md`; `.docs/BUSINESS.md`, `.docs/SECURITY.md`

## 1. Escopo

### Dentro do escopo

- Página de detalhes de uma ocorrência de partida: nome, descrição, categoria, nível, faixa etária, data/hora, preço, organizador (nome de exibição), capacidade, vagas disponíveis (proxy = capacidade total, como em 0007, até 0010 existir), instruções adicionais, localização **aproximada** (bairro/cidade, distância, mapa aproximado).
- URL compartilhável da partida (`/matches/{id}`), exigindo autenticação para ver o conteúdo (redireciona para login/cadastro e volta à partida após autenticar — PRD §3.15).
- Botão de compartilhar (copia o link).

### Fora do escopo

- Solicitar reserva de fato, ou revelar o endereço completo após aprovação — depende do domínio de reservas, ainda não implementado (`0010`, backlog Fase 2). Nesta spec, a tela sempre mostra o estado "não reservado" (localização aproximada, sem ação de reserva funcional — o botão existe na tela de referência mas fica desabilitado/"em breve" até 0010 existir).
- Escalação de participantes confirmados (depende de reservas) — mesma observação acima.

## 2. Contexto

PRD exige que o endereço completo só seja revelado após a aprovação da reserva, e que um link compartilhado exija login antes de mostrar o conteúdo (`BUSINESS.md`, `SECURITY.md`, PRD §3.11/§3.15). Esta spec entrega a tela e a regra de visibilidade de localização; a ação de reservar propriamente dita é a próxima fase.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Usuário autenticado (e visitante não autenticado, que é redirecionado) |
| Decisão ou ação que muda | Usuário decide se quer solicitar participação, com informação suficiente mas sem o endereço completo ainda |
| Resultado esperado | Página de detalhes completa, pronta para a spec 0010 adicionar a ação de reserva |
| Métrica de sucesso | Base para a jornada de reserva da Fase 2 |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Exibir todos os dados não sensíveis da partida | Must | Given uma partida existente, When abrir seus detalhes, Then todos os campos de `Match`/`MatchOccurrence` (exceto endereço completo) aparecem corretamente |
| R2 | Localização aproximada antes de reserva confirmada | Must | Given qualquer usuário (sem reserva confirmada), When ver os detalhes, Then só bairro/cidade/distância aparecem, nunca o endereço completo |
| R3 | Organizador identificado por nome de exibição | Must | Given a partida tem um organizador, Then o nome de exibição aparece (nunca o e-mail ou outro dado sensível dele) |
| R4 | URL compartilhável exige login | Must | Given um visitante não autenticado abrindo o link direto da partida, When acessar, Then é redirecionado para login/cadastro e, após autenticar, volta para a mesma partida. Isso vale tanto para quem já tem conta (login direto) quanto para quem precisa se cadastrar primeiro — nesse caso, o retorno à partida acontece só depois do cadastro **e** da verificação de e-mail (`0002`), já que conta não verificada não acessa conteúdo protegido; a URL de destino é preservada durante todo o desvio (cadastro → verificar e-mail → login). Exceção restrita: a tag `<head>` de pré-visualização do link (R7) é pública, por ser lida por bots que não autenticam — o conteúdo da página continua gated |
| R5 | Botão de compartilhar | Must | Given a tela de detalhes, When clicar em compartilhar, Then o navegador abre o share sheet nativo (Web Share API) quando disponível, com fallback para copiar o link; o texto compartilhado inclui o nome da partida e a tagline, pronto para colar no WhatsApp |
| R7 | Pré-visualização do link (Open Graph) | Must | Given o link de uma partida colado no WhatsApp ou outro app, Then aparece uma prévia com imagem de capa, nome da partida e descrição curta (meta tags Open Graph). **Exceção explícita a R4:** só a tag `<head>` (nome, imagem de capa, categoria, data — os mesmos campos já públicos antes da aprovação por R2) é servida sem exigir login, porque bots de preview (WhatsApp etc.) não autenticam; o **conteúdo** da página (corpo, mapa, organizador, demais campos) continua exigindo login normalmente. Nenhum campo sensível (endereço completo, dado do organizador além do nome de exibição) entra nessa exceção **Nota (spec `0038`):** o local (bairro e cidade) passa a ser público **só no link curto** `/p/<código>`; a prévia de `/matches/<id>` continua sem local. |
| R6 | Partida inexistente ou cancelada | Must | Given um ID de partida inválido ou cancelada, When acessar, Then a tela mostra um estado claro (não um erro técnico) |

## 5. Fluxos e estados

- **Caminho feliz:** usuário vem da listagem (0007/0008) ou de um link compartilhado → vê os detalhes completos (exceto endereço) → eventualmente compartilha.
- **Vazio:** não se aplica.
- **Carregando:** tela mostra carregando enquanto busca os dados.
- **Erro:** partida não encontrada ou cancelada — estado dedicado, não um erro genérico.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** não se aplica.

## 6. Acceptance Criteria

- [x] Given uma partida existente, When abrir os detalhes, Then todos os campos não sensíveis aparecem corretamente.
- [x] Given qualquer usuário, Then o endereço completo nunca aparece nesta spec (só aproximado).
- [x] Given um visitante não autenticado com o link direto, When acessar, Then é levado ao login/cadastro e retorna à partida depois de autenticar.
- [x] Given um visitante que precisa se cadastrar (não tinha conta), When completar cadastro + verificação de e-mail + login, Then ainda assim retorna à partida original, não à tela inicial.
- [x] Given uma partida cancelada ou inexistente, When acessar, Then a tela mostra um estado claro.
- [x] Given o link de uma partida colado num app de preview (ex.: WhatsApp Web, sem login), When o bot busca a URL, Then recebe as meta tags Open Graph com nome/imagem/categoria/data, sem precisar autenticar.
- [x] Given o mesmo link aberto por uma pessoa num navegador, Then o conteúdo da página continua exigindo login normalmente (a exceção é só para as meta tags, não para o corpo da página).

## 7. O que fazer

1. Endpoint `GET /api/v1/matches/{id}` retornando os detalhes completos (exceto endereço completo, sempre omitido nesta spec).
2. Página de detalhes no front, seguindo `assets/screens/detalhe-escuro.png` (estado "antes de pedir vaga").
3. Lógica de redirecionamento pós-login para a URL original (PRD §3.15), reaproveitando a sessão da spec 0003.
4. Botão de compartilhar: Web Share API com fallback de copiar link.
5. Metadados Open Graph server-side (nome, imagem de capa, categoria, data) para a página de detalhes, servidos independentemente de autenticação — ver R7.

## 8. O que não fazer

- Não implementar a ação de solicitar reserva (botão existe na referência visual, mas funcionalmente desabilitado/"em breve" nesta spec).
- Não revelar endereço completo em nenhuma circunstância nesta spec (não há reserva confirmada possível ainda).

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Precisa de partidas existentes (0006) e da tela de listagem (0007/0008) para navegar até aqui | Ordem do mapa já garante isso |
| Risco | Quando a spec 0010 (reserva) for implementada, esta página precisará ser estendida (botão de reservar funcional, revelação condicional de endereço) | Desenhar o componente de localização já preparado para alternar entre "aproximada" e "completa" por uma prop/estado, facilitando a extensão futura sem reescrever a tela |
| Dependência | O "retorno à URL original" (R4) precisa sobreviver ao desvio inteiro de cadastro (spec 0002) quando o visitante não tem conta — não é só um parâmetro de retorno do login (spec 0003) | O mecanismo de "next URL" precisa ser carregado de ponta a ponta (cadastro → verificação de e-mail → login), não implementado isoladamente em cada spec; mencionar isso explicitamente no plano de `implement-me` desta spec |
| Risco | R7 abre uma exceção pontual à regra "autenticação sempre exigida" (R4), só para a tag `<head>` | Limitar estritamente aos campos já considerados públicos por R2 (nome, categoria, data, imagem); nunca incluir organizador, endereço ou qualquer campo que R2/R3 não liberem hoje |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo exibição de detalhes, ocultação do endereço completo, e o redirecionamento de login a partir de um link direto.
- **Evidência esperada:** suíte de testes passando; link de uma partida aberto em aba anônima redireciona para login e volta à partida certa depois.
- **Comportamento observável:** endereço completo nunca aparece em nenhuma resposta de API desta spec.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Botão de reservar aparece desabilitado/"em breve", ou fica oculto até a spec 0010 existir | Baixo, cosmético | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Nona spec do épico `p0-core-mvp` |
| 2026-12-05 | R4 detalhado para cobrir o caso de cadastro novo (não só login); adicionada dependência sobre o mecanismo de "next URL" atravessar cadastro+verificação+login | R4 original só mencionava "autenticar" de forma genérica, sem esclarecer se cobria o desvio completo de cadastro para quem ainda não tem conta |
| 2026-12-05 | R5 upgradado para Web Share API/WhatsApp; adicionado R7 (Open Graph), com exceção explícita e limitada a R4 | Ao planejar o épico `p1-mvp-completion`, "Compartilhamento de partida" (P1 do `ROADMAP.md`) acabou quase todo coberto por esta spec (P0) desde a criação — fechado aqui por patch em vez de virar uma spec nova no P1, evitando duplicar a capacidade |
| 2026-12-07 | Implementação (plano `.plans/0009-match-details-plan.md`, ADR 0012 aceito): **sem mapa nesta spec** (o design aprovado `detalhe-escuro.png` não tem mapa, só o texto "Local aproximado: bairro, cidade"; mapa interativo é a 0016) — **premissa a confirmar pelo Bruno no PR**, é um desvio do "mapa aproximado" citado na seção 1; botão "Quero jogar" **desabilitado com "Em breve"** (resolve a pergunta da seção 11); a imagem OG é a capa SVG de fallback até a 0015 (muitos apps de preview não renderizam SVG); o retorno pós-cadastro funciona só no mesmo navegador (destino em `localStorage`, 24 h; e-mail aberto em outro dispositivo cai em `/perfil`) | Decisões D1–D6 e premissas P1–P4 do plano; critérios de aceite da seção 6 cobertos por `MatchDetailsTests` (back), Vitest e Playwright (`match-details.spec.ts`, `match-post-auth-redirect.spec.ts`) |
