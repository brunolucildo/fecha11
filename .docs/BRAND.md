# Marca — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** implementado — identidade e telas aplicadas no front (`/web`) pelas specs `0001`–`0039`
> **Última revisão aprovada por:** Bruno Silva em 2026-12-05 (logo e arquivos finais, tagline, accent claro, cores semânticas, direção de telas, tokens de marca extras e microcopy validada em telas reais) · sincronização de status em 2026-12-18 (specs 0001–0039), ainda sem revisão formal de Bruno

> Nada aqui foi herdado de um arquivo de marca pronto — nasceu da sugestão do PRD e foi refinado e aprovado nesta e na sessão seguinte (logo, cores semânticas, ajuste de contraste e direção de telas). O que ainda estiver marcado A DEFINIR continua em aberto; o resto já é decisão.

## Nome e significado

**Fecha11** — "fechar o time" é a expressão usada no futebol de várzea para completar o número de jogadores necessário para uma partida acontecer. "11" referencia o número clássico de jogadores de um time de futebol de campo, mesmo o produto cobrindo também futsal e society.

**Tagline (decidida, PRD):** "Faltou jogador? A gente fecha o time."

## Essência / posicionamento

Uma plataforma que resolve, de forma simples e direta, o problema mais chato de organizar uma pelada: faltar gente. Tom: próximo da linguagem de quem já jogou bola num fim de semana — nunca corporativo, nunca infantilizado.

## Logo e uso

**Logo escolhido (2026-12-05): opção C — "Placar +1".** Dois dígitos de placar lado a lado formam o **11**; um selo circular com **"+"** no canto superior direito representa a vaga que entra e "fecha o time". Remete a placar de várzea e ao gesto de completar.

- **Símbolo:** dois retângulos verticais arredondados (proporção ~30×48, raio ~7) com um "1" em Barlow Condensed 800 em cada um; selo "+" sobreposto no canto superior direito do retângulo da direita.
- **Logo horizontal (lockup aprovado em 2026-12-05, variação 2):** `FECHA` em Barlow Condensed 800, caixa alta, seguido do símbolo — o símbolo **é** o "11" do nome, e o conjunto lê-se **FECHA 11+**. O símbolo é maior que as letras: a base dos retângulos fica na linha de base do texto e o topo passa a altura das maiúsculas (retângulo ≈ 1,2× a altura da maiúscula), com o selo "+" acima. Espaço entre o "A" e o símbolo ≈ 9% do corpo da fonte. `FECHA` em `#15241C` no claro e `#EEF5EE` no escuro.
- **Nome do produto:** continua **Fecha11** em todo texto (loja, copy, documentação, `aria-label`). O "+" é só parte do desenho, não do nome — evita confusão com um plano pago "+" (assinaturas de organizador, P2).
- **Nunca** escrever `FECHA11` ao lado do símbolo (repete o 11). Não há wordmark só em texto: onde o símbolo não couber, use o nome em texto corrido, "Fecha11".
- **Versões:**

| Versão                | Retângulo esq. / "1"  | Retângulo dir. / "1"  | Selo "+"                    | Fundo de uso                    |
| --------------------- | --------------------- | --------------------- | --------------------------- | ------------------------------- |
| Clara                 | `#15241C` / `#8EE04E` | `#8EE04E` / `#15241C` | `#15241C` com "+" `#8EE04E` | branco, `#F3F6F2`               |
| Escura                | `#EEF5EE` / `#15241C` | `#8EE04E` / `#15241C` | `#EEF5EE` com "+" `#15241C` | `#0F1A13`, `#182519`, `#15241C` |
| Ícone de app (limão)  | `#0F1A13` / `#FFFFFF` | `#FFFFFF` / `#0F1A13` | `#0F1A13` com "+" `#FFFFFF` | quadrado arredondado `#8EE04E`  |
| Ícone de app (escuro) | versão escura         | —                     | —                           | quadrado arredondado `#0F1A13`  |

- **Uso:** logo horizontal (FECHA + símbolo) no cabeçalho, site e materiais; símbolo sozinho em ícone de app, favicon e avatar.
- **Não fazer:** trocar as cores dos retângulos fora da tabela acima, distorcer a proporção, colocar o logo sobre foto sem uma faixa de fundo sólido, usar o verde-limão `#8EE04E` como cor do "1" sobre fundo claro.
- **Arquivos finais:** `.docs/assets/logo/` — SVG (letras em contorno), PNG (ícones de app 1024/512/192/180, símbolo, logo horizontal) e `favicon.ico`. Lista e uso de cada arquivo em `.docs/assets/logo/README.md`.
- **Favicon:** versão simplificada sem o selo "+", que não fica legível abaixo de 48px.
- **Referência visual:** canvas "Fecha11 — Brand (opções para aprovação)" (claude.ai), artboard "Logo".

## Cores e tipografia de marca

