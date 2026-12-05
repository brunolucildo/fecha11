# Logo — arquivos finais

> **Fonte de verdade da especificação visual:** `.docs/BRAND.md` (seção "Logo e uso"). Este README só lista os arquivos desta pasta e seu uso; não repita a especificação aqui.
> **Verificado contra o repositório em:** 2026-12-05 — todos os arquivos abaixo existem e foram conferidos visualmente (cores batem com os tokens de `BRAND.md`: `#15241C`, `#8EE04E`, `#0F1A13`).

Logo aprovado: **opção C, "Placar +1"** (ver `../../BRAND.md`, seção "Logo e uso"). Todas as letras estão convertidas em contornos (Barlow Condensed ExtraBold, licença SIL OFL 1.1): os SVG não dependem de a fonte estar instalada.

## Estrutura

```
.docs/assets/logo/
├── favicon.ico
├── svg/
└── png/
```

## Arquivos e uso

| Arquivo | Uso |
|---|---|
| `svg/fecha11-horizontal-light.svg` · `png/fecha11-horizontal-light-1200.png` | Logo principal **FECHA 11+** sobre fundo claro (cabeçalho, site, documentos) |
| `svg/fecha11-horizontal-dark.svg` · `png/fecha11-horizontal-dark-1200.png` | Logo principal **FECHA 11+** sobre fundo escuro |
| `svg/fecha11-simbolo-light.svg` / `-dark.svg` · `png/fecha11-simbolo-{light,dark}-{512,1024}.png` | Símbolo sozinho (avatar, redes sociais) |
| `svg/fecha11-app-icon-limao.svg` / `-escuro.svg` · `png/fecha11-app-icon-{limao,escuro}-{1024,512,192,180}.png` | Ícone de app, quadrado sem cantos (as lojas aplicam a máscara). **1024** = App Store, **512** = Google Play, **192** = PWA, **180** = apple-touch-icon |
| `svg/fecha11-app-icon-*-arredondado.svg` · `png/fecha11-app-icon-*-arredondado-512.png` | Ícone com cantos arredondados (squircle), para contextos que **não** aplicam a própria máscara: apresentações, materiais, preview de manifest, alguns launchers Android |
| `svg/favicon.svg` · `png/favicon-{16,32,48}.png` · `favicon.ico` | Favicon. Versão simplificada **sem o selo "+"**, que não fica legível abaixo de 48px |

PNGs com fundo transparente (exceto os ícones de app, que têm fundo próprio). O vão branco ao redor do selo "+" é uma máscara: funciona sobre qualquer fundo.

**Para regerar:** os SVGs foram gerados por script a partir das cores da tabela de versões do `BRAND.md`; ao mudar uma cor, atualize o `BRAND.md` primeiro.

## Quando usar

A spec de fundação do front-end (`/web`) copia os arquivos relevantes para `/web/public` e referencia os ícones de app no `manifest.json` da PWA. Usar a versão **quadrada** (sem "arredondado") como fonte para o manifest nos campos que o próprio SO mascara (`"purpose": "any"`); usar a versão **arredondada** onde o manifest ou o contexto não aplica máscara (`"purpose": "maskable"` costuma preferir a quadrada com margem de segurança — ⚠ A DEFINIR: confirmar com o `manifest.json` real qual variante atende melhor ao requisito de `maskable`, na spec de fundação do front-end — dono: Bruno).

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| Especificação visual do logo | decidido | `BRAND.md`, aprovado por Bruno em 2026-12-05 | Define o que cada arquivo desta pasta contém | — |
| Arquivos reais (SVG/PNG/ICO) nesta pasta | decidido — presentes e verificados | Adicionados ao repositório em 2026-12-05 | Libera a spec de fundação do front-end para copiá-los a `/web/public` | — |
| Qual variante de ícone (quadrada vs. arredondada) usar em cada campo do manifest da PWA | A DEFINIR | Não decidido, não bloqueante | Resolvido na spec de fundação do front-end | Bruno |
