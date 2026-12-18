# 0015 — Match image upload

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída (2026-12-18). Implementada em 2026-12-12; a foto do Google Places foi retirada em 2026-12-18 (ADR 0039) e Bruno verificou o upload e a remoção de capa na interface e deu a spec por encerrada.
> **Atualização de 2026-12-18:** por decisão de Bruno, a **foto do Google Places foi retirada do produto** (ADR 0039). A capa passa a vir só da imagem enviada pelo próprio usuário. R3 e R4 estão retirados e tudo o que abaixo cita Google Places, atribuição do Google ou teto de gasto da Places API é histórico e não vale mais.

- **Slug:** match-image-upload
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p1-mvp-completion-breakdown.md`; `.specs/0006-match-creation.md`; `.docs/INTEGRATIONS.md`, `.docs/BRAND.md` (PRD §3.12)

## 1. Escopo

### Dentro do escopo

- Upload de imagem própria para a capa da partida (Supabase Storage).
- Seleção de uma imagem de local via Google Places (quando o local corresponde a um estabelecimento conhecido pelo Google Maps).
- Fallback para a imagem de marca quando nenhuma das duas opções é usada (comportamento já existente de `0006`, mantido).
- Atribuição exigida pelos termos do Google Maps Platform ao usar imagem do Google Places.

### Fora do escopo

- Edição/recorte avançado de imagem (crop, filtros) — não pedido.
- Múltiplas imagens por partida (galeria) — PRD só pede uma imagem de capa.

## 2. Contexto

"Organizadores podem: fazer upload de imagens próprias; usar imagens de local disponíveis via integração com o Google Places" (PRD §3.12). `0006` já define o fallback de marca quando nenhuma imagem é fornecida; esta spec adiciona as duas fontes reais.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Organizador |
| Decisão ou ação que muda | Partida fica com uma imagem real em vez do fallback genérico, tornando-a mais reconhecível na listagem |
| Resultado esperado | Imagem de capa própria ou do local, respeitando os termos do Google Maps Platform |
| Métrica de sucesso | % de partidas com imagem própria/do local em vez do fallback |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Upload de imagem própria | Must | Given um arquivo de imagem válido (formato e tamanho dentro do limite), When o organizador faz upload ao criar/editar a partida, Then a imagem é salva no Supabase Storage e vira a capa |
| R2 | Validação de arquivo | Must | Given um arquivo inválido (formato não suportado, maior que o limite), When tentar upload, Then é recusado com mensagem clara do motivo |
| R3 | ~~Seleção de imagem do Google Places~~ | — | **Retirado (ADR 0039).** Não existe mais "Usar imagem do local". |
| R4 | ~~Sem correspondência no Google Places~~ | — | **Retirado (ADR 0039).** |
| R5 | Falha no upload | Must | Given uma falha de rede/Supabase durante o upload, When ocorrer, Then o organizador vê um erro claro e pode tentar de novo, sem perder os demais dados já preenchidos no formulário |
| R6 | Fallback mantido | Must | Given nenhuma imagem própria escolhida, Then a imagem de fallback da marca continua sendo usada (comportamento de `0006`, inalterado) |
| R7 | Trocar a imagem depois | Should | Given uma partida já criada, When o organizador quer trocar a imagem, Then consegue fazer isso a qualquer momento (upload novo ou remoção da capa) |

## 5. Fluxos e estados

- **Caminho feliz (upload):** organizador escolhe "enviar foto" → seleciona um arquivo válido → imagem salva e exibida como capa.
- **Caminho feliz (Google Places):** organizador escolhe "usar imagem do local" → sistema busca correspondência → organizador confirma a imagem sugerida.
- **Vazio:** nenhuma imagem escolhida ainda mostra o fallback como preview.
- **Carregando:** indicador durante o upload/busca no Google Places.
- **Erro:** arquivo inválido, falha de rede, sem correspondência no Google Places — mensagens específicas.
- **Sucesso parcial:** não se aplica — a imagem definida é atômica (uma capa de cada vez).
- **Cancelamento/retry:** organizador pode tentar o upload de novo após uma falha.

## 6. Acceptance Criteria

- [ ] Given um arquivo de imagem válido, When fazer upload, Then ele vira a capa da partida.
- [ ] Given um arquivo inválido, When tentar, Then é recusado com mensagem clara.
- [ ] Given um local com correspondência no Google Places, When escolher usar a imagem do local, Then ela aparece como capa, com atribuição visível.
- [ ] Given um local sem correspondência, When tentar usar imagem do local, Then o sistema informa e sugere alternativa.
- [ ] Given nenhuma imagem escolhida, Then a partida usa o fallback da marca.

## 7. O que fazer

1. Endpoint de upload (`POST /api/v1/matches/{id}/image`) gravando no Supabase Storage.
2. Integração com Google Places Photos API para buscar imagem do local (`INTEGRATIONS.md`).
3. Componente de UI com as duas opções (upload / usar imagem do local) + preview do fallback quando nenhuma é escolhida.
4. Atribuição visível conforme termos do Google Maps Platform, quando a imagem vier de lá.

## 8. O que não fazer

- Não implementar edição/recorte de imagem.
- Não implementar galeria de múltiplas imagens.
- Não usar imagem do Google Places sem a atribuição exigida pelos termos da plataforma.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Supabase Storage e Google Places precisam estar provisionados (`INTEGRATIONS.md` deixa cotas/chaves como passo manual) | Em teste automatizado, usar fake/stub dos dois (`TESTING.md`) |
| Risco | Termos de uso de imagens do Google Places têm restrições de armazenamento (cache por tempo limitado) | Seguir a política documentada em `BRAND.md`/PRD §3.12 ao implementar — não armazenar a imagem do Google além do que os termos permitem |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo upload válido/inválido, seleção de imagem do Google Places (com fake), e o fallback quando nada é escolhido.
- **Evidência esperada:** suíte de testes passando; imagem real aparecendo na listagem/detalhes após upload de verdade em ambiente de dev.
- **Comportamento observável:** card de partida mostra a imagem escolhida, não mais o fallback, quando uma foi definida.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Limite de tamanho/formato de arquivo de upload (premissa: até 5 MB, JPEG/PNG/WebP) | Baixo | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Terceira spec do épico `p1-mvp-completion` |
| 2026-12-05 | Auditada via `refine-spec`; sem achados que exigissem mudança nesta spec (a extensão de `0006` R7 foi registrada do lado de lá) | Checklist já estava satisfeito |
| 2026-12-18 | R3 e R4 retirados; R6 e R7 sem Google Places | Decisão de Bruno de retirar a foto do Google Places (ADR 0039) |
| 2026-12-18 | Status `concluída` | Bruno verificou na interface e encerrou a spec |