Paleta proposta (a partir da sugestão do PRD — verde-limão, verde-escuro, grafite, branco), com papel e contraste definidos para os dois temas (claro obrigatório e escuro obrigatório desde o MVP):

| Token                                    | Papel                                                                                                 | Tema claro                                                               | Tema escuro                                                                |
| ---------------------------------------- | ----------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------ | -------------------------------------------------------------------------- |
| `--color-accent`                         | Ação primária, destaque, estado ativo                                                                 | `#3F7A14` (verde-limão escurecido, 5.3:1 sobre branco — ver nota abaixo) | `#8EE04E` (verde-limão mais claro, contraste ≥ 4.5:1 sobre o fundo escuro) |
| `--color-bg`                             | Fundo da aplicação                                                                                    | `#FFFFFF`                                                                | `#0F1A13` (verde-grafite quase preto)                                      |
| `--color-surface`                        | Cards, superfícies elevadas                                                                           | `#F3F6F2`                                                                | `#182519`                                                                  |
| `--color-text`                           | Texto principal                                                                                       | `#15241C` (verde-grafite escuro)                                         | `#EEF5EE`                                                                  |
| `--color-text-muted`                     | Texto secundário                                                                                      | `#51665A`                                                                | `#9FB3A6`                                                                  |
| `--color-border`                         | Bordas e divisores                                                                                    | `#D7E2DA`                                                                | `#27392D`                                                                  |
| `--color-success` / `--color-success-bg` | Status positivo (vaga confirmada)                                                                     | `#2F5E0F` / `#E8F3DF`                                                    | `#A6E57A` / `#1E3A1C`                                                      |
| `--color-warning` / `--color-warning-bg` | Status de atenção (pedido pendente)                                                                   | `#8A4B00` / `#FDF0DA`                                                    | `#F5B547` / `#3A2A10`                                                      |
| `--color-danger` / `--color-danger-bg`   | Erro, cancelamento                                                                                    | `#B3261E` / `#FBE5E2`                                                    | `#FF8A7A` / `#3D1A17`                                                      |
| `--color-accent-foreground`              | Texto/ícone sobre um fundo `--color-accent` (ex.: texto do botão primário)                            | `#FFFFFF`                                                                | `#0F1A13`                                                                  |
| `--color-brand-band`                     | Faixa do cabeçalho (fixa, não muda com a ação do usuário)                                             | `#15241C`                                                                | `#182519`                                                                  |
| `--color-brand-lime`                     | Verde-limão "de marca": dia selecionado, selo "+" do logo, botão "Criar" — mesmo valor nos dois temas | `#8EE04E`                                                                | `#8EE04E`                                                                  |

> **Ajuste aprovado em 2026-12-05:** o valor anterior do accent claro, `#4F8F1E`, dava 3.97:1 sobre branco e não atingia WCAG AA para texto normal. Passou a ser `#3F7A14` (mesmo matiz, 5.3:1; texto branco sobre ele também dá 5.3:1). `#4F8F1E` não é mais token; se aparecer, só em ilustração/ícone grande.
>
> Todos os tokens acima vivem, com os mesmos nomes e valores, em `.docs/assets/tokens.css` (e `tokens.json`) — esse arquivo é o que a spec de fundação do front-end lê; este documento é a fonte de verdade se os dois divergirem.

Tipografia proposta:

- **Display** (títulos, logotipo, números de destaque): Barlow Condensed (peso 600–700) — remete a placar/uniforme esportivo.
- **Corpo** (texto de leitura, formulários): Work Sans (peso 400–600) — legível, neutro, não compete com o display.

## Tom de voz e vocabulário

- Direto e ativo: "Fechar partida" em vez de "A partida foi fechada por você".
- Vocabulário do próprio futebol amador: "fechar o time", "vaga", "time completo", "rachão", em vez de termos genéricos de SaaS ("reserva confirmada" é aceitável, "reserva processada com sucesso" não).
- Erros explicam o que houve e o que fazer: "Essa partida já fechou o time — entre na lista de espera" em vez de "Erro 409: capacidade excedida".

**Exemplos reais de microcopy:**

