# 0006 — Match creation (single occurrence)

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída — mesclada na `main` (PR #14)
- **Slug:** match-creation
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p0-core-mvp-breakdown.md`; `.specs/0002-user-registration-email-verification.md`; `.docs/DATA.md`, `.docs/BUSINESS.md`, `.docs/INTEGRATIONS.md`

## 1. Escopo

### Dentro do escopo

- Seed de dados de referência: `SportCategory` (Futsal, Society, Campo) e `CompetitionLevel` (Recreativo, Rachão, Campeonato).
- Criação de uma partida (`Match`) com exatamente uma ocorrência (`MatchOccurrence`): nome, descrição, categoria, nível, faixa etária (min/max), data, hora de início/fim, preço por participante (ou "partida gratuita"), capacidade total, mínimo de jogadores necessário, localização (endereço + lat/long), modo de aprovação (manual/automática), instruções adicionais do organizador.
- Imagem de capa: usa automaticamente a imagem de fallback da marca (upload real é P1).
- Validações de negócio na criação (datas, capacidade, preço).
- Edição e cancelamento da partida pelo próprio organizador.

### Fora do escopo

- Recorrência (múltiplas ocorrências, edição de uma ocorrência vs. a série inteira) — P1 (`ROADMAP.md`).
- Upload de imagem própria ou integração com Google Places para imagem — P1.
- Listagem/descoberta/detalhes de partidas para outros usuários → `0007`, `0008`, `0009`.
- Reserva, aprovação, capacidade em uso real → `0010`/`0011` (backlog Fase 2). Esta spec só grava o modo de aprovação escolhido; não implementa o fluxo de reserva em si.

## 2. Contexto

"Qualquer usuário com e-mail verificado pode criar partidas. Não é necessária uma conta de organizador separada" (`BUSINESS.md`, PRD §3.7). Esta é a primeira spec que cria o domínio central do produto (`Match`/`MatchOccurrence`).

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Usuário autenticado, atuando como organizador |
| Decisão ou ação que muda | Uma partida passa a existir no sistema, disponível para ser descoberta (spec 0007/0008) |
| Resultado esperado | Organizador cria uma partida completa em um fluxo guiado |
| Métrica de sucesso | Número de partidas criadas (hipótese de `BUSINESS.md`) |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Seed de `SportCategory` e `CompetitionLevel` | Must | Given o banco migrado, Then as 3 categorias e os 3 níveis existem |
| R2 | Criar partida com todos os campos obrigatórios | Must | Given dados válidos (nome, categoria, nível, data/hora futuras, capacidade > 0, localização), When criar, Then a partida e sua ocorrência única são gravadas e o organizador é o usuário autenticado |
| R3 | Partida gratuita vs. paga | Must | Given o campo "partida gratuita" marcado, When criar, Then o preço é ignorado/zerado; given não marcado, Then o preço deve ser > 0 |
| R4 | Validação de datas | Must | Given uma data/hora no passado, When criar, Then é recusado |
| R5 | Validação de faixa etária e capacidade | Must | Given idade mínima > idade máxima, ou capacidade mínima > capacidade total, When criar, Then é recusado |
| R6 | Modo de aprovação obrigatório | Must | Given a criação de uma partida, When não escolher um modo, Then o sistema recusa (não há default silencioso) |
| R7 | Imagem de capa padrão | Must | Given uma partida sem imagem própria, Then ela usa a imagem de fallback da marca (`BRAND.md`/PRD §3.12) |
| R8 | Editar partida | Must | Given o próprio organizador e nenhuma reserva confirmada ainda, When editar qualquer campo, Then o valor é atualizado. **Nota de evolução:** a partir de `0010` (quando `MatchReservation` passar a existir), esta regra se estende: havendo reserva confirmada, só descrição e instruções adicionais mudam livremente; capacidade não pode cair abaixo do número de confirmadas; data/hora/localização não mudam (exigiria avisar participantes — notificação é P1). Nesta spec (antes de `0010`), não há reserva confirmada possível ainda, então a restrição não é verificável e não bloqueia esta entrega |
| R9 | Cancelar partida | Must | Given o próprio organizador, When cancelar, Then o status muda para "cancelada" (não é exclusão física) |
| R10 | Apenas o organizador edita/cancela | Must | Given um usuário que não é o organizador, When tentar editar/cancelar, Then é recusado (403) |

## 5. Fluxos e estados

- **Caminho feliz:** organizador abre "Criar Partida" → preenche os campos → confirma → partida criada e visível em "Minhas Partidas" (quando a spec 0012 existir; por ora, validável via API/banco).
- **Vazio:** formulário de criação começa vazio, com os campos obrigatórios sinalizados.
- **Carregando:** formulário mostra carregando ao submeter.
- **Erro:** cada validação (R3–R6) tem mensagem específica.
- **Sucesso parcial:** não se aplica — criação é atômica (partida + ocorrência únicas, numa transação).
- **Cancelamento/retry:** organizador pode descartar o formulário sem salvar.

## 6. Acceptance Criteria

- [ ] Given todos os campos obrigatórios válidos, When criar, Then a partida existe com exatamente uma ocorrência.
- [ ] Given uma data no passado, When criar, Then é recusado.
- [ ] Given capacidade mínima maior que a total, When criar, Then é recusado.
- [ ] Given o organizador, When editar um campo válido, Then o valor é atualizado.
- [ ] Given um usuário que não é o organizador, When tentar editar ou cancelar, Then é recusado.
- [ ] Given uma partida cancelada, Then ela continua existindo no banco (não é excluída), só com status "cancelada".
- [ ] Given uma partida recém-criada sem imagem própria, Then ela usa a imagem de fallback da marca.

## 7. O que fazer

1. Migration: `SportCategory`, `CompetitionLevel` (+ seed), `Match`, `MatchOccurrence`, `MatchLocation`.
2. Endpoint `POST /api/v1/matches` (cria `Match` + sua `MatchOccurrence` única, numa transação).
3. Endpoints `PATCH /api/v1/matches/{id}` e `POST /api/v1/matches/{id}/cancel`, restritos ao organizador.
4. Validações de negócio (datas, capacidade, faixa etária, preço) na camada Application.
5. Tela de criação de partida no front, seguindo os campos de `BUSINESS.md`/PRD §3.6–§3.7 e os componentes de `DESIGN_SYSTEM.md`.

## 8. O que não fazer

- Não implementar recorrência nem múltiplas ocorrências.
- Não implementar upload de imagem própria.
- Não implementar o fluxo de reserva (isso é 0010).
- Não permitir que outro usuário além do organizador edite/cancele a partida.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Precisa de `UserProfile`/nome de exibição (spec 0005) para mostrar "Organizado por X" | Specs são independentes na ordem (0006 não depende de 0005 no mapa), mas o campo "nome de exibição do organizador" pode vir vazio/"Usuário" até 0005 existir — aceitável para esta spec |
| Risco | Modelo de dados de `Match`/`MatchOccurrence` precisa já prever os campos que a recorrência (P1) vai usar, para não exigir migration destrutiva depois | Desenhar `MatchOccurrence` como a entidade "de verdade" (capacidade, participantes, status próprios) desde já, mesmo com `Match` só gerando uma por enquanto — já é a modelagem aprovada em `DATA.md` |
| Risco | R7 (imagem de fallback) é estendida por `0015-match-image-upload` (épico `p1-mvp-completion`), que adiciona upload próprio e seleção via Google Places no mesmo campo | Não é retrabalho surpresa — já registrado como dependência de `0015` |
| Risco | `0029-organizer-subscription-plans` (épico `p2-future`) introduz um limite de partidas simultâneas para organizador sem assinatura — esta spec (0006) não tem esse limite, ele é adicionado depois | Não é retrabalho surpresa — já registrado como dependência de `0029`; o limite só vale para criações feitas depois de `0029` existir |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** testes de integração cobrindo criação válida, cada validação de recusa, edição e cancelamento, e a restrição de que só o organizador pode editar/cancelar.
- **Evidência esperada:** suíte de testes passando; partida criada via UI aparece no banco com todos os campos corretos.
- **Comportamento observável:** tentativa de criar partida com dado inválido é recusada com mensagem clara antes de qualquer chamada ao banco.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Texto de instruções adicionais do organizador: campo livre, limite de caracteres (premissa: até 500 caracteres) | Baixo | Não | Bruno |
| Nome de exibição do organizador antes da spec 0005 existir: usar e-mail/"Usuário" como fallback | Baixo, cosmético | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Sexta spec do épico `p0-core-mvp` |
| 2026-12-05 | Adicionado item de Acceptance Criteria para R7 (imagem de fallback) | Requisito Must sem checklist correspondente nos critérios de aceite |
| 2026-12-05 | R8 ganhou nota de evolução explicando a restrição de edição após reserva confirmada existir (`0010`), evitando contradição entre o título do requisito ("antes de haver reservas") e seu critério de aceite, que não impunha isso | Achado do refinamento de `0010`: a restrição estava só no título, não no Given/When/Then |
| 2026-12-05 | Adicionada nota cruzada de que `0015` (épico `p1-mvp-completion`) estende R7 | Rastreabilidade entre épicos, descoberta ao planejar o P1 |
| 2026-12-05 | Adicionada nota cruzada de que `0029` (épico `p2-future`) introduz limite de partidas simultâneas | Rastreabilidade entre épicos, descoberta ao planejar o P2 |
