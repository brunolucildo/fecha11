# Telas aprovadas — referência visual

Direção aprovada em 2026-12-05: **mistura A + B** (ver `../../DESIGN.md`, "Direção de telas aprovada"), com o logo horizontal FECHA 11+.

| Tela                                                                | Imagem                              | Código de referência                      |
| ------------------------------------------------------------------- | ----------------------------------- | ----------------------------------------- |
| Explorar — tema escuro                                              | `explorar-escuro.png`               | `html/explorar-escuro.html`               |
| Explorar — tema claro                                               | `explorar-claro.png`                | `html/explorar-claro.html`                |
| Detalhe da partida, antes de pedir vaga (local aproximado) — escuro | `detalhe-escuro.png`                | `html/detalhe-escuro.html`                |
| Detalhe da partida, vaga confirmada (endereço liberado) — claro     | `detalhe-vaga-confirmada-claro.png` | `html/detalhe-vaga-confirmada-claro.html` |

Imagens em 780×1688 (tela de 390×844 em 2x).

## Como usar

- **Imagens:** mostram a intenção visual (hierarquia, layout, densidade). São a referência para revisar uma tela implementada.
- **HTML:** HTML estático com estilos inline, aberto direto no navegador. Mostra medidas, espaçamentos e cores exatos. **Não copie como código de produção:** a implementação usa Next.js + shadcn/ui + Tailwind, com os valores vindos dos tokens.
- **Tokens:** `../tokens.css` / `../tokens.json`. Em caso de divergência entre uma tela e os tokens, valem os tokens, e acima deles o `BRAND.md`.
- Áreas listradas em verde são **lugares de foto**: em produção, foto real da quadra, sempre com texto alternativo.
- Textos como `[NOME DA QUADRA]` e `[ENDEREÇO COMPLETO]` são marcadores, não copy.
- Telas ainda sem referência (Mapa, Criar partida, Minhas partidas, Perfil e o menu do perfil com suas subtelas, Explorar anônimo, Home, Mensagens, Grupos, `/p/[code]`): seguem os mesmos componentes. A tela de Mapa da direção A (opções no canvas de marca) serve de ponto de partida.

Origem: canvas "Fecha11 — Brand (opções para aprovação)" no claude.ai (privado do responsável). O canvas guarda o histórico das opções; o que vale para implementação é o que está nesta pasta.
