# 0034 — Foto de perfil

> Spec executável. **Dado pessoal (imagem de rosto)** e upload de arquivo de usuário: segue `SECURITY.md` (upload é entrada hostil, EXIF nunca chega ao storage) e as decisões de LGPD. Há **decisão de privacidade bloqueante** na seção 11.

- **Status:** pronta para planejar
- **Slug:** profile-photo
- **Data:** 2026-12-13
- **Atualizado em:** 2026-12-13
- **Owner:** Bruno Silva
- **Relacionados:** `.specs/0005-user-profile-preferences.md`, `.specs/0015-match-image-upload.md` e `.adrs/0023-capa-da-partida-colunas-e-contratos-de-imagem.md` (upload, regravação JPEG, Supabase Storage), `.docs/SECURITY.md` (seção "Capa da partida"), `.docs/INTEGRATIONS.md` (Supabase Storage), `.docs/DATA.md` (`UserProfile` já prevê "foto"), `.specs/0032-ui-redesign.md` (visual do avatar)

## 1. Escopo

### Dentro do escopo

- O usuário logado envia, troca e remove a **própria foto** em `/perfil`.
- Imagem JPEG, PNG ou WebP (não animada) de até 5 MB; o servidor valida pelos bytes, **recorta quadrado central**, redimensiona (512×512) e regrava como JPEG novo, **sem metadados (EXIF/GPS)**.
- Sem foto, o avatar de iniciais atual (`initialsOf`) continua como fallback em toda a interface.
- Exibir a foto no cabeçalho do `/perfil` e onde o usuário já aparece **para si mesmo**; exibição a terceiros conforme R10 (organizador nos pedidos de vaga, conversas e escalação do detalhe, para logados verificados).
- Excluir a conta apaga o objeto da foto (anonimização, `BUSINESS.md` regra 6).

### Fora do escopo

- Edição avançada da imagem no navegador (corte livre, filtros, zoom): só pré-visualização circular e recorte central no servidor.
- Foto de grupo, de partida (já existe a capa) ou galeria.
- Moderação automática de conteúdo da imagem; denúncia (registrar como risco).
- Foto visível para visitante anônimo.

## 2. Contexto

O perfil guarda nome, data de nascimento, telefone e endereço (spec 0005), e `DATA.md` já lista "foto" em `UserProfile`, mas não existe upload. Em todo o app o usuário aparece como iniciais (perfil, mensagens, grupos). Já existe um pipeline de upload seguro para a capa da partida (spec 0015, ADR 0023: validação por assinatura, regravação, bucket Supabase, chave nova por upload, apagar o objeto antigo) que serve de base. Foto de rosto é dado pessoal: precisa de decisão explícita de quem vê e de como é armazenada.

## 3. Necessidade de negócio

| Item                     | Descrição                                                                                                           |
| ------------------------ | ------------------------------------------------------------------------------------------------------------------- |
| Usuário/papel afetado    | Qualquer usuário logado (perfil próprio); organizadores e participantes (como o outro lado vê, P1)                  |
| Decisão ou ação que muda | O organizador escolhe quem confirmar reconhecendo o rosto; confiança e senso de turma ("chamar a galera")           |
| Resultado esperado       | Usuário envia a foto em até 3 toques e ela aparece nos lugares combinados                                           |
| Métrica de sucesso       | % de perfis com foto; upload concluído em < 10 s com 5 MB (teste manual); zero EXIF nos objetos (teste lê os bytes) |

## 4. Requisitos