| Situação                                                                      | Texto                                                                                                 | Estado                                                                            |
| ----------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------- |
| Vaga confirmada                                                               | "Você tá dentro! Te vemos na quadra."                                                                 | validado nas telas aprovadas (`assets/screens/detalhe-vaga-confirmada-claro.png`) |
| Lista de espera                                                               | "Time completo por enquanto — você entrou na lista de espera."                                        | proposto, ainda sem tela de referência                                            |
| Reserva pendente                                                              | "Pedido enviado. O organizador vai confirmar sua vaga."                                               | proposto, ainda sem tela de referência                                            |
| Partida cancelada                                                             | "Essa partida foi cancelada pelo organizador."                                                        | proposto, ainda sem tela de referência                                            |
| CTA de reserva (card da lista)                                                | "Entrar"                                                                                              | validado (`explorar-claro.png`/`-escuro.png`)                                     |
| CTA de reserva (tela de detalhe)                                              | "Quero jogar"                                                                                         | validado (`detalhe-escuro.png`)                                                   |
| CTA de compartilhar                                                           | "Chamar a galera"                                                                                     | validado (`detalhe-vaga-confirmada-claro.png`)                                    |
| Cancelar participação                                                         | "Cancelar vaga"                                                                                       | validado (`detalhe-vaga-confirmada-claro.png`)                                    |
| Local antes da aprovação (regra de `BUSINESS.md`/`SECURITY.md`, em copy real) | "Local aproximado: Pinheiros, São Paulo. O endereço completo aparece quando sua vaga for confirmada." | validado (`detalhe-escuro.png`)                                                   |
| Contador de vagas na escalação                                                | "12 de 14 · faltam 2"                                                                                 | validado (`detalhe-escuro.png`)                                                   |
| Selo de vagas restantes no card                                               | "FALTAM N"                                                                                            | validado (`explorar-claro.png`/`-escuro.png`)                                     |

## O que a marca nunca diz ou faz

- Nunca usa jargão corporativo genérico ("sinergia", "solução", "experiência omnichannel").
- Nunca expõe dado pessoal de um usuário a outro sem necessidade (ver `SECURITY.md`).
- Nunca promete algo que o produto ainda não faz (ex.: não anunciar pagamento online enquanto ele for P2).

## Decisões e premissas

| Item                                                                                                                                                  | Estado                        | Origem                                                                                                                                    | Impacto                                                                 | Dono (se pendente) |
| ----------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------- | ------------------ |
| Nome, tagline                                                                                                                                         | decidido                      | PRD                                                                                                                                       | Identidade central do produto                                           | —                  |
| Paleta (tokens de cor, claro/escuro)                                                                                                                  | sugestão aprovada neste bloco | Elaborada a partir da sugestão do PRD (lime/verde-escuro/grafite/branco)                                                                  | Base de `DESIGN.md`/`DESIGN_SYSTEM.md`                                  | —                  |
| Tipografia (Barlow Condensed + Work Sans)                                                                                                             | sugestão aprovada neste bloco | Proposta nesta sessão                                                                                                                     | Base de `DESIGN_SYSTEM.md`                                              | —                  |
| Tom de voz e exemplos de microcopy                                                                                                                    | sugestão aprovada neste bloco | Proposta nesta sessão                                                                                                                     | Guia todo texto de interface                                            | —                  |
| Logo                                                                                                                                                  | decidido                      | Opção C "Placar +1", escolhida por Bruno em 2026-12-05 entre 4 opções no canvas de marca                                                  | Define ícone de app, favicon e cabeçalho                                | —                  |
| Tagline "Faltou jogador? A gente fecha o time." (vs. "A gente completa.")                                                                             | decidido                      | Reconfirmada por Bruno em 2026-12-05                                                                                                      | Toda peça de marca                                                      | —                  |
| Cores semânticas (sucesso/aviso/erro, com fundo de selo)                                                                                              | decidido                      | Aprovadas por Bruno em 2026-12-05                                                                                                         | Tokens `--color-success`, `--color-warning`, `--color-danger` (+ `-bg`) | —                  |
| Accent claro `#3F7A14` (antes `#4F8F1E`)                                                                                                              | decidido                      | Aprovado por Bruno em 2026-12-05 — correção de contraste WCAG AA                                                                          | Token `--color-accent` no tema claro                                    | —                  |
| Logo horizontal FECHA + 11+ (variação 2, símbolo maior que as letras); nome segue "Fecha11"                                                           | decidido                      | Sugerido e escolhido por Bruno em 2026-12-05 (substitui "símbolo + FECHA11"; nome "Fecha11" (sem "+") confirmado por Bruno em 2026-12-05) | Cabeçalho, site, materiais; wordmark só-texto removido                  | —                  |
| Arquivos finais do logo (SVG, PNG para lojas, favicon)                                                                                                | decidido                      | Gerados e aprovados por Bruno em 2026-12-05, em `.docs/assets/logo/`                                                                      | A spec de fundação do front-end copia os arquivos para `/web/public`    | —                  |
| Tokens `--color-accent-foreground`, `--color-brand-band`, `--color-brand-lime`                                                                        | decidido                      | Extraídos das telas aprovadas e codificados em `.docs/assets/tokens.css`/`tokens.json`, 2026-12-05                                        | Completa a lista de tokens de cor ao lado dos já existentes             | —                  |
| Microcopy adicional validada em tela real ("Entrar", "Quero jogar", "Chamar a galera", "Cancelar vaga", aviso de local aproximado, contador de vagas) | decidido                      | Visto nas telas aprovadas em `.docs/assets/screens/`, 2026-12-05                                                                          | Vocabulário de referência para toda nova tela do P0                     | —                  |
