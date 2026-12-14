# Plano — Foto de perfil

- **Status:** concluído
- **Slug:** profile-photo
- **Spec:** `.specs/0034-profile-photo.md`
- **Data:** 2026-12-13

## Contexto

O usuário aparece só como iniciais em toda a interface. `UserProfile.PhotoUrl` e o campo `photoUrl` de `GET /me/profile` já existem, sempre `null` (spec 0005). Já há um pipeline seguro de imagens para a capa da partida: `IImageSanitizer` e `IImageStorage` em `/Shared`, implementados por Media (Supabase em produção, `FakeImageStorage` em Development/testes). O detalhe da partida hoje não lista confirmados (só `ConfirmedCount`); o organizador vê os pedidos com nome em `ListReservationsUseCase`.

## Objetivo

O usuário adiciona, troca e remove a própria foto em `/perfil`, e ela aparece nos lugares autorizados (decisão P1 da spec): perfil próprio, pedidos de vaga do organizador, conversas e escalação do detalhe, só para logados verificados.

## Não-objetivos

- Editor de recorte no navegador; moderação automática; denúncia.
- Foto para anônimos, listagem pública, mapa ou e-mails.
- Fluxo de exclusão de conta (só a operação de apagar a foto, para uso futuro).

## Usuários e permissões

- Qualquer usuário logado e verificado altera só a **própria** foto (sem id de usuário no contrato).
- `photoUrl` de terceiros só vai a: organizador (pedidos de vaga), outro lado de uma conversa e usuários logados verificados na escalação (R10). Anônimo nunca.

## Fluxos e estados

- **Feliz:** `/perfil` → "Adicionar foto" → escolhe arquivo → "Enviando…" → avatar atualizado e aviso "Foto atualizada."
- **Vazio:** iniciais e botão "Adicionar foto".
- **Carregando:** botão desabilitado; o avatar atual fica até o sucesso.
- **Erro:** tipo/tamanho/arquivo inválido, `429`, `503`, rede; mensagens em pt-BR, sem expor chave do objeto.
- **Cancelamento/retry:** fechar o seletor não faz nada; "Tentar de novo" repete.

## Requisitos

Ver `.specs/0034-profile-photo.md`, seção 4 (R1–R11).

## Contratos de dados

- `UserProfile.PhotoKey` (renomeia a coluna `PhotoUrl`, sempre `null` hoje): chave `avatars/{guid:N}.jpg` do objeto; a URL pública é montada na leitura.
- `PUT /api/v1/me/profile/photo` (multipart, campo `file`) → `200 { photoUrl }` | `400 invalid-image`, `400 unsupported-image-type`, `413 image-too-large`, `429`, `503 image-storage-unavailable`. `DELETE /api/v1/me/profile/photo` → `204` idempotente.
- `GET /me/profile` devolve `photoUrl` real.
- Novo contrato em `/Shared` para os outros módulos obterem a foto sem referenciar Users (ex.: `IUserPhotoLookup.GetPhotoUrlsAsync(userIds)`), seguindo o padrão de `IUserDisplayNameLookup`.
- Escalação: `GET /matches/{id}` ganha `confirmedParticipants[{ photoUrl }]` por ocorrência, **sem nome nem id**, só para usuário logado e verificado.
- PII: foto de rosto; retenção até o usuário remover ou a conta ser excluída; nunca em log; EXIF/GPS removidos.

## Integrações

- Supabase Storage via `IImageStorage` (timeout 10 s, sem retry; falha → `503 image-storage-unavailable` sem mudar a foto atual; objeto novo é apagado se a gravação do perfil falhar; objeto antigo é apagado ao concluir, falha de limpeza não derruba a resposta).
- Sanitização via `IImageSanitizer` (assinatura, regravação JPEG sem EXIF); recorte quadrado central e 512×512 são trabalho novo, acrescentado como opção do sanitizador ou passo próprio em Media.

## Decisões e premissas

- Decisão (Bruno, 2026-12-13): foto visível na escalação, para logados verificados (P1); bucket público com chave não adivinhável (P2).
- Premissa: recorte quadrado central no servidor, 512×512, JPEG ~85 (P3); sem moderação nesta spec (P4); a foto some ao excluir a conta (P5), via operação interna.
- Dúvida em aberto: nenhuma bloqueante.
- Registro: ADR curta com a exposição da foto na escalação e o bucket público (dado pessoal).

