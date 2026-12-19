# 0037 — Menu do perfil com uma tela por seção

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída
- **Slug:** profile-menu-sections
- **Data:** 2026-12-14
- **Atualizado em:** 2026-12-18
- **Owner:** Bruno Silva
- **Relacionados:** `0034-profile-photo` (seção "Foto de perfil"), `0036-layout-polish-390` (R3/R4 reordenam o perfil e ficam substituídos por esta spec), `.docs/DESIGN_SYSTEM.md`, `.docs/DESIGN.md`

## 1. Escopo

### Dentro do escopo

- A página `/perfil` passa a mostrar só o cabeçalho (foto, nome, e-mail) e **um menu único**, agrupado por assunto, com as opções de conta e os atalhos atuais juntos.
- Em `/perfil` permanecem também o botão **Sair** (`logout-button`) e o bloco "Detalhes da conta" com o ID da conta (`perfil-id`), como hoje.
- Novas telas, cada uma com `<h1>` com o nome da seção e botão Voltar (link `perfil-voltar-link`) para `/perfil`:
  - `/perfil/foto` — a seção "Foto de perfil" atual (`ProfilePhotoSection`).
  - `/perfil/dados` — o formulário "Dados pessoais" atual.
  - `/perfil/preferencias` — o formulário "Preferências esportivas" atual.
- Menu único (decisão de Bruno): grupo **Minha conta** (Foto de perfil, Dados pessoais, Preferências esportivas, Trocar senha, e a Assinatura de organizador quando a cobrança estiver ligada) e grupo **Atalhos** (Minhas partidas, Criar partida, Grupos, Mensagens, Explorar), cada grupo com um subtítulo (`<h2>`); itens novos com os testids `perfil-foto-link`, `perfil-dados-link` e `perfil-preferencias-link`.
- Proteção de rota e redirecionamento de sessão iguais aos de `/perfil` hoje: o `proxy.ts` já protege `/perfil` e `/perfil/:path*`; cada tela nova faz o redirecionamento de cliente para `/login?redirect=<própria rota>` quando a sessão resolve como anônima.
- Testes de componente e E2E Playwright dos fluxos.

### Fora do escopo

- Mudar o conteúdo, os campos, as validações ou as chamadas de API dos formulários e da foto (só mudam de lugar).
- Mudar a navegação global do app (`app-nav`).
- Excluir conta, notificações ou novas preferências.
- Layout dos demais itens da spec `0036` (botão "Mensagem", abas, detalhe da partida).

## 2. Contexto

A tela `/perfil` hoje empilha, numa só página, o cabeçalho, seis atalhos grandes, a seção "Foto de perfil", "Dados pessoais" e "Preferências esportivas" (`web/app/perfil/page.tsx`, cerca de 1080 linhas). No celular a pessoa rola uma página longa e a foto e os formulários ficam "jogados" abaixo do menu. Já existe a subrota `/perfil/senha` com botão de volta, que serve de modelo para as novas telas.

## 3. Necessidade de negócio

| Item                     | Descrição                                                                                       |
| ------------------------ | ----------------------------------------------------------------------------------------------- |
| Usuário/papel afetado    | Qualquer usuário logado                                                                         |
| Decisão ou ação que muda | Escolhe no menu o que quer editar, em vez de rolar uma página longa                             |
| Resultado esperado       | Perfil curto e claro; cada edição em sua tela; nada some do que existe hoje                     |
| Métrica de sucesso       | Todas as ações atuais continuam alcançáveis por menu; `/perfil` cabe em poucas telas de rolagem |

## 4. Requisitos

