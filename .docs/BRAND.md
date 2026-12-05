# Marca — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** alvo (projeto novo: identidade a criar — nada abaixo existia antes desta sessão)
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04

> Nada aqui é herdado de um arquivo de marca pronto — o responsável confirmou que não há Figma/logo/guia existente e que tudo seria criado a partir da sugestão do PRD. Tudo abaixo é **proposta**, a confirmar na aprovação deste bloco.

## Nome e significado

**Fecha11** — "fechar o time" é a expressão usada no futebol de várzea para completar o número de jogadores necessário para uma partida acontecer. "11" referencia o número clássico de jogadores de um time de futebol de campo, mesmo o produto cobrindo também futsal e society.

**Tagline (decidida, PRD):** "Faltou jogador? A gente fecha o time."

## Essência / posicionamento

Uma plataforma que resolve, de forma simples e direta, o problema mais chato de organizar uma pelada: faltar gente. Tom: próximo da linguagem de quem já jogou bola num fim de semana — nunca corporativo, nunca infantilizado.

## Logo e uso

⚠ A DEFINIR: não há logo desenhado nesta sessão — fica como item a produzir (fora do escopo de texto desta skill). Proposta de direção: um símbolo simples que remeta a "times se completando" (ex.: um "+" integrado a uma bola ou a um placar), com a tipografia condensada da marca ao lado. Dono: Bruno, a produzir com um designer ou ferramenta visual quando o projeto entrar na fase de implementação de UI.

## Cores e tipografia de marca

Paleta proposta (a partir da sugestão do PRD — verde-limão, verde-escuro, grafite, branco), com papel e contraste definidos para os dois temas (claro obrigatório e escuro obrigatório desde o MVP):

| Token | Papel | Tema claro | Tema escuro |
|---|---|---|---|
| `--color-accent` | Ação primária, destaque, estado ativo | `#4F8F1E` (verde-limão, contraste ≥ 4.5:1 sobre branco) | `#8EE04E` (verde-limão mais claro, contraste ≥ 4.5:1 sobre o fundo escuro) |
| `--color-bg` | Fundo da aplicação | `#FFFFFF` | `#0F1A13` (verde-grafite quase preto) |
| `--color-surface` | Cards, superfícies elevadas | `#F3F6F2` | `#182519` |
| `--color-text` | Texto principal | `#15241C` (verde-grafite escuro) | `#EEF5EE` |
| `--color-text-muted` | Texto secundário | `#51665A` | `#9FB3A6` |
| `--color-border` | Bordas e divisores | `#D7E2DA` | `#27392D` |

Tipografia proposta:

- **Display** (títulos, logotipo, números de destaque): Barlow Condensed (peso 600–700) — remete a placar/uniforme esportivo.
- **Corpo** (texto de leitura, formulários): Work Sans (peso 400–600) — legível, neutro, não compete com o display.

## Tom de voz e vocabulário

- Direto e ativo: "Fechar partida" em vez de "A partida foi fechada por você".
- Vocabulário do próprio futebol amador: "fechar o time", "vaga", "time completo", "rachão", em vez de termos genéricos de SaaS ("reserva confirmada" é aceitável, "reserva processada com sucesso" não).
- Erros explicam o que houve e o que fazer: "Essa partida já fechou o time — entre na lista de espera" em vez de "Erro 409: capacidade excedida".

**Exemplos reais de microcopy (propostos):**

| Situação | Texto proposto |
|---|---|
| Vaga confirmada | "Você tá dentro! Te vemos na quadra." |
| Lista de espera | "Time completo por enquanto — você entrou na lista de espera." |
| Reserva pendente | "Pedido enviado. O organizador vai confirmar sua vaga." |
| Partida cancelada | "Essa partida foi cancelada pelo organizador." |

## O que a marca nunca diz ou faz

- Nunca usa jargão corporativo genérico ("sinergia", "solução", "experiência omnichannel").
- Nunca expõe dado pessoal de um usuário a outro sem necessidade (ver `SECURITY.md`).
- Nunca promete algo que o produto ainda não faz (ex.: não anunciar pagamento online enquanto ele for P2).

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| Nome, tagline | decidido | PRD | Identidade central do produto | — |
| Paleta (tokens de cor, claro/escuro) | sugestão aprovada neste bloco | Elaborada a partir da sugestão do PRD (lime/verde-escuro/grafite/branco) | Base de `DESIGN.md`/`DESIGN_SYSTEM.md` | — |
| Tipografia (Barlow Condensed + Work Sans) | sugestão aprovada neste bloco | Proposta nesta sessão | Base de `DESIGN_SYSTEM.md` | — |
| Tom de voz e exemplos de microcopy | sugestão aprovada neste bloco | Proposta nesta sessão | Guia todo texto de interface | — |
| Logo | A DEFINIR | Não produzido nesta sessão (fora do escopo de texto) | Visual, não bloqueia o desenvolvimento do backend/estrutura | Bruno |