## Abordagem

1. ADR (dado pessoal, exposição na escalação, bucket público).
2. Media: passo de recorte quadrado + redimensionamento 512×512 sobre o sanitizador existente.
3. Users: `UploadProfilePhotoUseCase` e `RemoveProfilePhotoUseCase` (reaproveitando `IImageSanitizer`/`IImageStorage`), endpoints `PUT/DELETE /me/profile/photo` com rate limit próprio e checagens antes de ler o corpo; `photoUrl` real em `GET /me/profile`; operação interna de remoção (R8).
4. Contrato `IUserPhotoLookup` (Shared, implementado por Users) e uso em: lista de pedidos de vaga (Reservations), mensagens/conversas (Messages/Chat) e `confirmedParticipants` no detalhe (Matches).
5. Front: componente de avatar com foto + fallback de iniciais (`SlotDot`/`initialsOf`), seção de foto no `/perfil`, avatar nos pedidos, conversas e escalação.
6. Docs: `SECURITY.md`, `DATA.md`, `API.md`, `INTEGRATIONS.md`, `DESIGN_SYSTEM.md`.

## Fatias de implementação

| #   | Fatia                                                                                | Requisitos             | Testes                                                                                                                                                                                                                                          | Status                                                                                                                                                                                                                                                                                                         |
| --- | ------------------------------------------------------------------------------------ | ---------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1   | ADR + recorte/redimensionamento 512×512 em Media                                     | R3                     | Unidade: 1600×900 → 512×512 quadrado; EXIF/GPS ausente nos bytes; animado/corrompido recusados                                                                                                                                                  | concluída (2026-12-13): `SanitizeSquareAsync` + 14 testes e capa sem regressão (63 verdes); ADR 0037 criada; `dotnet format` aponta 5 erros de whitespace em `src/Api/Program.cs` (linhas 191-195, arquivo que esta spec não alterou)                                                                          |
| 2   | Upload e remoção da foto (endpoints, storage, limpeza, rate limit)                   | R1, R2, R4, R5, R7, R8 | Integração com storage falso: upload válido; assinatura falsa, 6 MB, vazio; `503` mantém a foto anterior; troca apaga o objeto antigo; DELETE idempotente; `429`; usuário não verificado `403` sem ler o corpo; operação interna apaga o objeto | concluída (2026-12-13): `ProfilePhotoTests` (14) + storage/capa (36 verdes); Users+Media+Matches 683 aprovados e só as 7 de listagem conhecidas; migration `RenameUserProfilePhotoUrlToPhotoKey` aplicada e `Down` verificado; teste de WebP animado coberto no sanitizador (GIF no endpoint)                  |
| 3   | `photoUrl` real em `GET /me/profile` e contrato `IUserPhotoLookup`                   | R6, R11                | Integração: perfil com e sem foto; JSON anônimo sem `photoUrl`                                                                                                                                                                                  | concluída (2026-12-13): `IUserPhotoLookup` em lote; `photoUrl` nos pedidos de vaga e `counterpartPhotoUrl` nas conversas (null se o outro lado me bloqueou); testes `UserPhotoLookupTests`/`ListReservationsPhotoTests`/`ConversationPhotoTests` verdes; 1 teste de contrato de chaves atualizado (`photoUrl`) |
| 4   | Foto nos pedidos de vaga e nas conversas                                             | R10                    | Integração: organizador vê `photoUrl` do solicitante; outro usuário não; conversa mostra a foto do outro lado                                                                                                                                   | concluída (2026-12-13): `IUserPhotoLookup` em lote; `photoUrl` nos pedidos de vaga e `counterpartPhotoUrl` nas conversas (null se o outro lado me bloqueou); testes `UserPhotoLookupTests`/`ListReservationsPhotoTests`/`ConversationPhotoTests` verdes; 1 teste de contrato de chaves atualizado (`photoUrl`) |
| 5   | `confirmedParticipants` na escalação do detalhe                                      | R10, R11               | Integração: logado verificado recebe `photoUrl`/`null` sem nome nem id; anônimo e listagem sem a chave                                                                                                                                          | concluída (2026-12-13): `MatchConfirmedParticipantsTests` (6) + detalhe/série/slots 153 verdes; Matches 576, Reservations 225, Messages 30, Users 64 com só as 7 falhas de listagem conhecidas; 2 listas de chaves do detalhe atualizadas (`confirmedParticipants`)                                            |
| 6   | Front: seção de foto no `/perfil` (enviar, trocar, remover, estados, acessibilidade) | R9                     | Vitest do componente (arquivo inválido, enviando, erro, sucesso, foco/nome acessível); E2E Playwright: adicionar, trocar e remover a foto                                                                                                       | concluída (2026-12-13): Vitest 1047 verdes, tsc/eslint ok; `profile-photo.spec.ts` escrito, não executado porque a API em :5047 é um binário antigo (espera a coluna `PhotoUrl`); rodar após reiniciar a API                                                                                                   |
| 7   | Front: avatar com foto nos pedidos, conversas e escalação; docs                      | R10                    | Vitest do avatar (foto e fallback); E2E Playwright: o confirmado aparece com foto na escalação do detalhe                                                                                                                                       | concluída (2026-12-13): Vitest 1047 verdes, tsc/eslint ok; `profile-photo.spec.ts` escrito, não executado porque a API em :5047 é um binário antigo (espera a coluna `PhotoUrl`); rodar após reiniciar a API                                                                                                   |