| ID  | Requisito                                                                                                                                                                                                                                                                                                                                                                             | Prioridade | Critério de aceite                                                                                                                                                             |
| --- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| R1  | `/perfil` mostra o cabeçalho atual, o menu agrupado ("Minha conta" e "Atalhos"), o botão Sair e "Detalhes da conta", e **não** renderiza mais a foto, os dados pessoais nem as preferências na própria página (nem faz a leitura das preferências).                                                                                                                                   | Must       | Given `/perfil`, When abro, Then vejo cabeçalho, menu, Sair e Detalhes da conta; não há formulário nem seção de foto na página.                                                |
| R2  | O grupo "Minha conta" tem Foto de perfil, Dados pessoais, Preferências esportivas e Trocar senha (`trocar-senha-link` mantido); a Assinatura de organizador continua aparecendo só com a cobrança ligada (regra atual da spec 0029).                                                                                                                                                  | Must       | Given cobrança desligada, When abro o menu, Then não vejo "Assinatura"; Given ligada, Then vejo.                                                                               |
| R3  | O grupo "Atalhos" mantém Minhas partidas, Criar partida, Grupos, Mensagens e Explorar com os `data-testid` atuais (`explorar-link`, `grupos-link` etc.).                                                                                                                                                                                                                              | Must       | Given o menu, When procuro cada atalho pelo testid atual, Then todos existem e levam ao mesmo destino de hoje.                                                                 |
| R4  | `/perfil/foto` mostra a seção "Foto de perfil" completa (aviso de exposição, adicionar/trocar/remover, estados e erros) sem mudança de comportamento; ao trocar/remover, o avatar do cabeçalho de `/perfil` reflete a mudança ao voltar.                                                                                                                                              | Must       | Given `/perfil/foto`, When envio uma foto e volto a `/perfil`, Then o avatar do cabeçalho mostra a nova foto.                                                                  |
| R5  | `/perfil/dados` e `/perfil/preferencias` mostram os formulários atuais com os mesmos campos, máscaras, validações, botão Salvar só com alteração, mensagens de sucesso/erro e `data-testid`.                                                                                                                                                                                          | Must       | Given `/perfil/dados`, When altero o telefone e salvo, Then o resultado é o mesmo de hoje (mesma API e mensagem); idem preferências.                                           |
| R6  | Cada nova tela tem `<h1>` com o nome da seção e o link Voltar (`perfil-voltar-link`) para `/perfil`, antes do conteúdo na ordem de tabulação; o menu usa `<nav>` com nome acessível e subtítulos `<h2>` por grupo, e cada item tem alvo de toque de pelo menos 44 px.                                                                                                                 | Must       | Given qualquer nova tela, When toco em Voltar, Then volto a `/perfil`; Given o menu, When navego por Tab, Then cada item recebe foco visível e tem pelo menos 44 px de altura. |
| R7  | Sessão e acesso: as novas rotas exigem login como `/perfil` (o `proxy.ts` já cobre `/perfil/:path*`; o teste `proxy-protected-routes` passa a cobrir as três rotas novas); com a sessão resolvida como anônima, a tela redireciona para `/login?redirect=<rota>`.                                                                                                                     | Must       | Given um anônimo, When abro `/perfil/dados`, Then sou levado a `/login?redirect=/perfil/dados`.                                                                                |
| R8  | Estados de carregamento e de erro de leitura (perfil e preferências) aparecem em cada tela nova como hoje ("Carregando…" e o alerta de erro de leitura `perfil-dados-error`/`perfil-preferencias-error`; hoje não existe botão "tentar de novo", e esta spec não o cria). Enquanto a sessão não estiver autenticada, a tela não mostra o conteúdo (comportamento atual de `/perfil`). | Must       | Given falha ao carregar os dados, When abro `/perfil/dados`, Then vejo o alerta de erro atual sem formulário.                                                                  |
| R9  | O cabeçalho de `/perfil` mostra o nome completo em até duas linhas antes de truncar (absorve o R4 da spec 0036) e relê o perfil (nome e `photoUrl`) ao montar, para refletir mudanças feitas nas telas novas.                                                                                                                                                                         | Should     | Given um nome longo em 390 px, When abro `/perfil`, Then o nome ocupa até duas linhas sem cortar a primeira palavra.                                                           |
| R10 | Os testids dos formulários e da foto (`perfil-dados-*`, `perfil-preferencias-*`, `perfil-foto-*`, `perfil-header-avatar`, `perfil-card`, `perfil-display-name`, `perfil-email`, `logout-button`, `perfil-id`) são preservados; os que mudarem de página continuam únicos na tela onde passam a existir.                                                                               | Must       | Given os testes atuais, When rodam, Then só falham os que assumiam tudo em `/perfil`, e cada um é atualizado com justificativa.                                                |
| R11 | O item "Perfil" da navegação global continua marcado como ativo (`aria-current="page"`) em `/perfil` e nas três telas novas (regra atual `isPathOrChild` em `lib/nav-items.ts`, sem alteração de código esperada).                                                                                                                                                                    | Must       | Given `/perfil/dados`, When a navegação global renderiza, Then o item "Perfil" tem `aria-current="page"`; teste em `tests/app-nav.test.tsx` cobrindo uma subrota nova.         |

## 5. Fluxos e estados

