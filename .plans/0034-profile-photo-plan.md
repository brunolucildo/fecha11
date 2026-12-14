# Plano — Foto de perfil

- **Status:** pronto para implementar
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

- `UserProfile.PhotoUrl` (já existe): URL pública do objeto; a chave `users/{userId:N}/{guid:N}.jpg` é derivada dela para apagar. Sem coluna nova.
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

| #   | Fatia                                                                                | Requisitos             | Testes                                                                                                                                                                                                                                          | Status   |
| --- | ------------------------------------------------------------------------------------ | ---------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------- |
| 1   | ADR + recorte/redimensionamento 512×512 em Media                                     | R3                     | Unidade: 1600×900 → 512×512 quadrado; EXIF/GPS ausente nos bytes; animado/corrompido recusados                                                                                                                                                  | pendente |
| 2   | Upload e remoção da foto (endpoints, storage, limpeza, rate limit)                   | R1, R2, R4, R5, R7, R8 | Integração com storage falso: upload válido; assinatura falsa, 6 MB, vazio; `503` mantém a foto anterior; troca apaga o objeto antigo; DELETE idempotente; `429`; usuário não verificado `403` sem ler o corpo; operação interna apaga o objeto | pendente |
| 3   | `photoUrl` real em `GET /me/profile` e contrato `IUserPhotoLookup`                   | R6, R11                | Integração: perfil com e sem foto; JSON anônimo sem `photoUrl`                                                                                                                                                                                  | pendente |
| 4   | Foto nos pedidos de vaga e nas conversas                                             | R10                    | Integração: organizador vê `photoUrl` do solicitante; outro usuário não; conversa mostra a foto do outro lado                                                                                                                                   | pendente |
| 5   | `confirmedParticipants` na escalação do detalhe                                      | R10, R11               | Integração: logado verificado recebe `photoUrl`/`null` sem nome nem id; anônimo e listagem sem a chave                                                                                                                                          | pendente |
| 6   | Front: seção de foto no `/perfil` (enviar, trocar, remover, estados, acessibilidade) | R9                     | Vitest do componente (arquivo inválido, enviando, erro, sucesso, foco/nome acessível); E2E Playwright: adicionar, trocar e remover a foto                                                                                                       | pendente |
| 7   | Front: avatar com foto nos pedidos, conversas e escalação; docs                      | R10                    | Vitest do avatar (foto e fallback); E2E Playwright: o confirmado aparece com foto na escalação do detalhe                                                                                                                                       | pendente |

## Arquivos previstos

- `.adrs/00NN-foto-de-perfil-exposicao-e-storage.md`.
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
- Como reverter: não há migration. Desfazer o código deixa `PhotoUrl` gravado sem uso; apagar os objetos de `users/` no bucket e zerar `PhotoUrl` se necessário (só com confirmação de Bruno).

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