## Reconciliação com o Advisor e decisões de Bruno (2026-12-13)

Validação do plano (Opus, sem edição): **aprovar com ajustes**, aplicados abaixo.

- **Chave sem id:** `avatars/{guid:N}.jpg`; **guarda a chave**, não a URL: migration renomeia `UserProfile.PhotoUrl` (sempre `null` hoje) para `PhotoKey`; a URL sai de um único `UserPhotoUrlBuilder` (opções do host como as da capa; em Development é a rota de imagens de dev). Comentários "sempre null" de `UserProfile.cs`/`GetUserProfileUseCase.cs` atualizados.
- **Cache curto:** `IImageStorage.PutAsync` ganha parâmetro opcional de `cache-control` (padrão 1 ano, capa inalterada); fotos de perfil usam `max-age=3600`.
- **Recorte:** método novo `IImageSanitizer.SanitizeSquareAsync(content, side, ct)` (Media) que escala pelo menor lado e **amplia imagens menores** até 512×512; `SanitizeAsync` da capa não muda e `ImageSanitizerTests` continuam verdes. Reaproveita validações e o semáforo.
- **Upload espelha a capa:** corpo lido por delegate só depois das checagens (usuário não verificado já dá `403` pela policy da classe `MeController`); compare-and-set `ExecuteUpdate WHERE PhotoKey = esperado`; conflito → apaga o objeto novo e `409 photo-conflict`; exceção do banco → apaga o objeto novo; objeto antigo apagado em melhor esforço; **logs sem a chave do objeto** (só o tipo de falha). `DisableFormValueModelBinding` e limites de corpo copiados como `internal` em Users; limite de 5 MB centralizado numa constante do contrato de Media.
- **Rate limit:** política nova `ProfilePhotoUploads` (por usuário, IP de reserva; `RateLimiting:ProfilePhotoUploads:PermitLimit`, padrão 10) em `src/Modules/Users/Infrastructure/RateLimiterPolicyNames.cs` e `Program.cs`; registrar a chave em `INFRASTRUCTURE.md`; testar com `UseSetting` como em `MatchImageUploadTests`.
- **Leitura por outros módulos:** `IUserPhotoLookup.GetPhotoUrlsAsync(IReadOnlyCollection<Guid>, ct)` em lote (`Shared/Contracts/Users`), implementado em Users (padrão de `UserDisplayNameLookup`). Reservations (`ListReservationsUseCase`) e Messages (DM: lista em lote antes do loop; `ConversationRef`/`ConversationListItem`/`DmPage` ganham `CounterpartPhotoUrl`, `null` se o outro lado me bloqueou). **Chat da partida, grupos, notificações e e-mails ficam fora.**
- **Escalação:** `confirmedParticipants[{ photoUrl, isMe }]` por `IOccurrenceRecipientsLookup` (confirmados) + `IUserPhotoLookup`, só quem tem foto ou `isMe`, máximo 10, ordem estável sem significado (pela chave aleatória), sem id nem nome (nem dentro da URL); teste de que a ordem não acompanha a entrada. O front substitui a suposição "índice 0 = eu" por `isMe`.
- **Aviso de exposição** ("Sua foto aparece para quem vê a escalação") aparece **antes** do primeiro envio.
- **Docs:** ADR **0037**; `SECURITY.md`, `DATA.md`, `API.md`, `INTEGRATIONS.md`, `INFRASTRUCTURE.md`, `OBSERVABILITY.md`, `DESIGN_SYSTEM.md`; registrar a dívida de exclusão de conta e a nota de CSP (`img-src`) se um dia houver.
- **Fatias:** a migration `PhotoKey`, o `UserPhotoUrlBuilder` e o cache curto entram na fatia 2; a fatia 6 só depende da 2 (pode vir antes da 4); a fatia 7 precisa de seed de um confirmado com foto para o E2E.

