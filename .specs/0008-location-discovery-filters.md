# 0008 — Location-based discovery & filters

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída — mesclada na `main` (PR #16)
- **Slug:** location-discovery-filters
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-07
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p0-core-mvp-breakdown.md`; `.specs/0007-match-listing.md`; `.docs/BUSINESS.md`, `.docs/ARCHITECTURE.md` (PostGIS), `.docs/INTEGRATIONS.md` (Google Maps)

## 1. Escopo

### Dentro do escopo

- Permissão de localização do dispositivo (GPS) e busca manual por cidade/bairro/endereço (Google Maps geocoding) quando negada ou indisponível.
- Cálculo de distância via PostGIS, com raio de busca configurável: 5, 10, 20, 30, 50 km.
- Filtros: categoria esportiva, nível de competição, faixa etária, preço, "só gratuitas", vagas disponíveis, data, dia da semana, faixa de horário, distância.
- Ordenações: mais próximas, mais recentes, em breve, mais vagas disponíveis.
- Priorização de partidas futuras que ainda aceitam reserva (`BUSINESS.md`).

### Fora do escopo

- Mapa interativo (visualização em mapa) — P1 (`ROADMAP.md`).
- Listagem básica/paginação/card — já entregue em `0007` (esta spec estende, não recria).
- Detalhes da partida → `0009`.
- Pré-preencher qualquer filtro (categoria, nível, idade, horário) a partir de `UserPreference` (módulo Users, spec 0005) — apesar de §3 falar em "no horário/categoria que prefere", todos os filtros desta spec são entrada manual do usuário na tela, nunca derivados do perfil/preferência salvos (decisão de 2026-12-07, ver §12). Reconciliar com `UserPreference` fica para um pedido de produto futuro explícito.
- "Partidas que ainda aceitam reserva" (§2, citando `BUSINESS.md`) é atendido pelo filtro de futuras/ativas já herdado de `0007` (`StartsAt > now`, status ativos); excluir partidas **lotadas** depende de reservas confirmadas e fica para `0010` (mesma limitação de `availableSlots` já documentada em `0007`).

## 2. Contexto

"Descoberta baseada em localização é um recurso central, não um extra opcional" (`BUSINESS.md`, princípio #3). Esta spec constrói sobre a listagem básica (0007), adicionando a dimensão geográfica e os filtros que tornam a descoberta realmente útil.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Usuário autenticado |
| Decisão ou ação que muda | Usuário encontra partidas relevantes para ele (perto, no horário/categoria que prefere) |
| Resultado esperado | Lista filtrada e ordenada por relevância geográfica e preferências |
| Métrica de sucesso | % de partidas que fecham o time (hipótese de `BUSINESS.md`) — descoberta eficaz é pré-condição |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Permissão de localização do dispositivo | Must | Given o usuário permite acesso à localização, When abrir "Explorar", Then a lista já vem ordenada/filtrada por proximidade |
| R2 | Busca manual quando a permissão é negada | Must | Given a permissão negada ou indisponível, When buscar por cidade/bairro/endereço, Then o sistema geocodifica (Google Maps) e usa esse ponto como referência |
| R3 | Raio de busca configurável | Must | Given as opções 5/10/20/30/50 km, When escolher uma, Then só aparecem partidas dentro do raio |
| R4 | Cálculo de distância | Must | Given a localização de referência e a localização de uma partida, Then a distância exibida é calculada via PostGIS e bate com a distância real (tolerância razoável) |
| R5 | Filtro por categoria esportiva | Must | Given uma categoria escolhida, Then só partidas dessa categoria aparecem |
| R6 | Filtro por nível de competição | Must | Given um nível escolhido, Then só partidas desse nível aparecem |
| R7 | Filtro por faixa etária | Must | Given `minAge`/`maxAge` escolhidos manualmente pelo usuário na própria tela (decisão de 2026-12-07, ver §12), When aplicar, Then só partidas cuja faixa `[Match.MinAge, Match.MaxAge]` (tratando `null` como sem limite) tem sobreposição com `[minAge, maxAge]` aparecem — **não** é derivado da idade real do usuário (`UserProfile.BirthDate`) nem da preferência salva (`UserPreference.MinPreferredAge`/`MaxPreferredAge`, módulo Users); nenhuma leitura cross-module nova é introduzida por este requisito |
| R8 | Filtro por preço / só gratuitas | Must | Given o filtro "só gratuitas" ativo, Then só partidas com `IsFree=true` aparecem |
| R9 | Filtro por vagas disponíveis | Must | Given o filtro "com vaga" ativo, Then só partidas com vagas disponíveis > 0 aparecem |
| R10 | Filtro por data / dia da semana / horário | Must | Given um filtro de data, dia da semana ou faixa de horário, Then só partidas que batem aparecem |
| R11 | Ordenações | Must | Given cada opção de ordenação (mais próximas, mais recentes, em breve, mais vagas), Then a lista reordena corretamente |
| R12 | Combinação de filtros | Must | Given múltiplos filtros ativos ao mesmo tempo, Then o resultado atende a todos simultaneamente (E lógico) |
| R13 | Estado inicial sem localização conhecida | Must | Given a tela recém-aberta, antes de o usuário responder ao pedido de permissão ou buscar manualmente, Then a lista aparece ordenada por "em breve" (herdada de `0007-match-listing`), sem distância calculada e sem o filtro de raio aplicado, em vez de tela vazia ou erro |

## 5. Fluxos e estados

- **Caminho feliz:** usuário permite localização (ou busca manualmente) → escolhe raio e filtros → vê a lista ordenada e filtrada.
- **Vazio:** nenhuma partida atende aos filtros — estado vazio sugerindo ampliar o raio ou remover filtros.
- **Carregando:** indicador ao aplicar filtro/raio/busca.
- **Erro:** falha ao geocodificar o endereço buscado, ou falha da API de localização — mensagem clara, com fallback para busca manual.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** usuário pode limpar filtros a qualquer momento.

## 6. Acceptance Criteria

- [ ] Given permissão de localização concedida, When abrir a tela, Then a lista é ordenada/filtrada por proximidade automaticamente.
- [ ] Given permissão negada, When buscar por um endereço, Then a busca geocodifica e usa esse ponto como referência.
- [ ] Given um raio de 5 km, When aplicar, Then só partidas dentro de 5 km aparecem.
- [ ] Given os filtros de categoria + nível + "com vaga" combinados, When aplicar, Then só partidas que atendem aos três aparecem.
- [ ] Given a ordenação "mais vagas disponíveis", When aplicar, Then a lista reordena de acordo.
- [ ] Given nenhum resultado após filtrar, Then aparece o estado vazio com sugestão de ajuste.
- [ ] Given a tela recém-aberta sem localização ainda respondida, Then a lista aparece ordenada por "em breve", sem erro nem tela vazia.

## 7. O que fazer

1. Endpoint `GET /api/v1/matches` estendido (spec 0007) com parâmetros de localização, raio, filtros e ordenação.
2. Consulta PostGIS (`ST_DWithin`/`ST_Distance` ou equivalente) sobre `MatchLocation`.
3. Integração com Google Maps Platform para geocodificação de busca manual (`INTEGRATIONS.md`).
4. UI de filtros (chips, seletor de raio, busca de endereço) seguindo as telas de referência (`assets/screens/explorar-*.png`).
5. Lógica de permissão de geolocalização no front (com fallback gracioso para busca manual).

## 8. O que não fazer

- Não implementar mapa interativo (só lista com distância calculada).
- Não persistir a localização do usuário além do necessário para a sessão de busca atual (não é um dado de perfil nesta spec).

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Google Maps Platform precisa estar provisionado (`INTEGRATIONS.md` deixa cota/chave como passo manual) | Em teste automatizado, usar fake/stub da geocodificação (`TESTING.md`) |
| Dependência | Índice geográfico em `MatchOccurrence`/`MatchLocation` (`DATA.md` já prevê) | Criar o índice GiST na migration desta spec, se ainda não existir |
| Risco | Consulta combinando muitos filtros pode ficar lenta sem os índices certos | Medir com dado de teste realista antes de considerar pronto; escala é pequena no MVP (premissa de `ARCHITECTURE.md`), risco baixo por ora |
| Risco | Esta ordenação será estendida por `0025-friend-groups-match-integration` (filtro "partidas da minha turma") e por `0029-organizer-subscription-plans` (destaque de assinante), ambas do épico `p2-future` | Não é retrabalho surpresa — já registrado como dependência nas duas |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** testes de integração cobrindo cada filtro isoladamente, a combinação de filtros, cada ordenação e o cálculo de distância contra coordenadas conhecidas.
- **Evidência esperada:** suíte de testes passando; busca manual por um endereço real retornando partidas corretas em ambiente de teste/dev (com Google Maps real ou sandbox).
- **Comportamento observável:** mudar o raio ou um filtro atualiza a lista imediatamente.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Raio padrão quando a localização é concedida (premissa: 10 km) | Baixo | Não | Bruno |
| Tolerância aceitável de precisão no cálculo de distância (premissa: a que o PostGIS/`ST_Distance` entregar nativamente, sem arredondamento customizado) | Baixo | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Oitava spec do épico `p0-core-mvp` |
| 2026-12-05 | Adicionado R13: estado inicial antes de a localização ser conhecida | Lacuna real: a spec cobria "permissão concedida" e "permissão negada", mas não o instante entre abrir a tela e o usuário responder ao pedido de permissão |
| 2026-12-05 | Adicionada nota cruzada de que `0025` e `0029` (épico `p2-future`) estendem a ordenação | Rastreabilidade entre épicos, descoberta ao planejar o P2 |
| 2026-12-07 | R7 reescrito: faixa etária é filtro manual (`minAge`/`maxAge` escolhidos na tela), nunca derivado da idade real do usuário nem de `UserPreference`. Adicionada exclusão explícita em "Fora do escopo" sobre não pré-preencher filtros a partir de `UserPreference`, e mapeamento de "partidas que ainda aceitam reserva" para o filtro de futuras/ativas já existente | R7 tinha duas leituras com impactos arquiteturais diferentes (filtro manual vs. elegibilidade automática via leitura cross-module do módulo Users) — pergunta bloqueante levada a Bruno antes do plano (`implement-me`, pendência do tipo "duas interpretações do requisito"); resposta: filtro manual, sem leitura cross-module |
