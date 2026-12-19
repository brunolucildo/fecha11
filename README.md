# Fecha11

**Faltou jogador? A gente fecha o time.**

Plataforma para descobrir, organizar e participar de partidas de futebol amador (futsal, society e campo), com três níveis de competitividade: recreativo, rachão e campeonato.

## Status

As specs `0001`–`0034` estão implementadas e mescladas na `main` (fundação, cadastro/login, perfil, criação/listagem/detalhe de partidas, reservas e lista de espera, recorrência, imagens, mapa interativo, notificações in-app/e-mail/push, avaliações, estatísticas, conquistas, grupos de amigos, chat da partida, mensagens diretas, controle de pagamento e assinatura do organizador). As specs `0035` e `0038` estão em PR; `0036` e `0037` estão implementadas em branches próprias (`feat/0036-layout-polish-390`, `feat/0037-profile-menu-implementation`), aguardando PR. A spec `0039` (adaptador Stripe) está implementada na branch `feat/0039-stripe-billing-adapter`. Índice completo em [`.specs/README.md`](.specs/README.md).

Atenção: a **assinatura do organizador fica desligada em produção** (`Billing:Provider=None`) até Bruno decidir ligá-la: o adaptador Stripe (spec `0039`) já está no código, mas ainda sem evidência em sandbox (roteiro em [`.docs/QA.md`](.docs/QA.md), aguarda a conta Stripe). Ver [`.docs/INFRASTRUCTURE.md`](.docs/INFRASTRUCTURE.md).

## Para agentes de código

Comece por [`.docs/AGENTS.md`](.docs/AGENTS.md) — é o índice que explica o que ler antes de trabalhar, as regras não negociáveis e o fluxo Spec Driven deste repositório.

## Stack

- **Front-end (`/web`):** Next.js, React, TypeScript, Tailwind CSS, shadcn/ui, MapLibre GL JS
- **Back-end (`/src`):** ASP.NET Core, C#, Entity Framework Core — monólito modular
- **Banco:** PostgreSQL + PostGIS (Supabase em produção; Docker local)
- **Autenticação:** ASP.NET Core Identity + JWT
- **Integrações:** Resend (e-mail), Google Maps (back-end), Supabase Storage (imagens), Web Push (VAPID)
- **Hospedagem:** Vercel (front) + Render (back) + Supabase (banco/storage) — free tier

Detalhes em [`.docs/ARCHITECTURE.md`](.docs/ARCHITECTURE.md).

## Como rodar localmente

```bash
docker compose up -d                       # Postgres + PostGIS (raiz)
cd src && dotnet run --project Api         # API em http://localhost:5047
cd web && npm install && npm run dev       # front em http://localhost:3000
```

Testes: `dotnet test Fecha11.slnx` (em `src/`), `npm run test` e `npm run test:e2e` (em `web/`). Pré-requisitos e gates em [`.docs/QA.md`](.docs/QA.md); variáveis e onde obter chaves em [`.docs/INFRASTRUCTURE.md`](.docs/INFRASTRUCTURE.md).

## Documentação

`.docs/` (documentos de referência) · `.specs/` (especificações) · `.plans/` (planos) · `.adrs/` (decisões arquiteturais).

## Licença

⚠ A DEFINIR — nenhuma licença foi escolhida ainda.
