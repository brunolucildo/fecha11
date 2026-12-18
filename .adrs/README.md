# ADRs (Architecture Decision Records)

Registro de decisões arquiteturais estruturais: o que foi decidido, as alternativas consideradas e as consequências.

**Padrão de nome:** `NNNN-titulo.md` (numeração sequencial, `kebab-case`), ex.: `0001-banco-postgres-postgis.md`.

Crie um ADR quando a decisão muda estrutura de pastas, adiciona dependência relevante, define contrato entre partes, escolhe tecnologia, altera modelo de dados, autenticação, multi-tenancy ou estratégia de testes/observabilidade. Template completo em `.docs/RULES.md`, seção 5.

## ADRs existentes

| #    | Título                                                                                                                                                        | Status   |
| ---- | ------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------- |
| 0001 | Banco de dados: PostgreSQL com PostGIS                                                                                                                        | aceito   |
| 0002 | Autenticação: ASP.NET Core Identity, só e-mail/senha                                                                                                          | aceito   |
| 0003 | Estilo arquitetural: Monólito Modular, organizado por módulo                                                                                                  | aceito   |
| 0004 | Single-tenant (sem isolamento por organização)                                                                                                                | aceito   |
| 0005 | Hospedagem 100% free tier: Vercel + Render + Supabase                                                                                                         | aceito   |
| 0006 | Padrão de testes: pirâmide pragmática, Playwright no E2E, sem TDD obrigatório                                                                                 | aceito   |
| 0007 | Estrutura física de projetos por módulo (.csproj) e versão do .NET                                                                                            | aceito   |
| 0008 | Identity, DbContext único e integridade entre módulos                                                                                                         | aceito   |
| 0009 | Esquema de sessão: JWT de acesso + refresh token rotativo                                                                                                     | aceito   |
| 0010 | Capacidade (`TotalCapacity`/`MinimumPlayers`) mora em `MatchOccurrence`, não em `Match`                                                                       | aceito   |
| 0011 | Paginação por offset/limit na listagem de partidas                                                                                                            | aceito   |
| 0012 | Detalhes da partida: preview público (Open Graph), destino pós-autenticação e contrato de nome do organizador                                                 | aceito   |
| 0013 | Trava de capacidade: contador `ConfirmedCount` + `CHECK` + `UPDATE` condicional atômico sob lock de linha                                                     | aceito   |
| 0014 | Ciclo de vida da reserva: transições condicionais sob o lock da ocorrência                                                                                    | aceito   |
| 0015 | Minhas Partidas: leitura agregada entre módulos, paginação em memória e classificação das reservas                                                            | aceito   |
| 0016 | Recorrência: série como `Match` com N `MatchOccurrence`, geração atômica na criação e guarda de série                                                         | aceito   |
| 0017 | Edição e cancelamento por ocorrência e por série: lock em lote, campo congelado recusa a série e resultado por campo                                          | aceito   |
| 0018 | Lista de espera como status `Waitlisted` de `MatchReservation`: checagem sob o lock da ocorrência, convite como aprovação com estado esperado e sem migration | aceito   |
| 0019 | Notificações in-app: contrato de publicação transacional, texto renderizado na leitura e lembrete por job recorrente                                          | aceito   |
| 0020 | Notificações por e-mail: outbox na própria `Notification` e job recorrente de envio                                                                           | aceito   |
| 0021 | Mapa no navegador: MapLibre GL JS + supercluster, com tiles do OpenStreetMap sem chave                                                                        | aceito   |
| 0022 | Coordenada aproximada na listagem de partidas (pin do mapa) e `distanceKm` com 1 casa                                                                         | aceito   |
| 0023 | Capa da partida: colunas em `Matches`, contratos de imagem em `/Shared`, imagens regravadas em JPEG (SkiaSharp) e foto do Google só como referência           | aceito   |
| 0024 | Push notifications: Web Push direto (VAPID), outbox na `Notification` e assinaturas por dispositivo                                                           | aceito   |
| 0025 | Avaliações da partida/organizador: módulo Reviews, comentário privado e agregado sem perfil público                                                           | aceito   |
| 0026 | Estatísticas de jogador: derivadas na leitura, sem persistência, visíveis a qualquer usuário verificado                                                       | aceito   |
| 0027 | Emblemas: módulo Achievements, concessão ao abrir o perfil (GET idempotente) e emblema permanente                                                             | aceito   |
| 0028 | Grupos de amigos: módulo Groups, membership com convite, só o criador gerencia e travas por grupo                                                             | aceito   |
| 0029 | Convite de grupo a uma partida: reserva em nome de terceiros, uma transação por membro e filtro "minha turma"                                                 | aceito   |
| 0030 | Chat da ocorrência: módulo Chat, trava por ocorrência, polling por cursor e aviso agregado                                                                    | aceito   |
| 0031 | Mensagens diretas: módulo Messages, início só por contexto compartilhado, trava por conversa, denúncia com evidência e aviso agregado                         | aceito   |
| 0032 | Pagamento manual por reserva: coluna em `MatchReservation`, escrita sob a trava da ocorrência e sem processar dinheiro                                        | aceito   |
| 0033 | Assinatura do organizador: porta de gateway, estado espelhado, webhook seguro e direito por prazo                                                             | aceito   |
| 0034 | Navegação global no layout raiz: lista única de itens, cabeçalho responsivo e barra inferior no celular                                                       | aceito   |
| 0035 | Explorar público sem conta: listagem anônima sem coordenadas, com limite por IP                                                                               | aceito   |
| 0036 | Vagas já preenchidas na ocorrência: coluna separada `ExternalConfirmedCount` e CHECK da soma                                                                  | aceito   |
| 0037 | Foto de perfil: exposição, chave de storage (`avatars/{guid}.jpg`, `PhotoKey`) e contratos                                                                    | aceito   |
| 0038 | Link curto e página pública da partida: código por partida, projeção restrita com bairro/cidade/UF e exceção estreita à regra 1 de `BUSINESS.md`              | aceito   |
| 0039 | Retirada da foto do Google Places da capa da partida (substitui as decisões de Places da ADR 0023)                                                            | aceito   |
| 0040 | Adaptador Stripe da assinatura do organizador: HttpClient direto, Checkout hospedado e versão da API fixa                                                     | proposto |