- **Caminho feliz:** `/perfil` → toca "Dados pessoais" → edita → Salvar → mensagem de sucesso → Voltar → `/perfil` com o menu.
- **Vazio:** não se aplica (os dados sempre existem para um usuário logado).
- **Carregando:** cada tela nova mostra "Carregando…" até a leitura terminar; o menu de `/perfil` aparece sem depender dela (só o cabeçalho espera o nome).
- **Erro:** erro de leitura mostra o alerta atual; erros de gravação como hoje. Intencional: se o `GET` de perfil falhar, `/perfil` não mostra erro de dados, só o título "Perfil" e as iniciais do e-mail no avatar.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** os botões Cancelar dos formulários (`perfil-dados-cancel`, `perfil-preferencias-cancel`) continuam restaurando os valores salvos; após salvar, a pessoa permanece na tela com a mensagem de sucesso (como hoje); Voltar descarta alterações não salvas, sem confirmação (comportamento atual de sair da página).

## 6. Acceptance Criteria

- [x] Given `/perfil`, When abro, Then vejo cabeçalho e menu agrupado, sem formulários nem seção de foto na página.
- [x] Given o menu, When toco em "Foto de perfil", "Dados pessoais" ou "Preferências esportivas", Then abro `/perfil/foto`, `/perfil/dados` ou `/perfil/preferencias` com o conteúdo atual funcionando igual.
- [x] Given cada tela nova, When toco em Voltar, Then volto a `/perfil`.
- [x] Given um anônimo, When abro qualquer rota nova, Then vou a `/login` com redirecionamento de volta.
- [x] Given a cobrança desligada, When abro o menu, Then a "Assinatura" não aparece.
- [x] Todos os testids de atalho existentes continuam presentes.
- [x] `npm run lint`, `tsc` e `vitest` verdes.
- [x] E2E Playwright de perfil (`profile-preferences`, `profile-photo`, `password-recovery` e os que passam por `/perfil`) atualizados e verdes: 19 arquivos E2E rodados um por vez (`--workers=1`) em 2026-12-18: 118 aprovados, nenhuma falha atribuível à mudança; `push-notifications.spec.ts:263` falha como antes desta spec (pré-existente, não relacionada) e os 2 testes seriais seguintes (`:288`, `:317`) não rodaram por isso.

## 7. O que fazer

1. Extrair de `web/app/perfil/page.tsx` as seções em componentes/arquivos próprios: foto (já é `ProfilePhotoSection`), dados pessoais e preferências esportivas, sem mudar lógica, validações nem testids.
2. Criar as rotas `web/app/perfil/foto/page.tsx`, `dados/page.tsx` e `preferencias/page.tsx` seguindo o modelo de `perfil/senha/page.tsx` (botão Voltar, proteção de sessão); a leitura de perfil/preferências fica em cada tela (ou em um hook compartilhado).
3. Reescrever `/perfil` com cabeçalho + menu agrupado ("Minha conta", "Atalhos"), reaproveitando o componente `Shortcut`.
4. Sem mudança em `proxy.ts` (já protege `/perfil/:path*`); estender `tests/proxy-protected-routes.test.ts` para as três rotas novas.
5. Atualizar `tests/perfil.test.tsx`, `tests/profile-photo-section.test.tsx` e os testes de navegação que citam `/perfil` (`app-nav`, redirecionamentos), e os E2E `profile-preferences.spec.ts`, `profile-photo.spec.ts` e `password-recovery.spec.ts` (os demais só usam `/perfil` para login/redirecionamento e ficam como estão), justificando cada mudança.
6. Atualizar `.docs/DESIGN_SYSTEM.md` (padrão de menu de conta agrupado) e `.docs/DESIGN.md` se a estrutura de telas for descrita lá.

## 8. O que não fazer

- Não alterar APIs, validações, máscaras nem mensagens dos formulários e da foto.
- Não remover nenhum atalho nem `data-testid` existente.
- Não mudar a navegação global nem a proteção de sessão além de cobrir as novas rotas.
- Não duplicar o código das seções: mover, não copiar.

## 9. Riscos e dependências

