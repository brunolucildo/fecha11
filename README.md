# Fecha11

**Faltou jogador? A gente fecha o time.**

Plataforma para descobrir, organizar e participar de partidas de futebol amador (futsal, society e campo), com três níveis de competitividade: recreativo, rachão e campeonato.

## Status

Projeto em fase de documentação — nenhum código foi implementado ainda. Toda a arquitetura, regras de negócio e processo de desenvolvimento estão em [`.docs/`](.docs/AGENTS.md).

## Para agentes de código

Comece por [`.docs/AGENTS.md`](.docs/AGENTS.md) — é o índice que explica o que ler antes de trabalhar, as regras não negociáveis e o fluxo Spec Driven deste repositório.

## Stack planejada

- **Front-end:** Next.js, React, TypeScript, Tailwind CSS, shadcn/ui
- **Back-end:** ASP.NET Core, C#, Entity Framework Core
- **Banco:** PostgreSQL + PostGIS (via Supabase)
- **Autenticação:** ASP.NET Core Identity
- **Hospedagem:** Vercel (front) + Render (back) + Supabase (banco/storage) — tudo em free tier

Detalhes completos em [`.docs/ARCHITECTURE.md`](.docs/ARCHITECTURE.md).

## Licença

⚠ A DEFINIR — nenhuma licença foi escolhida ainda.
