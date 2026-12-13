# E2E (Playwright) — Fecha11

Testes de ponta a ponta das jornadas das specs `0001`–`0029` (cadastro, login,
partidas, reservas, notificações, chat, assinatura etc.), sempre com Playwright:
front → API real → banco real.

## Pré-requisito obrigatório

O Postgres local (Docker) precisa estar no ar **antes** de rodar os testes:

```bash
docker compose up -d   # na raiz do repositório
```

`playwright.config.ts` sobe os outros dois processos automaticamente via
`webServer` (array com duas entradas): `next dev` (front, porta 3000) e
`dotnet run` do `Fecha11.Api` (back, porta 5047). Nenhum dos dois sobe o
Postgres — só o Docker Compose faz isso.

## Rodando localmente

```bash
cd web
npx playwright test
```

Se o front ou o back já estiverem no ar (`reuseExistingServer: true` fora de
CI), o Playwright reaproveita os processos existentes em vez de subir novos.

## Porta do front (`E2E_WEB_PORT`)

Por padrão o front sobe na 3000. Se a 3000 estiver ocupada por outro processo
(que nunca deve ser encerrado nem reaproveitado: um servidor alheio invalida o
resultado), defina `E2E_WEB_PORT`:

```bash
E2E_WEB_PORT=3100 npx playwright test          # bash
$env:E2E_WEB_PORT = "3100"; npx playwright test  # PowerShell
```

A variável controla `use.baseURL`, `webServer[0].url`, o comando
`next dev -p <porta>`, `SITE_URL`/`FRONTEND_URL`/`NEXT_PUBLIC_API_URL` do front
e `FRONTEND_URL` do back (CORS e links de e-mail), além das origens usadas
nos specs. A API continua na 5047. Antes de rodar, confira que a porta da API
responde o Fecha11 (`/api/v1/health`).

## API do E2E e CI

`playwright.config.ts` sobe a API com `Billing__Provider=Fake`,
`Billing__WebhookSecret=e2e-webhook-secret` e `Billing__FreeActiveMatchLimit=50`
(os specs semeiam muitas partidas por organizador; o limite padrão é 3). O spec
`organizer-subscription.spec.ts` testa o limite com 50 e cancela as partidas que
criou em `afterAll`.

Cuidados conhecidos:

- Assinantes ativos deixados no banco aparecem como destaque e empurram cards na
  listagem; apague os dados de teste.
- A confirmação de e-mail pela UI pode falhar de forma intermitente com vários
  workers ("link de verificação inválido ou expirou"); use `--workers=1` para
  investigar.

## Mapa falso nos E2E (spec 0016)

`playwright.config.ts` define `NEXT_PUBLIC_MAPS_FAKE=1` no `webServer` do
front: a visão Mapa de `/explorar` usa um mapa falso (botões de pin em HTML),
porque o headless não garante WebGL nem rede de tiles. A flag só vale fora de
produção. A integração real com o MapLibre é verificada à mão (`QA.md`).

**Atenção:** um `next dev` já em execução **sem** essa variável é reaproveitado
(`reuseExistingServer`) e quebra `e2e/interactive-map.spec.ts` (aparece "O mapa
não está disponível neste ambiente"). Encerre esse servidor, ou suba-o com
`NEXT_PUBLIC_MAPS_FAKE=1`, antes de rodar a suíte.
