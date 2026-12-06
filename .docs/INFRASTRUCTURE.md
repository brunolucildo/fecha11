# Infraestrutura — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** alvo (projeto novo: nada implementado)
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04

## Ambientes

Dois ambientes (decidido, dado o orçamento zero): **Local** e **Produção** — sem staging dedicado. Validação acontece localmente e via preview automático por PR (Vercel gera preview do front-end a cada PR).

| Ambiente | Front-end | Back-end | Banco/Storage |
|---|---|---|---|
| Local | `next dev` (porta `3000`) | `dotnet run --project src/Api` (perfil `http`, porta `5047`) | Postgres + PostGIS local via Docker (`docker-compose.yml` na raiz do repositório), resolvido na spec de fundação |
| Produção | Vercel | Render (free tier) | Supabase (Postgres + PostGIS + Storage) |

## Pipeline de CI/CD

- Todo PR roda os gates obrigatórios de `QA.md` (lint, build, testes unitários/integração, verificação de arquitetura) antes de poder ser mesclado.
- Playwright roda nas jornadas críticas antes do deploy em produção.
- **Deploy automático** a cada merge na branch padrão (`main`); **rollback** por revert do commit, deixando o CI reimplantar (decidido, rodada de qualidade/operação).
- Ferramenta de CI: **GitHub Actions** (decidido, resolvido na spec de fundação — workflow real em `.github/workflows/ci.yml`, ver `QA.md`).

## Infra como código

⚠ A DEFINIR: se haverá algum arquivo de infraestrutura como código (ex.: `render.yaml`, `vercel.json`) versionado no repositório — impacto: baixo, resolvido na spec de fundação — dono: Bruno.

## Variáveis de ambiente (nomes e propósito, sem valores)

| Variável | Propósito |
|---|---|
| `ConnectionStrings__Fecha11Db` (back-end; localmente via `dotnet user-secrets set "ConnectionStrings:Fecha11Db" "..."`, ver `QA.md`) | Connection string do PostgreSQL |
| `NEXT_PUBLIC_API_URL` (front-end) | URL base da API (back-end) consumida pelo front-end |
| `SUPABASE_STORAGE_KEY` | Chave de serviço do Supabase Storage |
| `GOOGLE_MAPS_API_KEY` | Chave da Google Maps Platform |
| `RESEND_API_KEY` | Chave de API do Resend — usada pelo `ResendVerificationEmailSender` (módulo Identity). Fail-closed: fora de `Development`, ausente/vazia impede o host de subir (spec 0002, Fatia 2) |
| `FRONTEND_URL` (back-end; default `http://localhost:3000` em dev) | URL do front-end usada para montar o link de confirmação de e-mail enviado pelo `SendVerificationEmailJob` (ex.: `{FRONTEND_URL}/confirmar-email?...`) |
| `Hangfire:StartServer` (back-end; bool, default `true`) | Liga/desliga o servidor de polling do Hangfire no processo da API — `false` só nos testes de integração (`WebApplicationFactory`), para não deixar o servidor fazendo polling no Postgres durante a suíte |
| `IDENTITY_*` (⚠ A DEFINIR nomes exatos) | Configuração do ASP.NET Core Identity (ex.: chave de assinatura de cookie/token) |

Nenhum valor real aparece neste documento nem é commitado (ver `SECURITY.md`).

## Portas e serviços

Resolvido na spec de fundação:

- Front-end: `3000` (`next dev`).
- Back-end: `5047` (`dotnet run --project src/Api`, perfil `http` de `launchSettings.json`; perfil `https` também disponível, em `7071`).
- Banco: `5432` (Postgres+PostGIS local via Docker, `docker-compose.yml` na raiz).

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
| Ferramenta de CI exata (GitHub Actions) | decidido | Spec de fundação, Fatia 4 (CI), 2026-12-05 | Gates 1–6 rodando em `.github/workflows/ci.yml` (ver `QA.md`) | — |
| Banco local de desenvolvimento (Postgres+PostGIS via Docker) | decidido | Spec de fundação, Fatia 2, 2026-12-05 | `docker-compose.yml` na raiz; porta `5432` | — |
| Portas locais (front `3000`, back `5047`) | decidido | Spec de fundação, Fatia 1/2, 2026-12-05 | Confirmado em `package.json`/`launchSettings.json` | — |
| Infra como código (arquivos versionados) | A DEFINIR | Não decidido, não bloqueante | Baixo | Bruno |
| Política de backup do banco | A DEFINIR | Depende do plano Supabase | Médio, revisitar antes de usuários reais | Bruno |