| Tipo        | Descrição                                                                                                                                                 | Mitigação                                                                                      |
| ----------- | --------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------- |
| Risco       | Testes que assumem tudo em `/perfil` (`perfil.test.tsx`, 495 linhas, `profile-preferences.spec.ts`, `profile-photo.spec.ts`, `password-recovery.spec.ts`) | Migrar por fatia, uma seção por vez, rodando os testes de cada fatia                           |
| Risco       | `perfil/page.tsx` tem cerca de 1080 linhas: a extração pode alterar comportamento sem querer                                                              | Mover sem reescrever; manter os testes existentes passando antes de mudar a UI                 |
| Risco       | Avatar do cabeçalho desatualizado após trocar a foto em outra tela                                                                                        | `/perfil` relê `photoUrl` ao montar; teste cobrindo ida e volta                                |
| Dependência | Spec `0036` (R3/R4 reordenavam o perfil)                                                                                                                  | Registrar na 0036 que R3/R4 foram substituídos por esta spec: feito em 2026-12-18 na spec 0036 |
| Dependência | Regra de assinatura da spec 0029 (cobrança ligada/desligada)                                                                                              | Reaproveitar `SubscriptionShortcut` sem alteração                                              |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** de `/web`: `npm run lint`, `npx tsc --noEmit`, `npm run test`, `npx playwright test` dos E2E de perfil com `--workers=1`; verificação visual em 390×844 e 1280×800.
- **Evidência esperada:** comandos verdes e capturas de `/perfil`, `/perfil/foto`, `/perfil/dados` e `/perfil/preferencias`.
- **Comportamento observável:** `/perfil` curto com menu agrupado; cada seção em sua tela com Voltar; nada do que existia deixou de funcionar.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                                                                                                                                                    | Impacto                                                         | Bloqueante? | Quem decide |
| ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | --------------------------------------------------------------- | ----------- | ----------- |
| Decisão de Bruno (2026-12-14): cada seção em sua tela e um único menu com tudo, agrupado por assunto                                                                                 | Define as rotas e a estrutura de `/perfil`                      | Não         | Bruno       |
| Premissa: rotas `/perfil/foto`, `/perfil/dados` e `/perfil/preferencias` (em português, como `/perfil/senha`)                                                                        | Nomes de URL; reversível                                        | Não         | Bruno       |
| Premissa: no desktop (1280 px) vale a mesma estrutura de telas, com o menu em largura confortável (sem painel lateral)                                                               | Evita um layout mestre-detalhe; reversível, só front-end        | Não         | Bruno       |
| Premissa: Voltar descarta alterações não salvas sem confirmar (comportamento atual de sair da página)                                                                                | Pode perder edição não salva; igual ao que existe hoje          | Não         | Bruno       |
| Premissa: não há protótipo aprovado da tela Perfil (`.docs/assets/screens/README.md`: Perfil "sem referência"); vale `DESIGN_SYSTEM.md` e os mesmos componentes das telas existentes | Sem referência visual a seguir; o desenho segue o sistema atual | Não         | Bruno       |
| Decidido por Bruno em 2026-12-18: Estatísticas, Medalhas e Avaliações recebidas permanecem em `/perfil`, abaixo do menu (nada some do que existe hoje)                               | Só navegação/comprimento de `/perfil`; reversível               | Não         | Bruno       |
| Decidido por Bruno em 2026-12-18: o link "Completar perfil" da partida aponta para `/perfil/dados` (onde fica a data de nascimento)                                                  | Só navegação/comprimento de `/perfil`; reversível               | Não         | Bruno       |

## 12. Refinamento

| Data       | O que mudou                                                                                                                                                                                                                                                                                                                                                                                                                                                                  | Motivo                                                                                             |
| ---------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------- |
| 2026-12-14 | Spec criada (rascunho)                                                                                                                                                                                                                                                                                                                                                                                                                                                       | Pedido de Bruno: perfil com tudo empilhado abaixo do menu; formato e menu único escolhidos no quiz |
| 2026-12-14 | Rodada formal via skill `refine-spec`: R8 corrigido (não existe "tentar de novo" hoje); novo R11 (item Perfil da navegação global segue ativo nas subrotas, já garantido por `isPathOrChild`); premissa de ausência de protótipo aprovado da tela Perfil; sem mudança de escopo                                                                                                                                                                                              | Checklist da skill, `lib/nav-items.ts`, `assets/screens/README.md` e estado real do código         |
| 2026-12-14 | Status `pronta`. Sair e Detalhes da conta passam a constar (R1); novo R10 (testids preservados); R6 com `<h1>`, link Voltar e `<h2>` por grupo, mais testids dos itens novos; R7 corrigido (o `proxy.ts` já protege `/perfil/:path*`, o redirecionamento é de cliente por tela); R9 relê o perfil ao montar; Cancelar definido (não mais "se existir"); lista exata dos testes/E2E afetados; dependência da 0036 explicitada                                                 | Auditoria contra `perfil/page.tsx`, `proxy.ts`, `perfil/senha/page.tsx` e os testes existentes     |
| 2026-12-18 | Implementada na branch `feat/0037-profile-menu-implementation`. Decisões: rótulos "Meus grupos" e "Explorar partidas" mantidos; novo testid `perfil-foto-load-error` (erro de leitura em `/perfil/foto`). Premissas decididas por Bruno em 2026-12-18: Estatísticas, Medalhas e Avaliações recebidas permanecem em `/perfil`, abaixo do menu; o link "Completar perfil" passa a apontar para `/perfil/dados`; nome longo no cabeçalho fica truncado com reticências (aceito) |