| ID  | Requisito                                                                                                                                                                                                                                                                                                                                                                                                                                | Prioridade | Critério de aceite                                                                                                                                                                                                                                                                                |
| --- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| R1  | `PUT /api/v1/me/profile/photo` (multipart, um arquivo) por usuário autenticado e verificado; só altera a **própria** foto (sem id de usuário na rota ou no corpo)                                                                                                                                                                                                                                                                        | Must       | Given token de A When envia a foto Then só o perfil de A muda; tentar informar outro usuário não existe no contrato                                                                                                                                                                               |
| R2  | Validação **pelos bytes** (assinatura JPEG/PNG/WebP), recusa animados, `> 5 MB` e arquivo vazio/corrompido; nome e `Content-Type` do cliente são ignorados. Códigos iguais aos da capa (spec 0015): `400 invalid-image`, `400 unsupported-image-type`, `413 image-too-large`                                                                                                                                                             | Must       | Given `.exe` renomeado `.jpg` Then `400 unsupported-image-type`; Given 6 MB Then `413 image-too-large`; Given WebP animado Then `400 unsupported-image-type`; Given arquivo vazio ou corrompido Then `400 invalid-image`                                                                          |
| R3  | O servidor recorta quadrado central, redimensiona para 512×512 e regrava como JPEG novo, sem EXIF/GPS; o original nunca é salvo. A regravação reaproveita `IImageSanitizer` (Media, `/Shared`); o recorte quadrado e o 512×512 são novos (hoje o sanitizador só limita o lado maior)                                                                                                                                                     | Must       | Given foto com GPS no EXIF When salva Then os bytes do objeto armazenado não contêm EXIF/GPS (teste lê os bytes); Given foto 1600×900 Then o objeto salvo tem 512×512                                                                                                                             |
| R4  | Armazenamento via `IImageStorage` (contrato de `/Shared`, Supabase em produção) com chave nova a cada upload (`users/{userId:N}/{guid:N}.jpg`, nunca sobrescreve); `UserProfile.PhotoUrl` (coluna já existente, hoje sempre `null`) guarda a URL pública e a chave do objeto é derivada dela para apagar. Ao concluir, o objeto anterior é apagado; falha do storage devolve `503 image-storage-unavailable` e **não muda** a foto atual | Must       | Given storage indisponível When envia Then `503` e `GET /me/profile` mantém a foto anterior; Given troca de foto Then o objeto antigo deixa de existir                                                                                                                                            |
| R5  | `DELETE /api/v1/me/profile/photo` remove a foto (campo vazio e objeto apagado); idempotente                                                                                                                                                                                                                                                                                                                                              | Must       | Given sem foto When DELETE Then `204` sem erro                                                                                                                                                                                                                                                    |
| R6  | `GET /api/v1/me/profile` passa a devolver o `photoUrl` real (o campo já existe no contrato, hoje sempre `null`); a URL aponta para o bucket com chave não adivinhável                                                                                                                                                                                                                                                                    | Must       | Given foto enviada Then `photoUrl` é uma URL `https` do bucket; sem foto `null`                                                                                                                                                                                                                   |
| R7  | Limite de requisições por usuário no upload (política própria, configurável) e corpo lido só depois das checagens de autorização                                                                                                                                                                                                                                                                                                         | Must       | Given N+1 uploads/min Then `429`; Given usuário não verificado Then `403` sem ler o corpo                                                                                                                                                                                                         |
| R8  | O módulo Users expõe a operação de apagar a foto (a mesma usada por R5) para o fluxo de exclusão de conta. **Hoje não existe fluxo de exclusão de conta no código**; quando existir, deve chamar essa operação (regra 6 de `BUSINESS.md`: anonimizar)                                                                                                                                                                                    | Must       | Given a operação de remoção chamada por um teste de integração Then o objeto some do bucket e `PhotoUrl` fica `null`; o critério "conta excluída apaga a foto" vale na spec que criar a exclusão de conta                                                                                         |
| R9  | Front: no `/perfil`, avatar grande com botão "Trocar foto" / "Adicionar foto" (≥ 44 px), seletor de arquivo (`accept` JPEG/PNG/WebP), pré-visualização circular, "Remover foto", estados enviando/erro/sucesso e foco/teclado corretos; fallback de iniciais                                                                                                                                                                             | Must       | Given arquivo válido When escolhe Then o avatar mostra a foto após o `200`; Given arquivo inválido Then mensagem clara no lugar, sem perder a foto atual (E2E Playwright)                                                                                                                         |
| R10 | Exibição a terceiros (decisão de Bruno, 2026-12-13, P1): o próprio usuário, o organizador no painel de pedidos de vaga, o outro lado de uma conversa **e todos os usuários logados e verificados na escalação do detalhe da partida** (confirmados). Nunca para anônimo, na listagem pública, no mapa nem em e-mails. Cada resposta que ganhar `photoUrl` o devolve só para esses papéis                                                 | Must       | Given usuário logado e verificado que não é o dono When abre o detalhe de uma partida com confirmados Then cada confirmado traz `photoUrl` (ou `null`) e a escalação mostra a foto; Given anônimo Then nenhuma resposta traz `photoUrl`; Given a listagem `GET /matches` Then não traz `photoUrl` |
| R11 | A foto nunca aparece em log, URL de página, resposta anônima ou e-mail                                                                                                                                                                                                                                                                                                                                                                   | Must       | Teste de contrato: JSON anônimo sem `photoUrl`; logs sem URL da foto                                                                                                                                                                                                                              |

