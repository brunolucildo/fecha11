# 0039 — Retirada da foto do Google Places da capa da partida

- **Status:** aceito (Bruno Silva, 2026-12-18)
- **Data:** 2026-12-18
- **Spec:** `.specs/0015-match-image-upload.md` (R3 e R4 retirados)
- **Substitui:** decisão 5 e as colunas de Google Places da ADR 0023

## Contexto

A spec 0015 entregou duas fontes de capa: upload próprio e "Usar imagem do local" (foto do Google Places, só referência, atribuição obrigatória, visível apenas nos detalhes). Ao testar com a chave real, Bruno viu que a capa continuava com a imagem padrão no seletor, na criação e nos cartões (por exigência dos termos do Google), e a funcionalidade tem custo recorrente (até 3 chamadas pagas por uso e 2 a cada abertura de detalhes, sem cache permitido). Bruno decidiu retirar a funcionalidade: a capa passa a ser só a imagem anexada pelo usuário.

## Decisão

1. **Remover a foto do Google Places do produto:** endpoints `POST .../image/place-lookup`, `PUT .../image/place` e `GET .../place-image` (agora `404`), `IPlaceImageProvider` (Google e fake), casos de uso, `selectionToken`, políticas de rate limit `PlaceLookups` e `PlaceImage`, o botão "Usar imagem do local", a atribuição e a busca da foto nos detalhes.
2. **Banco (limpar tudo):** a migration `RemoveGooglePlaceCover` converte as capas `GooglePlace` em `None` e remove a coluna `Matches.CoverPlaceId`; `MatchCoverImageSource` passa a ter só `None` e `Upload`. O `Down` recria a coluna vazia; os identificadores de local e a origem `GooglePlace` não são recuperáveis.
3. **Mantido:** upload e remoção de capa, regravação em JPEG sem EXIF, `CoverImageUrlBuilder`, fallback da marca, `coverImageSource` nos detalhes (`None`/`Upload`).
4. **`GOOGLE_MAPS_API_KEY`** continua necessária só para a geocodificação (Geocoding API); a Places API (New) deixa de ser usada e não precisa ser habilitada nem ter teto de gasto próprio.

## Alternativas consideradas

- **Manter com teto mensal e "uma vez por partida":** implementado e descartado antes de mesclar (PR #57, fechado). Mais código e custo operacional para um recurso que o produto não precisa agora.
- **Só esconder o botão e deixar o código e as colunas:** menor risco imediato, mas deixa código morto, coluna sem uso e rotas pagas acessíveis.
- **Foto genérica gratuita (Wikimedia/Unsplash):** não mostra o local real e muda a spec; fora do escopo.

## Consequências

- Nenhuma chamada à Places API e nenhum custo associado.
- As partidas que tinham a foto do Google passam a mostrar a capa padrão (já era o que os cartões mostravam); o organizador pode enviar uma foto própria.
- Reintroduzir a funcionalidade exige nova decisão, nova spec e nova migration.
- Aceite formal de Bruno em 2026-12-18.
