# Logo Fecha11 — arquivos finais

Logo aprovado: **opção C, "Placar +1"** (ver `../../BRAND.md`, seção "Logo e uso").
Todas as letras estão convertidas em contornos (Barlow Condensed ExtraBold, licença SIL OFL 1.1): os SVG não dependem de a fonte estar instalada.

| Arquivo | Uso |
|---|---|
| `svg/fecha11-horizontal-light.svg` · `png/…-1200.png` | Símbolo + wordmark sobre fundo claro (cabeçalho, documentos) |
| `svg/fecha11-horizontal-dark.svg` · `png/…-1200.png` | Símbolo + wordmark sobre fundo escuro |
| `svg/fecha11-simbolo-light.svg` / `-dark.svg` · `png/…-512/1024.png` | Símbolo sozinho (avatar, redes sociais) |
| `svg/fecha11-wordmark-light.svg` / `-dark.svg` · `png/…-1200.png` | Só o nome, quando o espaço é horizontal e estreito |
| `svg/fecha11-app-icon-limao.svg` / `-escuro.svg` · `png/…-1024/512/192/180.png` | Ícone de app, quadrado sem cantos (as lojas aplicam a máscara). 1024 = App Store, 512 = Google Play, 192 = PWA, 180 = apple-touch-icon |
| `svg/fecha11-app-icon-*-arredondado.svg` · `png/…-512.png` | Ícone com cantos arredondados para apresentações e materiais |
| `svg/favicon.svg` · `png/favicon-16/32/48.png` · `favicon.ico` | Favicon. Versão simplificada **sem o selo "+"**, que não fica legível abaixo de 48px |

PNGs com fundo transparente (exceto os ícones de app, que têm fundo próprio).
O vão branco ao redor do selo "+" é uma máscara: funciona sobre qualquer fundo.

Para regerar: os SVGs foram gerados por script a partir das cores da tabela de versões do `BRAND.md`; ao mudar uma cor, atualize o `BRAND.md` primeiro.
