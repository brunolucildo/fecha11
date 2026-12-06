# E2E (Playwright) — Fecha11

Primeiro teste E2E do projeto (Fatia 3, `.plans/0001-project-foundation-plan.md`):
caminho feliz da página de health-check (`/health`), front → API real → banco real.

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

## Pensando na Fatia 4 (CI)

Em CI, o workflow vai subir um service container `postgis/postgis` antes do
job chamar `npx playwright test` — nesse momento o Postgres já está pronto, e
o array `webServer` só precisa subir front e back, exatamente como já está
configurado aqui.
