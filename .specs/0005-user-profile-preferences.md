# 0005 — User profile & preferences

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída — mesclada na `main` (PR #13)
- **Slug:** user-profile-preferences
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p0-core-mvp-breakdown.md`; `.specs/0002-user-registration-email-verification.md`; `.docs/DATA.md`, `.docs/SECURITY.md`, `.docs/BUSINESS.md`

## 1. Escopo

### Dentro do escopo

- Completar/editar `UserProfile`: foto, data de nascimento, telefone/WhatsApp, endereço residencial, cidade/estado/CEP (nome completo e e-mail já existem desde a spec 0002).
- Criar/editar `UserPreference`: categorias esportivas preferidas, níveis de competição preferidos, faixa etária preferida, distância máxima, dias da semana disponíveis, faixas de horário preferidas.
- Tela de "Perfil" (nav principal, `DESIGN.md`).
- Regra de privacidade: endereço, data de nascimento completa e telefone nunca expostos publicamente por padrão (`SECURITY.md`).

### Fora do escopo

- Exclusão de conta / anonimização de dados — P1/P2, regra já decidida em `SECURITY.md` mas sem UI ainda.
- Upload de foto para storage real — usar um placeholder/avatar padrão se não implementado; se implementado nesta spec, usa o Supabase Storage já decidido em `INTEGRATIONS.md` (decisão de implementação, não de escopo).

## 2. Contexto

Após se cadastrar e verificar o e-mail (specs 0002/0003), o segundo passo da jornada de sucesso do MVP é "completar perfil e preferências esportivas" (`BUSINESS.md`, Definição de sucesso #2). As preferências também alimentam filtros de descoberta (spec 0008) no futuro, mas esta spec só cobre o CRUD do próprio perfil, não o uso dele em outras telas.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Usuário autenticado |
| Decisão ou ação que muda | Perfil completo permite ao organizador ser identificável ("Organizado por Rafa M.", ver tela de referência) e às preferências guiarem futuros filtros |
| Resultado esperado | Usuário consegue ver e editar seu próprio perfil e preferências |
| Métrica de sucesso | % de usuários que completam o perfil após o cadastro |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Ver o próprio perfil | Must | Given um usuário autenticado, When abrir "Perfil", Then vê os próprios dados (nome, e-mail, foto, data de nascimento, telefone, endereço) |
| R2 | Editar dados de perfil | Must | Given um usuário autenticado, When editar e salvar um campo válido, Then o valor é persistido e refletido na tela |
| R3 | Validação de campos | Must | Given um valor inválido (ex.: CEP mal formatado, data de nascimento no futuro), When salvar, Then o sistema recusa com mensagem específica |
| R4 | Ver e editar preferências esportivas | Must | Given um usuário autenticado, When editar categorias/níveis/faixa etária/distância/dias/horários preferidos, Then os valores são salvos |
| R5 | Dados sensíveis nunca públicos por padrão | Must | Given o perfil de outro usuário visível em qualquer tela futura, Then endereço completo, data de nascimento completa e telefone não aparecem (só nome e, quando aplicável, nome de exibição) |
| R6 | Nome de exibição derivado do nome completo | Must | Given o nome completo "Rafael Mendes", When exibido publicamente (ex.: como organizador), Then aparece de forma abreviada (ex.: "Rafael M."), nunca o nome completo de outro usuário. Promovido de Should para Must no refinamento: `0006-match-creation`/`0009-match-details` dependem deste campo para mostrar "Organizado por" |

## 5. Fluxos e estados

- **Caminho feliz:** usuário abre "Perfil" → vê dados atuais → edita um campo → salva → vê confirmação.
- **Vazio:** perfil recém-criado (spec 0002) mostra só nome/e-mail preenchidos; os demais campos aparecem vazios, convidando a completar.
- **Carregando:** tela mostra estado de carregamento ao buscar/salvar.
- **Erro:** validação de campo falha com mensagem específica; falha de rede ao salvar mostra erro e não perde o que o usuário digitou.
- **Sucesso parcial:** não se aplica — cada salvamento é de um formulário fechado (perfil ou preferências), não parcial.
- **Cancelamento/retry:** usuário pode descartar a edição e voltar aos valores salvos.

## 6. Acceptance Criteria

- [ ] Given um usuário autenticado, When abrir o perfil, Then vê seus próprios dados reais (não mockados).
- [ ] Given um campo editado com valor válido, When salvar, Then o valor persiste após recarregar a página.
- [ ] Given um campo com valor inválido, When salvar, Then é recusado com mensagem clara.
- [ ] Given preferências esportivas definidas, When salvar, Then persistem e aparecem ao reabrir a tela.
- [ ] Given o perfil de um usuário, Then nenhum dado sensível (endereço completo, data de nascimento completa, telefone) é exposto a outro usuário por nenhuma API pública.

## 7. O que fazer

1. Expandir `UserProfile` (migration adicionando foto, data de nascimento, telefone, endereço, cidade/estado/CEP — o campo `FullName` já existe desde a spec 0002).
2. Criar `UserPreference` (categorias, níveis, faixa etária, distância máxima, dias, horários).
3. Endpoints `GET/PUT /api/v1/me/profile` e `GET/PUT /api/v1/me/preferences`.
4. Tela de Perfil no front, com as duas seções (dados pessoais e preferências).
5. Garantir que nenhum endpoint público (ex.: detalhes de partida mostrando o organizador) devolva os campos sensíveis de outro usuário — só o nome de exibição.

## 8. O que não fazer

- Não expor endereço completo, data de nascimento completa ou telefone de um usuário para outro, em nenhum endpoint.
- Não implementar exclusão de conta nesta spec.
- Não logar dados pessoais (`SECURITY.md`).

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | `UserProfile` básico (`FullName`) já existe desde a spec 0002 | Esta spec faz uma migration de expansão, não de criação |
| Risco | Vazamento acidental de campo sensível em um DTO de resposta genérico | Revisar explicitamente todo DTO que serializa `UserProfile` antes de expor em qualquer endpoint, incluindo os de specs futuras |
| Dependência futura | A exclusão de conta (P1/P2) vai anonimizar estes mesmos campos (`SECURITY.md`) | Modelar os campos de `UserProfile` como anuláveis (nullable), para que a futura rotina de anonimização só precise zerá-los, sem exigir migration de schema nova |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** testes de integração cobrindo CRUD de perfil e preferências, incluindo validações e o teste específico de "endpoint público nunca retorna campo sensível de outro usuário".
- **Evidência esperada:** suíte de testes passando; tela de Perfil funcionando de ponta a ponta no front real.
- **Comportamento observável:** dado editado persiste entre sessões.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Upload de foto real (Supabase Storage) nesta spec, ou placeholder por enquanto (premissa: placeholder, upload fica para quando a spec de upload de imagens do P1 existir) | Médio — define se o Supabase Storage é integrado já aqui ou só depois | Não | Bruno |
| Formato de nome de exibição abreviado (ex.: "Rafael M." vs. "Rafael") | Baixo | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Quinta spec do épico `p0-core-mvp` |
| 2026-12-05 | R6 promovido de Should para Must; adicionada nota sobre campos anuláveis para a futura anonimização (LGPD) | Specs seguintes (0006, 0009) dependem do nome de exibição existir de verdade; retenção/exclusão de `SECURITY.md` não estava refletida aqui |
