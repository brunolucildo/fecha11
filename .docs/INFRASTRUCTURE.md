# Infraestrutura — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** alvo (projeto novo: nada implementado)
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04

## Ambientes

Dois ambientes (decidido, dado o orçamento zero): **Local** e **Produção** — sem staging dedicado. Validação acontece localmente e via preview automático por PR (Vercel gera preview do front-end a cada PR).

| Ambiente | Front-end | Back-end | Banco/Storage |
|---|---|---|---|
| Local | `next dev` | `dotnet run` | Postgres local ou projeto Supabase de desenvolvimento (⚠ A DEFINIR qual — dono: Bruno, spec de fundação) |
| Produção | Vercel | Render (free tier) | Supabase (Postgres + PostGIS + Storage) |

## Pipeline de CI/CD

- Todo PR roda os gates obrigatórios de `QA.md` (lint, build, testes unitários/integração, verificação de arquitetura) antes de poder ser mesclado.
- Playwright roda nas jornadas críticas antes do deploy em produção.
- **Deploy automático** a cada merge na branch padrão (`main`); **rollback** por revert do commit, deixando o CI reimplantar (decidido, rodada de qualidade/operação).
- ⚠ A DEFINIR: ferramenta de CI exata (GitHub Actions é o caminho natural, dado GitHub como host — a confirmar na spec de fundação) — dono: Bruno.

## Infra como código

⚠ A DEFINIR: se haverá algum arquivo de infraestrutura como código (ex.: `render.yaml`, `vercel.json`) versionado no repositório — impacto: baixo, resolvido na spec de fundação — dono: Bruno.

## Variáveis de ambiente (nomes e propósito, sem valores)

| Variável | Propósito |
|---|---|
| `DATABASE_URL` (ou equivalente do Supabase) | Connection string do PostgreSQL |
| `SUPABASE_STORAGE_KEY` | Chave de serviço do Supabase Storage |
| `GOOGLE_MAPS_API_KEY` | Chave da Google Maps Platform |
| `RESEND_API_KEY` | Chave de API do Resend |
| `IDENTITY_*` (⚠ A DEFINIR nomes exatos) | Configuração do ASP.NET Core Identity (ex.: chave de assinatura de cookie/token) |

Nenhum valor real aparece neste documento nem é commitado (ver `SECURITY.md`).

## Portas e serviços

⚠ A DEFINIR: portas locais de desenvolvimento (front-end/back-end) — impacto: nenhum agora — dono: Bruno, spec de fundação.

## Backup e rollback

- **Rollback de aplicação:** revert do commit + redeploy automático (acima).
- **Backup de banco:** ⚠ A DEFINIR — depende da política de backup do plano Supabase usado — dono: Bruno, a confirmar ao provisionar o projeto.

## Custos conhecidos

Todos os serviços (Vercel, Render, Supabase, Resend) operam em **free tier** no MVP (decidido, orçamento zero). Limitação conhecida: Render free tier hiberna após inatividade, podendo gerar uma primeira resposta lenta — aceito conscientemente para o estágio do MVP (ver `ADR 0005`).

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| Dois ambientes (Local + Produção, sem staging) | decidido | Rodada de qualidade/operação, 2026-12-04 | Define o pipeline de CI/CD | — |
| Deploy automático + rollback por revert | decidido | Rodada de qualidade/operação, 2026-12-04 | Define a operação do dia a dia | — |
| Tudo em free tier (Vercel + Render + Supabase + Resend) | decidido | ADR 0005 | Custos zero no MVP, com a limitação de hibernação do Render | — |
| Ferramenta de CI exata | A DEFINIR | Não decidido | Resolvido na spec de fundação | Bruno |
| Infra como código (arquivos versionados) | A DEFINIR | Não decidido, não bloqueante | Baixo | Bruno |
| Política de backup do banco | A DEFINIR | Depende do plano Supabase | Médio, revisitar antes de usuários reais | Bruno |
