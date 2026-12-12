# 0022 — Coordenada aproximada na listagem de partidas (pin do mapa) e `distanceKm` com 1 casa

- **Status:** proposto (a opção A foi decidida pelo Bruno em 2026-12-11, pergunta B1 do plano 0016; o texto deste ADR aguarda decisão explícita de Bruno Silva; nunca `aceito` sem ela)
- **Data:** 2026-12-12

## Contexto

A spec `0016-interactive-map` exige pins "na posição geográfica correta" (R1), mas `GET /api/v1/matches` não devolvia coordenadas e o `SECURITY.md` dizia que **latitude/longitude nunca aparecem em nenhuma resposta**, além de pedir localização **aproximada** antes da aprovação (`BUSINESS.md`, regra de negócio 5). Pin na coordenada exata violaria os dois e revelaria o endereço de quem ainda não foi aprovado.

Além disso, a listagem devolvia `distanceKm` **sem arredondar** (achado registrado em `SECURITY.md`, "Risco residual de trilateração"), ao contrário de `GET /matches/{id}`, que arredonda a 1 casa (decisão D6 da 0009).

## Decisão

1. `GET /api/v1/matches` passa a devolver, em cada item, `latitude` e `longitude` **aproximadas**: a coordenada armazenada em `MatchLocation.Coordinates` **arredondada a 2 casas decimais** (≈ 1,1 km), `MidpointRounding.AwayFromZero`, calculada em memória depois de materializar a consulta (a coordenada exata nunca sai do use case). Sem coluna nova e sem migration.
2. `distanceKm` da listagem passa a ser **arredondado a 1 casa decimal**, alinhando-a ao detalhe. A ordenação `sortBy=Distance` continua pelo `ST_Distance` real, nunca pelo valor arredondado.
3. **Exceção restrita:** só a listagem devolve coordenada (aproximada). Detalhes, preview anônimo, `/me/matches` e `/me/reservations` continuam sem coordenada nenhuma, e o endereço completo continua só para o organizador e o participante confirmado.
4. O front agrupa pins que caem na mesma coordenada aproximada em um único pin (a célula de 2 casas faz isso com frequência), para que nenhuma partida fique escondida.

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| A: arredondar a 2 casas no back (escolhida) | Simples e determinística; fácil de testar; consistente com "bairro/cidade" do `SECURITY.md`; sem migration | Pins de partidas próximas colapsam na mesma célula (≈ 1 km) | — |
| B: deslocamento determinístico de até ≈ 500 m por local | Menos pins empilhados; esconde a grade | Mais complexo de testar; sem ganho real de privacidade sobre A | Complexidade sem benefício claro |
| C: coordenada exata | Pin no ponto real | Expõe o endereço antes da aprovação; exige reescrever a regra do `SECURITY.md` | Viola `BUSINESS.md`/`SECURITY.md` |
| Endpoint separado só para o mapa | Isola a exposição | Spec 0016 proíbe um segundo endpoint de busca; duplicaria filtros | Contraria a spec |

## Consequências

- **Positivas:** o mapa funciona sem expor o local real; `distanceKm` da listagem alinha-se ao detalhe; nenhuma migration; contrato aditivo (campos novos).
- **Negativas:** o pin fica a até ≈ 0,8 km do local real; partidas na mesma célula viram um pin só (tratado no front); `distanceKm` com menos precisão na lista (os cards já formatavam com 1 casa).
- **Risco residual mantido (não fechado):** com três pontos de referência a trilateração a 0,1 km ainda localiza em dezenas de metros, **mais fino** que a célula de 2 casas. O arredondamento do `distanceKm` só alinha a listagem ao detalhe; o risco já aceito em `GET /matches/{id}` (`SECURITY.md`) continua. Mitigação futura possível, fora desta decisão: rate limit nas rotas de leitura e ruído controlado na distância.
- **Impacto em código:** `ListMatchesUseCase` (`MatchListItem`, arredondamento em memória), `MatchesController` (`MatchListItemResponse`/`ToResponse`), `web/components/match-card.tsx` (tipo), testes `MatchMapCoordinatesTests`. `API.md`, `SECURITY.md` e `DATA.md` atualizados no mesmo commit do código.