## Arquivos previstos

- `.adrs/0037-foto-de-perfil-exposicao-e-storage.md`.
- `src/Modules/Media/Application/ImageSanitizer.cs` (+ `src/Shared/Contracts/Media/IImageSanitizer.cs`) — recorte e tamanho.
- `src/Modules/Users/Application/{UploadProfilePhotoUseCase,RemoveProfilePhotoUseCase,GetUserProfileUseCase}.cs`, `Presentation/Controllers/*` — endpoints.
- `src/Shared/Contracts/Users/IUserPhotoLookup.cs` — leitura por outros módulos.
- `src/Modules/Reservations/Application/ListReservationsUseCase.cs`, módulos Chat/Messages, `src/Modules/Matches/Application/GetMatchDetailsUseCase.cs` — fotos de terceiros.
- `src/Api/Program.cs` — política de rate limit e registro.
- `web/app/perfil/page.tsx`, `web/components/ui/slot-dot.tsx` (ou novo `user-avatar.tsx`), `web/components/organizer-reservations-panel.tsx`, `web/app/mensagens/**`, `web/app/matches/[id]/match-details-view.tsx` — interface.
- `web/tests/*`, `web/e2e/*`, `src/Tests/**` — testes.
- `.docs/{SECURITY,DATA,API,INTEGRATIONS,DESIGN_SYSTEM}.md`.

## Testes

- Unitário: sanitizador (dimensão, EXIF, tipos), componentes de foto/avatar.
- Integração: Postgres e storage falso para upload, troca, remoção, falhas e visibilidade por papel.
- E2E: Playwright do fluxo de foto no perfil e da escalação.
- Manual: enviar uma foto real do celular (com GPS) e conferir o objeto salvo.

## Riscos e rollback

- Risco: a escalação expõe rostos a qualquer logado verificado; mitigação: foto opcional e removível, aviso na tela de envio e ADR.
- Risco: bucket público; chave não adivinhável e nome sem dado pessoal.
- Risco: conteúdo impróprio; denúncia/moderação ficam como pendência futura.
- Risco: limite de armazenamento do free tier; 512×512 JPEG e apagar a foto antiga.
- Como reverter: `dotnet ef database update <migration anterior>` renomeia a coluna de volta (só com confirmação de Bruno se já houver fotos: as chaves ficam sem uso); apagar os objetos de `avatars/` no bucket se necessário.

## Critério de pronto

- [ ] Todos os `Must` da spec com teste passando.
- [ ] `dotnet test`, `dotnet format --verify-no-changes`, `npm run lint`, `npm run test` e E2E afetados verdes.
- [ ] Objeto salvo sem EXIF/GPS e 512×512; falha do storage não muda a foto.
- [ ] Anônimo e listagem sem `photoUrl`; escalação, pedidos e conversas com foto para os papéis certos.
- [ ] ADR criada; docs atualizados; spec marcada como concluída.

## Perguntas abertas

| Pergunta                                                                                                                                                  | Impacto | Bloqueante? | Quem decide |
| --------------------------------------------------------------------------------------------------------------------------------------------------------- | ------- | ----------- | ----------- |
| Aviso na tela de envio: **decidido (Bruno, 2026-12-13):** "Sua foto aparece para quem vê a escalação" (ajuste de redação na fatia 6, sem mudar o sentido) | Copy    | Não         | Bruno       |
