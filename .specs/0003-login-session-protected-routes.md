# 0003 — Login, session & protected routes

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída — mesclada na `main` (PR #10)
- **Slug:** login-session-protected-routes
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p0-core-mvp-breakdown.md`; `.specs/0002-user-registration-email-verification.md`; `.docs/API.md` (pendência de esquema de sessão, resolvida aqui); `.docs/SECURITY.md`

## 1. Escopo

### Dentro do escopo

- Login com e-mail/senha.
- Emissão e renovação de sessão (ver decisão de esquema abaixo).
- Logout.
- Rotas protegidas no front (redirecionam para login se não autenticado) e no back (401 se sem sessão válida).
- Rate limiting no endpoint de login.

### Fora do escopo

- Cadastro/verificação de e-mail → `0002` (pré-requisito).
- Recuperação/troca de senha → `0004-password-recovery-change`.
- Login social — fora do MVP.

## 2. Contexto

Front-end (Next.js, Vercel) e back-end (ASP.NET Core, Render) são aplicações separadas, possivelmente em domínios diferentes. Isso precisa de uma decisão explícita de esquema de sessão antes de implementar — é a pergunta que `API.md` deixou em aberto e que esta spec resolve.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Usuário com e-mail verificado |
| Decisão ou ação que muda | Visitante com conta verificada agora acessa as áreas protegidas do produto |
| Resultado esperado | Sessão estabelecida de forma seguraa, válida entre front e back em domínios separados |
| Métrica de sucesso | Login funciona de ponta a ponta sem exigir CORS/cookie de terceiro bloqueado pelo navegador |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Login com e-mail/senha | Must | Given credenciais corretas de uma conta verificada, When logar, Then a sessão é estabelecida e o usuário acessa áreas protegidas |
| R2 | Recusa de login para conta não verificada | Must | Given credenciais corretas mas conta não verificada, When logar, Then é recusado com a mensagem de verificação pendente (não "senha errada") |
| R3 | Recusa de login para credenciais erradas | Must | Given e-mail ou senha errados, When logar, Then é recusado com mensagem genérica (não revela qual campo está errado) |
| R4 | Renovação de sessão (refresh) | Must | Given uma sessão com access token expirado mas refresh token válido, When uma chamada autenticada é feita, Then o token é renovado de forma transparente |
| R5 | Logout | Must | Given uma sessão ativa, When o usuário faz logout, Then o refresh token é invalidado e as chamadas seguintes exigem login de novo. O access token em memória é descartado no front; como é um JWT sem estado, ele continua tecnicamente válido até sua expiração natural (até 15 min) caso alguém o tivesse capturado antes do logout — limitação aceita dado o tempo de vida curto, não um requisito de revogação imediata |
| R6 | Rota protegida no front | Must | Given um visitante sem sessão, When tentar acessar uma rota protegida, Then é redirecionado para o login e, após logar, volta à rota original |
| R7 | Rota protegida no back | Must | Given uma chamada sem sessão válida a um endpoint protegido, Then retorna 401 (Problem Details) |
| R8 | Rate limit no login | Must | Given tentativas repetidas de login malsucedidas para o mesmo e-mail/IP, Then o sistema aplica um limite (`SECURITY.md`) |

## 5. Fluxos e estados

- **Caminho feliz:** usuário verificado faz login → sessão estabelecida → acessa área protegida → eventualmente faz logout.
- **Vazio:** não se aplica.
- **Carregando:** formulário de login mostra carregando ao submeter.
- **Erro:** credenciais erradas, conta não verificada, rate limit excedido — mensagens específicas e não técnicas para o usuário.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** usuário pode tentar logar novamente após erro, respeitando o rate limit.

## 6. Acceptance Criteria

- [ ] Given uma conta verificada, When logar com credenciais corretas, Then acessa áreas protegidas.
- [ ] Given uma conta não verificada, When tentar logar, Then é recusado com mensagem específica.
- [ ] Given uma sessão ativa, When fizer logout, Then não consegue mais acessar área protegida sem logar de novo.
- [ ] Given um access token expirado e refresh válido, When fizer uma chamada autenticada, Then a sessão renova sem pedir login de novo.
- [ ] Given tentativas de login repetidas e malsucedidas, When exceder o limite, Then é bloqueado temporariamente.

## 7. O que fazer

1. **Decisão de esquema de sessão (resolvida nesta spec):** JWT — access token de vida curta (ex.: 15 min) guardado em memória no front (nunca em `localStorage`), e refresh token de vida mais longa num cookie `httpOnly`, `Secure`, `SameSite=None`, escopado ao domínio da API. Motivo: front e back ficam em domínios diferentes (Vercel/Render); cookie de sessão clássico sofreria com restrições de cookie de terceiro do navegador, enquanto este esquema isola o risco de XSS (token de acesso não persistido) do risco de CSRF (mitigado por `SameSite`+ o refresh ser de uso único/rotativo).
2. Registrar essa decisão como ADR (`.adrs/0009-esquema-de-sessao-jwt.md`) ao implementar — altera estratégia de autenticação (critério de ADR, `RULES.md` §5). (Numeração: 0007 já é a ADR de estrutura por módulo, e 0008 é a ADR de identidade/persistência entre módulos criada pela spec 0002.)
3. Endpoint de login (`POST /api/v1/auth/login`), refresh (`POST /api/v1/auth/refresh`), logout (`POST /api/v1/auth/logout`).
4. Middleware de autenticação JWT no back; filtro/guard de rota protegida no front (Next.js middleware ou equivalente).
5. Rate limiting no endpoint de login (reaproveitar o mecanismo decidido para endpoints sensíveis em `SECURITY.md`).

## 8. O que não fazer

- Não guardar o access token em `localStorage`/`sessionStorage` (exposição a XSS).
- Não revelar, na mensagem de erro de login, se o e-mail existe ou não.
- Não pular o rate limit "só para testar depois".

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Spec 0002 precisa estar implementada (precisa de conta verificada para logar) | Ordem do mapa já garante isso |
| Risco | Esquema JWT exige rotação de refresh token bem implementada, ou vira superfície de ataque | Refresh token de uso único (rotativo): cada refresh invalida o anterior e emite um novo |
| Risco | Refresh rotativo pode derrubar uma aba/dispositivo legítimo se duas chamadas de refresh concorrerem (ex.: duas abas do mesmo usuário renovando ao mesmo tempo): a segunda a chegar encontra o token já consumido pela primeira | Janela de tolerância curta (ex.: aceitar o refresh token anterior por alguns segundos após a rotação) ou deduplicar por requisição em voo no front; decisão de implementação, não de escopo desta spec — registrar a escolha real no relatório de `implement-me` |
| Decisão arquitetural | Escolha de JWT sobre cookie de sessão clássica (ver "O que fazer", item 1) | Alternativa considerada: cookie de sessão simples — descartada pelo problema de cookie de terceiro entre domínios Vercel/Render |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** testes de integração cobrindo login válido/inválido, conta não verificada, refresh, logout, rate limit.
- **Evidência esperada:** suíte de testes passando; fluxo manual de login/logout funcionando no front real contra o back real (dois domínios diferentes em produção/preview).
- **Comportamento observável:** rota protegida redireciona para login quando não autenticado e permite acesso após logar.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Esquema de sessão: JWT com refresh rotativo (decidido nesta spec, ver item 1 de "O que fazer") | Define toda a camada de autenticação do front e do back | Não — decisão já tomada e justificada aqui | — |
| Duração exata do access/refresh token (premissa: 15 min / 30 dias) | Baixo, ajustável | Não | Bruno |
| Limites numéricos do rate limit de login (`SECURITY.md`/`API.md` deixam A DEFINIR) | Baixo | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote); resolvida a pendência de esquema de sessão de `API.md` | Terceira spec do épico `p0-core-mvp` |
| 2026-12-05 | R5 esclarecido quanto à não-revogação imediata do access token; adicionado risco de corrida na rotação do refresh token | Lacunas importantes (não bloqueantes) de um esquema JWT com refresh rotativo, que `implement-me` precisa conhecer antes de implementar |
