# 0038 — Link curto e página pública da partida

- **Status:** proposto
- **Data:** 2026-12-18

## Contexto

Hoje o link de uma partida (`/matches/<guid>`) exige login: quem recebe no WhatsApp cai numa tela de entrada sem saber do que se trata. A spec 0038 quer que o organizador divulgue a pelada com um link curto que mostre um resumo antes de criar conta. Isso abre uma exceção estreita à regra 1 de `BUSINESS.md` (detalhe da partida só para usuário com e-mail verificado), já aberta antes só pelo preview Open Graph (0009, ADR 0012) e pela listagem anônima (0031, ADR 0035).

## Decisão

- **Código de compartilhamento por partida:** `Match.ShareCode`, 8 símbolos aleatórios (`RandomNumberGenerator`) de um alfabeto de 31 caracteres sem ambíguos (`0 o 1 l i`), coluna `NOT NULL` com índice único. O organizador pode gerar um novo código (`POST /api/v1/matches/{id}/share-code/regenerate`, só dele; o antigo passa a responder `404`), com policy por usuário `ShareCodeRegeneration` (`RateLimiting:ShareCodeRegeneration:PermitLimit`, padrão 10/min). Colisão no índice único é tratada por nova tentativa (por isso o módulo Matches referencia `Npgsql`, para ler o `SqlState`). Migration `AddMatchShareCode` preenche as partidas existentes com códigos aleatórios; o `Down` remove a coluna e **perde os códigos já divulgados**.
- **Página pública `/p/<código>`** no front, alimentada por `GET /api/v1/matches/share/{code}?occurrenceId=` (anônima, `[AllowAnonymous]`).
- **Projeção restrita** (18 chaves): ids da partida/ocorrência, nome, categoria, nível, início/fim, gratuidade, preço, capacidade, vagas disponíveis, capa, nota agregada do organizador, **bairro, cidade e UF**, status da ocorrência e próxima ocorrência. Nunca descrição, rua, número, CEP, coordenadas, organizador (id ou nome), participantes, contagens de confirmados/externas, vagas pré-preenchidas nem o código.
- **`404` uniforme** para código mal formado, inexistente e de partida cancelada (corpo idêntico ao do preview); token inválido é ignorado (responde como anônimo).
- **Rate limit** por IP, política `PublicShare` (`RateLimiting:PublicShare:PermitLimit`, padrão 300/min).
- **Logado:** a página `/p/<código>` lê só a **presença** do cookie `fecha11_refresh` (nunca o valor) e redireciona ao detalhe com esqueleto; `/p` não é rota protegida no `proxy.ts`. Sem cookie novo e sem `Set-Cookie` na resposta.
- **Exceção à regra 1 de `BUSINESS.md`:** decisão do responsável de 2026-12-14 (incluir bairro, cidade e UF na página pública). **Aceite formal de Bruno pendente**; esta ADR segue `proposto` até lá.

## Alternativas consideradas

| Alternativa                                        | Prós                            | Contras                                                                                 | Por que não                                                           |
| -------------------------------------------------- | ------------------------------- | --------------------------------------------------------------------------------------- | --------------------------------------------------------------------- |
| Manter login primeiro                              | Nenhuma superfície pública nova | Quem recebe o link não vê nada; conversão baixa; o link no WhatsApp não tem prévia útil | Contraria o objetivo da spec                                          |
| Domínio curto dedicado                             | Link ainda menor                | Domínio, DNS e TLS novos; custo e operação extras                                       | `/p/<código>` já é curto o bastante; fica como evolução               |
| Código por data (ocorrência) em vez de por partida | Link aponta uma data exata      | Série gera dezenas de códigos; o organizador teria de gerenciar um por data             | Um código por partida + `?occurrenceId=` opcional cobre os dois casos |

## Consequências

- Positivas: o convite mostra o resumo da pelada sem conta; o organizador pode invalidar o link; sem id sequencial nem rua/coordenada expostos.
- Negativas: superfície pública nova (bairro/cidade/UF a quem tem o link); raspagem por tentativa de códigos é limitada pelo espaço (31^8) e pelo limite por IP, não eliminada.
- Prévias do link (WhatsApp, Telegram, buscadores) ficam em **caches de terceiros** que não dá para invalidar; trocar o código não apaga o que já foi copiado.
- O front cacheia a chamada (`cacheLife('minutes')`): em queda da API a página pode servir dados antigos até o fim dessa janela.
- O servidor do Next chama a API de um IP só, então muitas visitas distintas **dividem a cota de 300/min**; validar o formato do código antes de chamar a API reduz o gasto, mas não elimina o risco de esgotá-la.
- O rewrite do Next expõe a rota da API ao navegador (a rota é pública de qualquer forma).
- Impacto: `Match`, migration `AddMatchShareCode`, `GetSharedMatchUseCase`, `MatchesController`, `RateLimiterPolicyNames`, `Program.cs`, `SECURITY.md`, `API.md`, `DATA.md`, `INFRASTRUCTURE.md`, `BUSINESS.md`, `ARCHITECTURE.md`.

## Riscos

- Aceite pendente de Bruno para a exceção à regra 1 e para bairro/cidade/UF públicos.
- Esgotar a cota compartilhada do IP do servidor do Next (mitigação em `SECURITY.md`).
