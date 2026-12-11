# 0004 — Password recovery & change

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída — mesclada na `main` (PR #11)
- **Slug:** password-recovery-change
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p0-core-mvp-breakdown.md`; `.specs/0002-user-registration-email-verification.md`, `.specs/0003-login-session-protected-routes.md`

## 1. Escopo

### Dentro do escopo

- "Esqueci minha senha": solicitar redefinição via e-mail (link com token de uso único).
- Redefinir a senha a partir do link.
- Trocar a senha estando autenticado (perfil/segurança), exigindo a senha atual.
- Invalidação de sessões existentes após troca/redefinição de senha.

### Fora do escopo

- Cadastro/login/sessão → `0002`/`0003` (pré-requisitos).
- Autenticação de dois fatores — não pedido, fora do MVP.

## 2. Contexto

PRD exige "password recovery" e "password changes" como funcionalidades obrigatórias de autenticação (`BUSINESS.md`). Esta spec cobre as duas, já que compartilham a mesma superfície de risco (trocar a credencial de acesso) e o mesmo efeito colateral (invalidar sessões antigas).

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Usuário que esqueceu a senha, ou que quer trocá-la por segurança |
| Decisão ou ação que muda | Usuário recupera acesso à própria conta, ou reforça a segurança dela |
| Resultado esperado | Senha alterada; sessões antigas invalidadas |
| Métrica de sucesso | % de pedidos de recuperação que terminam em login bem-sucedido |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Solicitar redefinição de senha por e-mail | Must | Given um e-mail de conta existente, When solicitar redefinição, Then um e-mail com link de uso único é enviado via Resend |
| R2 | Resposta idêntica para e-mail existente ou não | Must | Given um e-mail que não existe, When solicitar redefinição, Then a resposta da UI é a mesma de um e-mail existente (não revela quais e-mails têm conta) |
| R3 | Redefinir senha a partir do link | Must | Given um link de redefinição válido, When enviar a nova senha, Then a senha é trocada e o link não pode ser reutilizado |
| R4 | Link de redefinição expira | Must | Given um link expirado ou já usado, When tentar usá-lo, Then é recusado com mensagem clara e opção de solicitar um novo |
| R5 | Trocar senha autenticado | Must | Given um usuário logado, When informar a senha atual correta e uma nova senha válida, Then a senha é trocada |
| R6 | Senha atual incorreta ao trocar | Must | Given uma senha atual errada, When tentar trocar, Then é recusado sem trocar nada |
| R7 | Invalidação de sessões antigas | Must | Given uma senha trocada pelo fluxo de **redefinição** (usuário não estava logado), Then todos os refresh tokens anteriores do usuário são invalidados — ele precisa logar de novo em todo dispositivo. Given uma senha trocada pelo fluxo de **troca autenticada** (usuário já logado), Then todos os refresh tokens de **outros** dispositivos/sessões são invalidados, mas a sessão atual (a que fez a troca) continua válida — o usuário não é deslogado do próprio dispositivo só por trocar a própria senha |

## 5. Fluxos e estados

- **Caminho feliz (recuperação):** usuário pede redefinição → recebe e-mail → clica no link → define nova senha → sessões antigas invalidadas → faz login com a nova senha.
- **Caminho feliz (troca autenticada):** usuário logado informa senha atual + nova → senha trocada → sessões antigas (exceto a atual, a critério de implementação) invalidadas.
- **Vazio:** não se aplica.
- **Carregando:** formulários mostram estado de carregamento ao submeter.
- **Erro:** link expirado/usado, senha atual errada, nova senha fraca — mensagens específicas.
- **Sucesso parcial:** não se aplica — a troca de senha é atômica.
- **Cancelamento/retry:** usuário pode solicitar um novo link quantas vezes precisar.

## 6. Acceptance Criteria

- [ ] Given um e-mail de conta existente, When solicitar redefinição, Then recebe o e-mail e consegue definir uma nova senha pelo link.
- [ ] Given um e-mail que não existe, When solicitar redefinição, Then a resposta da UI não diferencia do caso de e-mail existente.
- [ ] Given um link já usado, When tentar usá-lo de novo, Then é recusado.
- [ ] Given um usuário logado, When trocar a senha com a atual correta, Then a troca funciona, outras sessões/dispositivos são invalidados, e a sessão atual continua funcionando.
- [ ] Given um usuário logado, When trocar a senha com a atual errada, Then é recusado.

## 7. O que fazer

1. Endpoint de solicitação de redefinição (`POST /api/v1/auth/forgot-password`).
2. Job Hangfire + Resend para o e-mail de redefinição (reaproveitar a infraestrutura da spec 0002).
3. Endpoint de redefinição (`POST /api/v1/auth/reset-password`), com token de uso único.
4. Endpoint de troca autenticada (`POST /api/v1/auth/change-password`), exigindo a senha atual.
5. Invalidar refresh tokens do usuário ao trocar a senha por qualquer um dos dois caminhos (reaproveita o mecanismo de rotação de refresh token da spec 0003).
6. Telas: "esqueci minha senha", "definir nova senha" e "trocar senha" (na área de perfil/segurança).

## 8. O que não fazer

- Não revelar, na resposta de "esqueci minha senha", se o e-mail existe ou não.
- Não logar a senha nova nem o token de redefinição em texto puro.
- Não deixar o link de redefinição reutilizável.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Spec 0003 (sessão/refresh token) precisa existir para a invalidação funcionar | Ordem do mapa já garante isso |
| Dependência | Infraestrutura de e-mail da spec 0002 (Hangfire + Resend) é reaproveitada | Nenhuma mitigação extra necessária |
| Risco | Enumeração de e-mails via tempo de resposta diferente entre "e-mail existe" e "não existe" | Garantir que o tempo de resposta não vaze essa informação (mesmo caminho de código, delay equivalente se necessário) |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** testes de integração cobrindo os dois fluxos (recuperação e troca autenticada), incluindo os casos de erro.
- **Evidência esperada:** suíte de testes passando; e-mail de redefinição recebido de verdade em ambiente de teste/dev.
- **Comportamento observável:** sessão antiga para de funcionar depois da troca de senha.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Tempo de expiração do link de redefinição (premissa: 1h, mais curto que o de verificação de e-mail por ser mais sensível) | Baixo | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Quarta spec do épico `p0-core-mvp` |
| 2026-12-05 | R7 reescrito para diferenciar o comportamento de invalidação entre redefinição (desloga tudo) e troca autenticada (mantém a sessão atual) | Requisito original era ambíguo sobre se o próprio usuário seria deslogado ao trocar a própria senha |