## 5. Fluxos e estados

- **Caminho feliz:** `/perfil` → "Adicionar foto" → escolhe a imagem → "Enviando…" → avatar atualizado e aviso "Foto atualizada."
- **Vazio:** sem foto, avatar de iniciais e botão "Adicionar foto".
- **Carregando:** botão desabilitado e "Enviando…"; o avatar atual permanece até o sucesso.
- **Erro:** tipo/tamanho inválido ("Use JPEG, PNG ou WebP, até 5 MB."), `429` ("Muitas tentativas…"), `503` ("Não foi possível salvar agora. Tente de novo."), rede; nenhuma mensagem expõe chave do objeto.
- **Sucesso parcial:** não se aplica; o storage ou grava tudo ou mantém a foto anterior.
- **Cancelamento/retry:** fechar o seletor não faz nada; "Tentar de novo" repete o envio.

## 6. Acceptance Criteria

- [ ] Given usuário logado When envia JPEG válido Then `photoUrl` passa a existir e o avatar do `/perfil` mostra a imagem.
- [ ] Given arquivo com assinatura inválida, > 5 MB ou animado Then recusado sem gravar nada.
- [ ] Given foto com EXIF/GPS Then o objeto salvo não tem metadados (teste lê os bytes).
- [ ] Given storage indisponível Then `503` e a foto anterior permanece.
- [ ] Given "Remover foto" Then `photoUrl` vira `null` e o objeto é apagado.
- [ ] Given a operação interna de remoção da foto (usada por R5 e pela futura exclusão de conta) Then o objeto é apagado e `PhotoUrl` fica `null`.
- [ ] Given visitante anônimo Then nenhuma resposta traz `photoUrl`.
- [ ] Given teclado e leitor de tela Then o botão de foto tem nome acessível, foco visível e anuncia sucesso/erro (`role="status"`/`alert`).

## 7. O que fazer

1. Decidir P1 e P2 (seção 11); ADR curta se a resposta mudar o bucket (público × URL assinada); plano em `.plans/`.
2. Back: coluna `PhotoUrl` (e chave do objeto) em `UserProfile`, `IUserPhotoStorage` reaproveitando o storage e o pipeline da capa (assinatura, regravação, recorte), endpoints PUT/DELETE, `photoUrl` no `GET /me/profile`, rate limit, limpeza na exclusão de conta, `API.md`/`SECURITY.md`/`DATA.md`.
3. Testes de back (assinatura, tamanho, EXIF, `503` sem alterar, IDOR inexistente, exclusão) contra Postgres real e storage falso.
4. Front: componente de avatar com foto + fallback (`SlotDot`/`initialsOf`), seção de foto no `/perfil`, estados; Vitest e E2E Playwright.

## 8. O que não fazer

- Não salvar o original nem manter EXIF/GPS; não confiar em nome ou `Content-Type` do cliente.
- Não aceitar identificador de outro usuário (sem IDOR).
- Não expor a foto a anônimos nem na listagem pública, no mapa ou nos e-mails.
- Não logar a URL da foto nem o nome do arquivo enviado.
- Não bloquear o perfil inteiro se o storage cair: só a foto falha.

## 9. Riscos e dependências

