# 0039 — Teto mensal de chamadas à Places API e foto do Google uma vez por partida

- **Status:** aceito (Bruno Silva, 2026-12-18)
- **Data:** 2026-12-18
- **Spec:** `.specs/0015-match-image-upload.md` (R15, R16)

## Contexto

"Usar imagem do local" gasta até 3 chamadas pagas da Places API (busca, detalhes, foto) e os detalhes da partida repetem 2 delas a cada abertura. Desde março de 2025 o Google dá uma franquia gratuita mensal por SKU (1.000 no menor caso). Bruno pediu que o uso nunca atinja a cota paga e que cada partida só possa usar a foto do Google uma vez.

## Decisão

1. **Teto mensal no servidor, por tipo de chamada** (`search`, `details`, `photo`), em Postgres (`PlacesApiUsages`, chave `(Period, Kind)`): um `INSERT ... ON CONFLICT DO UPDATE ... WHERE Calls < limite` atômico, que vale entre instâncias e reinícios. A reserva é feita **antes** da chamada e nunca devolvida (chamada que falha também conta). Mês do fuso do Pacífico (ciclo de cobrança do Google).
2. **Limite configurável `PlaceImages:MonthlyCallLimit`**: padrão 900, máximo 999 (a inicialização falha fora de 0–999), `0` desliga a foto do Google. Teto atingido devolve `503 place-lookup-unavailable`, sem chamar o Google.
3. **Foto do Google uma vez por partida:** `Matches.PlaceImageUsed`, definido junto da troca da capa por compare-and-set e nunca desfeito. `place-lookup` e `PUT place` respondem `409 place-image-already-used` antes de chamar o Google. Falha, timeout, teto ou local sem foto não consomem o direito. Os detalhes expõem `placeImageUsed` só ao organizador.
4. **Migration** `AddPlacesCallBudgetAndPlaceImageUsed`: tabela nova e coluna com padrão `false`, marcando `true` onde a capa já é `GooglePlace`.

## Alternativas consideradas

- **Contador em memória:** zera a cada reinício e não vale com mais de uma instância; não garante o teto.
- **Só a cota diária no Google Cloud:** é rede de segurança útil, mas não impede a cobrança por si e o servidor não saberia explicar a recusa ao usuário. Mantida como complemento (P-4).
- **Cache da foto:** proibido pelos termos do Google (ADR 0023, decisão 5).
- **Direito por pessoa em todas as partidas:** descartado por Bruno em favor de "por partida".

## Consequências

- O tráfego da Places API deste servidor nunca passa de 999 chamadas por tipo e mês, abaixo da franquia gratuita. O contador não vê chamadas de outras origens com a mesma chave; por isso a cota diária e o orçamento no Google Cloud continuam recomendados.
- Com o teto esgotado, a foto do Google some dos detalhes até o mês seguinte (a capa volta ao fallback na tela); upload próprio segue funcionando.
- `Down` da migration perde a marca de "foto do Google já usada".
- Aceite formal de Bruno em 2026-12-18.
