# 0023 — Capa da partida: colunas em `Matches`, contratos de imagem em `/Shared` e imagens regravadas em JPEG

- **Status:** aceito (Bruno Silva, 2026-12-12, quiz de decisões da spec 0015: SkiaSharp, JPEG, Google só nos detalhes; as demais decisões estão no plano `0015-match-image-upload-plan.md`, revisado pelo Advisor)
- **Data:** 2026-12-12
- **Atualização (2026-12-18):** as decisões sobre a foto do Google Places (colunas `CoverPlaceId`/`GooglePlace`, decisão 5) foram **substituídas** pela ADR 0039, que retira a foto do Google. Valem o upload, o `CoverImageUrlBuilder` e os contratos de imagem.

## Contexto

A spec `0015-match-image-upload` dá à partida duas fontes reais de capa — upload próprio (Supabase Storage) e foto do local via Google Places — além do fallback da marca. `DATA.md` previa uma entidade `MatchImage` (`Match 1─N MatchImage`), mas a spec proíbe galeria (uma capa por partida), e o módulo `Matches` só referencia `/Shared`: o `ARCHITECTURE.md` (ADR 0003) proíbe `ProjectReference` entre módulos.

## Decisão

1. **A capa são três colunas em `Matches`**, não uma entidade: `CoverImageSource` (`None`/`Upload`/`GooglePlace`, texto), `CoverImageKey` (objeto no bucket, só `Upload`) e `CoverPlaceId` (só `GooglePlace`). `MatchImage` sai de `DATA.md`/`ARCHITECTURE.md`. A capa pertence à `Match` (vale para a série inteira); a edição de ocorrência/série nunca a altera.
2. **Contratos em `/Shared/Contracts/Media`:** `IImageStorage` (`PutAsync`/`DeleteAsync`, falha = `ImageStorageUnavailableException`) e `IImageSanitizer`. O módulo `Media` implementa (Supabase Storage em produção, `FakeImageStorage` em Development/testes); o host registra e decide a base pública das URLs (`CoverImageUrlOptions`). `Matches` só enxerga os contratos.
3. **Imagens são regravadas, nunca guardadas como vieram.** Valida-se a assinatura dos bytes (JPEG/PNG/WebP estático; SVG, GIF e WebP animado recusados), os limites são conferidos no cabeçalho antes de decodificar (lado ≤ 8000 px, ≤ 16 megapixels, ≤ 5 MB), e a saída é **JPEG** (qualidade 85, lado maior ≤ 1600 px, fundo branco sob transparência) com a orientação EXIF já aplicada aos pixels. Regravar remove todo o EXIF, inclusive GPS (LGPD). Biblioteca: **SkiaSharp** (licença MIT), com decodificação já reduzida e no máximo 2 imagens processadas ao mesmo tempo (512 MB do Render free).
4. **JPEG e não WebP:** compatível com os previews de link (WhatsApp, LinkedIn) que alimentam o `og:image`.
5. **Foto do Google Places: só referência.** Guarda-se o `place_id` (permitido indefinidamente pelos termos); a foto e a atribuição do autor são obtidas a cada abertura dos **detalhes**, sem copiar para o storage e sem cache de servidor. Cards, listagem, preview e `og:image` usam o fallback (a atribuição é por foto e a URL da foto expira).
6. **`coverImageUrl` sai de um único ponto** (`CoverImageUrlBuilder`): `Upload` vira a URL pública do objeto; `None` e `GooglePlace` voltam o fallback.
7. **Fail-closed:** fora de Development, `SUPABASE_URL` (https), `SUPABASE_STORAGE_KEY` e `SUPABASE_STORAGE_BUCKET` ausentes ou inválidos impedem o host de subir.

## Alternativas consideradas

| Alternativa | Por que não |
|---|---|
| Entidade `MatchImage` (1─N) | A spec proíbe galeria; uma tabela só para uma capa traria junção em toda listagem |
| `ImageSharp` | Licença comercial paga acima de um faturamento; SkiaSharp é MIT |
| Saída em WebP | Alguns apps não mostram WebP no preview de link |
| Copiar a foto do Google para o Supabase | Viola a restrição de armazenamento/cache dos termos do Google Maps Platform |
| `Matches` referenciar `Media` | Quebra a regra de dependência entre módulos (ADR 0003) |

## Consequências

- **Positivas:** nenhuma foto de terceiro persistida; EXIF/GPS nunca chega ao storage; contrato de resposta aditivo; `Matches` e `Media` seguem isolados.
- **Negativas / custos:** dependência nativa (SkiaSharp) no deploy; a foto do Google custa por abertura de detalhes e exige teto de gasto no Google Cloud; objetos órfãos no storage são possíveis (limpeza best-effort, falha só logada).
- **Reversão:** a migration só adiciona colunas com default; reverter o código devolve o fallback em todas as respostas.