| Tipo        | Descrição                                                                              | Mitigação                                                                                                                             |
| ----------- | -------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------- |
| Dependência | Supabase Storage provisionado (variáveis `SUPABASE_*`), já usado pela capa             | Mesmo bucket ou bucket próprio (decisão P2)                                                                                           |
| Dependência | Fluxo de exclusão de conta ainda não existe (R8)                                       | R8 entrega só a operação; o aceite de exclusão fica com a spec que criar o fluxo                                                      |
| Dependência | Users não pode referenciar Media diretamente (ADR 0003)                                | Usar os contratos `IImageSanitizer` e `IImageStorage` de `/Shared`                                                                    |
| Risco       | Foto de rosto em bucket **público** acessível por quem tiver a URL (LGPD)              | Chave não adivinhável; alternativa: URL assinada de curta duração (P2); decisão antes de implementar                                  |
| Risco       | A escalação (R10) expõe o rosto dos confirmados a qualquer usuário logado e verificado | Decisão consciente de Bruno; foto é opcional, o usuário pode removê-la a qualquer momento (R5) e a tela de envio diz onde ela aparece |
| Risco       | Conteúdo impróprio enviado como foto                                                   | Fora do escopo agora; registrar denúncia/moderação como pendência                                                                     |
| Risco       | Limite de armazenamento do free tier                                                   | Redimensionar para 512×512 JPEG (~50–80 KB) e apagar a foto anterior                                                                  |

## 10. Resultado

- **Comando/verificação:** `dotnet test Fecha11.slnx` (upload, EXIF, `503`, exclusão), `npm run test`, E2E Playwright do fluxo adicionar/trocar/remover.
- **Evidência esperada:** objeto no storage sem EXIF; `photoUrl` no `GET /me/profile`; avatar com foto no `/perfil`.
- **Comportamento observável:** o usuário vê o próprio rosto no perfil em até 3 toques e consegue remover.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                                                                                                                                                                                                                                                                                                                                                                                                                                                                 | Impacto                                                                       | Bloqueante? | Quem decide |
| ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------- | ----------- | ----------- |
| **P1 (decidido, Bruno, 2026-12-13):** a foto é visível ao próprio usuário, ao organizador (pedidos de vaga), ao outro lado da conversa e **a todos os logados verificados na escalação do detalhe**; nunca a anônimos nem na listagem pública. Consequência: a escalação passa a expor o rosto dos confirmados, que hoje aparecem sem nome nem foto (a API não os identifica); exige uma projeção nova de participantes confirmados (foto, sem nome) e é mais exposição do que a proposta inicial | Define quais respostas ganham `photoUrl` e a exposição de dado pessoal (LGPD) | Não         | Bruno       |
| **P2 (decidido, Bruno, 2026-12-13):** bucket **público** com chave não adivinhável (`users/{userId:N}/{guid:N}.jpg`, como a capa da partida), cache longo, sem URL assinada                                                                                                                                                                                                                                                                                                                       | Quem tiver a URL abre a foto; aceito pelo responsável                         | Não         | Bruno       |
| P3 (premissa): recorte quadrado central no servidor, 512×512 JPEG qualidade ~85                                                                                                                                                                                                                                                                                                                                                                                                                   | Evita editor de corte no front                                                | Não         | Bruno       |
| P4 (premissa): sem moderação automática nesta spec; denúncia fica como melhoria futura                                                                                                                                                                                                                                                                                                                                                                                                            | Risco de conteúdo impróprio aceito no MVP                                     | Não         | Bruno       |
| P5 (premissa): a foto some ao excluir a conta, sem retenção                                                                                                                                                                                                                                                                                                                                                                                                                                       | Alinha com a regra 6 de `BUSINESS.md` (anonimização)                          | Não         | Bruno       |

## 12. Refinamento

| Data       | O que mudou                                                                                                                                                                                 | Motivo                                                                                                          |
| ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------- |
| 2026-12-13 | Criação do rascunho                                                                                                                                                                         | Pedido de Bruno: o usuário precisa poder cadastrar uma foto no perfil                                           |
| 2026-12-13 | Escopo e critérios aprovados; aviso de exposição da foto na tela de envio ("Sua foto aparece para quem vê a escalação")                                                                     | Resposta do quiz                                                                                                |
| 2026-12-13 | P1 e P2 decididos por Bruno; R10 passa a Must e inclui a escalação; risco de exposição na escalação registrado; sem perguntas bloqueantes                                                   | Resposta do quiz de perguntas abertas                                                                           |
| 2026-12-13 | R2 (códigos de erro iguais aos da capa), R3 (sanitizador não recorta), R4/R6 (`PhotoUrl` já existe), R8 (não há exclusão de conta) e dependências corrigidos; critério de exclusão ajustado | Refinamento contra o código: o rascunho usava `415`, supunha recorte pronto e uma exclusão de conta inexistente |
