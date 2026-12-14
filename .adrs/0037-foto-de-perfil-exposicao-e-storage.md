# 0037 — Foto de perfil: exposição, chave de storage e contratos

- **Status:** aceito
- **Data:** 2026-12-13

## Contexto

A spec 0034 permite ao usuário ter uma foto de perfil. Foto de rosto é dado pessoal (LGPD) e, por decisão de produto, aparece na escalação do detalhe da partida para qualquer usuário logado com e-mail verificado, nos pedidos de vaga (para o organizador) e nas conversas diretas. O bucket de imagens do Supabase é público (ADR 0023) e o campo `UserProfile.PhotoUrl` existe desde a spec 0002, sempre `null`.

## Decisão

- **Chave do objeto:** `avatars/{guid:N}.jpg`, GUID aleatório novo a cada envio, **sem o id do usuário** (nem o nome) no caminho ou na URL.
- **Coluna:** a migration renomeia `UserProfile.PhotoUrl` para `PhotoKey`; o banco guarda a **chave**, não a URL. A URL é montada na leitura por um único `UserPhotoUrlBuilder` (opções do host, como a capa; em Development, a rota de imagens de dev).
- **Bucket público** com cache `max-age=3600` apenas para fotos de perfil (parâmetro opcional de `cache-control` em `IImageStorage.PutAsync`; a capa mantém 1 ano).
- **Recorte e tamanho:** `IImageSanitizer.SanitizeSquareAsync(content, 512, ct)` recorta o quadrado central e entrega 512×512 JPEG (qualidade 85, sem EXIF); imagens menores são ampliadas (decisão de Bruno). Limite de 5 MB centralizado em `ImageLimits.MaxBytes`.
- **Troca concorrente:** compare-and-set (`UPDATE ... WHERE PhotoKey = esperado`); conflito apaga o objeto novo e responde `409 photo-conflict`. Falha do banco apaga o objeto novo; o objeto antigo é apagado em melhor esforço. Logs sem a chave do objeto.
- **Leitura por outros módulos:** `IUserPhotoLookup.GetPhotoUrlsAsync(IReadOnlyCollection<Guid>, ct)` em lote (`Shared/Contracts/Users`).
- **Escalação:** `confirmedParticipants[{ photoUrl, isMe }]` só para logado verificado, apenas quem tem foto ou é o próprio usuário, máximo 10, ordem estável sem significado; **sem id nem nome**. Anônimo e listagem não recebem a chave.
- **Mensagens diretas:** a foto do outro lado não é entregue a quem foi bloqueado por ele (`null`).
- **Fora do escopo:** chat da partida, grupos, notificações e e-mails não mostram foto.
- **Rate limit:** política `ProfilePhotoUploads` (por usuário, IP de reserva).

## Alternativas consideradas

| Alternativa                                 | Prós                                        | Contras                                                                                            | Por que não                                                  |
| ------------------------------------------- | ------------------------------------------- | -------------------------------------------------------------------------------------------------- | ------------------------------------------------------------ |
| URL assinada com expiração                  | Foto não fica acessível por link permanente | Exige gerar URL a cada leitura, quebra cache e a escalação em lote; complexidade no free tier      | A chave é aleatória e a foto é removível; custo não compensa |
| Chave com `userId` (`avatars/{userId}.jpg`) | Sobrescrever é simples, sem objeto órfão    | Revela o id do usuário na URL pública e permite correlacionar a foto ao perfil; cache invalida mal | Vazamento de identificador; objetivo é não expor id          |
| Guardar a URL completa na coluna            | Leitura sem montagem                        | Acopla o dado ao host/bucket; migrar de provedor exige reescrever linhas                           | Chave desacopla do provedor                                  |

## Consequências

- Positivas: foto sem id na URL; trocar de host não toca no banco; cache curto limita o tempo de exposição após remoção.
- Negativas: uma foto removida ou trocada pode continuar visível em cache de navegador/CDN por até 1 h; quem tiver a URL antiga e o objeto ainda existir (falha de limpeza em melhor esforço) continua acessando.
- Impacto: `UserProfile`, migration de renomeação, `UserPhotoUrlBuilder`, `IImageStorage`, `IImageSanitizer`, Reservations, Messages, `GetMatchDetailsUseCase`, `SECURITY.md`, `DATA.md`, `API.md`, `INTEGRATIONS.md`, `INFRASTRUCTURE.md`.

## Riscos

- Exclusão de conta ainda não existe: ao implementá-la, é preciso apagar o objeto de `avatars/` (dívida registrada).
- Foto removida continua em cache até 1 h (aceito).
- Conteúdo impróprio: denúncia/moderação ficam como pendência futura.
- Aceite: esta ADR só passa a `aceito` com a decisão explícita de Bruno.
