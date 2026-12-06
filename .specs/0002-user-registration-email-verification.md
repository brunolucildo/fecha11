# 0002 — User registration & email verification

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída
- **Slug:** user-registration-email-verification
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p0-core-mvp-breakdown.md`; `.specs/0001-project-foundation.md`; ADR 0002; `.docs/SECURITY.md`, `.docs/BUSINESS.md`

## 1. Escopo

### Dentro do escopo

- Cadastro com nome completo, e-mail e senha.
- Envio de e-mail de verificação (via Resend) com link de confirmação.
- Endpoint/tela de confirmação de e-mail.
- Reenvio do e-mail de verificação.
- Bloqueio de acesso às funcionalidades principais enquanto o e-mail não for verificado (regra fixa, `BUSINESS.md`).
- Hash seguro de senha (ASP.NET Core Identity).

### Fora do escopo

- Login/logout/sessão → `0003-login-session-protected-routes`.
- Recuperação/troca de senha → `0004-password-recovery-change`.
- Foto, data de nascimento, telefone, endereço, preferências esportivas → `0005-user-profile-preferences`.
- Login social (Google/Facebook/Apple) — fora do MVP (ADR 0002).

## 2. Contexto

Só usuários com e-mail verificado acessam as funcionalidades principais do Fecha11 (`BUSINESS.md`, regra de produto #1). Esta é a primeira spec de produto: sem ela, nenhum usuário existe no sistema.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Visitante não autenticado, virando Usuário |
| Decisão ou ação que muda | Visitante passa a ter uma conta e pode (após verificar) acessar o produto |
| Resultado esperado | Conta criada, e-mail verificado, pronto para logar (spec 0003) |
| Métrica de sucesso | % de cadastros que completam a verificação de e-mail (hipótese de `BUSINESS.md`) |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Formulário de cadastro com nome completo, e-mail e senha (+ confirmação de senha) | Must | Given dados válidos, When enviar o formulário, Then a conta é criada com status "não verificado" |
| R2 | Validação de e-mail único | Must | Given um e-mail já cadastrado, When tentar cadastrar de novo, Then o sistema recusa e informa que o e-mail já está em uso (comportamento padrão de cadastro; diferente da recuperação de senha, que não confirma existência — ver `0004-password-recovery-change` R2) — a mensagem não revela nenhum outro dado da conta existente (data de criação, se está verificada etc.) |
| R3 | Validação de senha (política mínima do ASP.NET Core Identity) | Must | Given uma senha fraca (ex.: menos de 8 caracteres), When enviar o formulário, Then o sistema recusa e explica o critério |
| R4 | E-mail de verificação enviado via Resend | Must | Given um cadastro bem-sucedido, When o e-mail é processado pelo Hangfire, Then o Resend envia um e-mail com link de verificação válido por tempo limitado |
| R5 | Confirmação de e-mail | Must | Given o link de verificação, When o usuário clica, Then a conta passa a "verificada" e ele é informado disso |
| R6 | Reenvio do e-mail de verificação | Must | Given uma conta não verificada, When o usuário pede reenvio, Then um novo e-mail é enviado (invalidando o link anterior) |
| R7 | Bloqueio de acesso sem verificação | Must | Given uma conta não verificada tentando uma ação protegida, Then o sistema nega e explica que precisa verificar o e-mail primeiro |
| R8 | Senha nunca aparece em log | Must | Given qualquer log do fluxo de cadastro, Then a senha em texto puro nunca é registrada (`SECURITY.md`) |
| R9 | Clicar no link de verificação mais de uma vez | Must | Given um link já usado e uma conta já verificada, When clicar nele de novo, Then o sistema informa que a conta já está verificada (não trata como erro nem reenvia um novo estado) |

## 5. Fluxos e estados

- **Caminho feliz:** visitante preenche nome/e-mail/senha → conta criada (não verificada) → recebe e-mail → clica no link → conta verificada → pronto para logar.
- **Vazio:** não se aplica.
- **Carregando:** formulário mostra estado de carregamento ao submeter; link de verificação mostra carregando enquanto confirma.
- **Erro:** e-mail duplicado, senha fraca, link de verificação expirado/inválido — cada um com mensagem específica (tom de `BRAND.md`: explicar o que houve e o que fazer).
- **Sucesso parcial:** conta criada mas e-mail de verificação falhou ao enviar (ex.: Resend fora do ar) — conta existe, usuário pode pedir reenvio depois.
- **Cancelamento/retry:** reenvio de verificação é o "retry" natural deste fluxo.

## 6. Acceptance Criteria

- [ ] Given dados válidos, When cadastrar, Then a conta existe como "não verificada" e um e-mail é enfileirado.
- [ ] Given o link do e-mail, When clicar, Then a conta vira "verificada".
- [ ] Given uma conta não verificada, When tentar uma ação que exige verificação, Then é bloqueado com mensagem clara.
- [ ] Given um e-mail já em uso, When tentar cadastrar de novo, Then é recusado.
- [ ] Given um link de verificação expirado, When clicar, Then o sistema informa e oferece reenviar.
- [ ] Given um link de verificação já usado, When clicar nele de novo, Then o sistema informa que a conta já está verificada, sem tratar como erro.

## 7. O que fazer

1. Modelar `User` (ASP.NET Core Identity) + o necessário de `UserProfile` só para o campo "nome completo" nesta spec (o resto do `UserProfile` é da spec 0005 — ver nota em Riscos).
2. Endpoint de cadastro (`POST /api/v1/auth/register`).
3. Job Hangfire que dispara o e-mail de verificação via Resend ao cadastrar.
4. Endpoint de confirmação (`POST /api/v1/auth/confirm-email`) e de reenvio (`POST /api/v1/auth/resend-verification`).
5. Middleware/filtro que bloqueia ação protegida para conta não verificada.
6. Telas de cadastro, "verifique seu e-mail" e confirmação, no front.

## 8. O que não fazer

- Não implementar login nesta spec (conta criada não verificada não pode logar ainda de qualquer forma; login é 0003).
- Não pedir foto/data de nascimento/telefone/endereço no cadastro.
- Não logar senha nem token de verificação em texto puro.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Resend precisa estar provisionado (spec 0001 deixa isso como passo manual) | Sem a chave real, usar um fake/stub em ambiente de dev, documentado |
| Dependência | Entidade `UserProfile` será expandida na spec 0005 | Criar `UserProfile` já nesta spec só com o campo `FullName`; 0005 adiciona os demais campos via migration própria |
| Risco | Falha no envio do e-mail (Resend fora do ar) deixa conta "presa" não verificada | Job com retry (política exata A DEFINIR, ver abaixo); reenvio manual sempre disponível como caminho alternativo |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo cadastro → envio de e-mail (fake) → confirmação → bloqueio antes de confirmar.
- **Evidência esperada:** suíte de testes passando; e-mail de verificação realmente recebido em ambiente de teste/dev (com Resend real ou sandbox).
- **Comportamento observável:** usuário consegue se cadastrar e verificar o e-mail de ponta a ponta via UI.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Tempo de expiração do link de verificação (ex.: 24h) — premissa: 24h, ajustável sem quebrar contrato | Baixo | Não | Bruno |
| Política de retry do job de envio de e-mail (`INTEGRATIONS.md` deixa em aberto) | Baixo — reenvio manual cobre o caso de falha | Não | Bruno, pode confirmar durante a implementação |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Segunda spec do épico `p0-core-mvp` |
| 2026-12-05 | R2 reescrito para esclarecer o que pode/não pode ser revelado; adicionado R9 (clique duplicado no link de verificação) | R2 estava ambíguo (indecidível se "e-mail já cadastrado" podia ser dito); clique duplicado era uma lacuna de idempotência não coberta |
