# Fecha11 — Front-end (`/web`)

Next.js (App Router) + React + TypeScript + Tailwind CSS. Convenções em [`../.docs/DEVELOPMENT.md`](../.docs/DEVELOPMENT.md); design em [`../.docs/DESIGN.md`](../.docs/DESIGN.md) e [`../.docs/DESIGN_SYSTEM.md`](../.docs/DESIGN_SYSTEM.md).

## Comandos

```bash
npm install
npm run dev        # http://localhost:3000
npm run build      # build de produção (gate 3)
npm run lint       # ESLint (gate 1)
npm run test       # Vitest (gate 6; não inclui e2e/)
npm run test:e2e   # Playwright (ver e2e/README.md)
```

A API precisa estar no ar (`dotnet run --project Api`, em `src/`, porta 5047) e o Postgres local via `docker compose up -d`.

## Variáveis de ambiente

`NEXT_PUBLIC_API_URL`, `API_ORIGIN`, `SITE_URL`, `NEXT_PUBLIC_MAP_STYLE_URL`, `NEXT_PUBLIC_MAP_STYLE_URL_DARK`, `NEXT_PUBLIC_MAPS_FAKE` (só testes). Descrição completa e onde obter cada valor: [`../.docs/INFRASTRUCTURE.md`](../.docs/INFRASTRUCTURE.md).

## Estrutura

- `app/` — rotas (App Router), uma pasta por tela
- `components/` — componentes de domínio; `components/ui/` — primitivos
- `lib/` — clientes da API, tipos e utilitários
- `tests/` — testes unitários (Vitest)
- `e2e/` — testes de ponta a ponta (Playwright)
- `proxy.ts` — proteção de rotas autenticadas
- `next.config.ts` — rewrites para a API
- `scripts/copy-maplibre-worker.mjs` — copia o worker do MapLibre para `public/`
