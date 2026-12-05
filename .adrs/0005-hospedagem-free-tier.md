# 0005 — Hospedagem 100% free tier: Vercel + Render + Supabase

- **Status:** aceito
- **Data:** 2026-12-04

## Contexto

O responsável declarou não ter orçamento para infraestrutura paga. É preciso hospedar um front-end Next.js, um back-end ASP.NET Core (incluindo jobs Hangfire) e um banco PostgreSQL com PostGIS e storage de imagens, tudo sem custo recorrente no MVP.

## Decisão

- **Front-end:** Vercel (free tier, nativo para Next.js, preview automático por PR).
- **Back-end:** Render free tier (hiberna após inatividade; aceitável para o estágio do MVP).
- **Banco + Storage:** Supabase (Postgres com PostGIS + Storage S3-compatível, tudo no mesmo free tier).
- **E-mail transacional:** Resend (free tier).
- **Jobs em background:** Hangfire rodando dentro do próprio processo ASP.NET Core, usando o Postgres existente como storage — sem serviço adicional.

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| Vercel + Render + Supabase (escolhida) | Cada peça tem free tier real e conhecido; Supabase unifica banco e storage | Render free tier hiberna após inatividade (latência no primeiro acesso) | Aceitável para o estágio do MVP; sem orçamento para alternativa |
| Azure (App Service F1 + Postgres Flexible Server) | Tudo num só provedor, afinidade com .NET | Tier gratuito (F1) tem limitações reais (sem SSL customizado, CPU limitada, hibernação) que podem incomodar antes do MVP terminar | Combinação escolhida oferece melhor equilíbrio de limites para o caso de uso |
| Neon (Postgres) + storage separado (ex.: Cloudflare R2) | Neon tem branching útil para testes | Mais uma peça para integrar e manter (storage separado) | Supabase já resolve banco + storage juntos, com menos partes móveis |

## Consequências

- **Positivas:** custo zero de infraestrutura no MVP; stack validada e comum para esse perfil de projeto.
- **Negativas:** Render free tier hiberna após inatividade, podendo gerar uma primeira resposta lenta; sem meta formal de SLA (decisão explícita, ver `QA.md`/`INFRASTRUCTURE.md`); políticas de free tier podem mudar, exigindo revisão futura.
- **Impacto em código, operação e time:** variáveis de ambiente apontam para os serviços gerenciados (sem segredos commitados); deploy automático a cada merge na branch padrão, rollback por revert de commit.
