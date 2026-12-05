# 0002 — Autenticação: ASP.NET Core Identity, só e-mail/senha

- **Status:** aceito
- **Data:** 2026-12-04

## Contexto

Só usuários com e-mail verificado podem acessar as funcionalidades principais da plataforma (regra de produto, `BUSINESS.md`). O back-end já é ASP.NET Core, o que torna o Identity a opção nativa.

## Decisão

Usar ASP.NET Core Identity para registro, login, verificação obrigatória de e-mail, recuperação e troca de senha. Sem login social (Google/Facebook/Apple) no MVP.

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| ASP.NET Core Identity | Nativo do framework já escolhido, sem custo, sem dependência externa | Requer implementar fluxo de e-mail de verificação manualmente (via Resend) | — |
| Provedor externo (ex.: Auth0, Supabase Auth) | Fluxos prontos (incluindo social login) | Orçamento zero e já usamos Supabase só para Postgres+Storage; adicionar o Auth dele junto ao ASP.NET Identity duplicaria responsabilidade | Dependência extra sem necessidade confirmada no MVP |

Login social foi considerado e explicitamente adiado pelo responsável para depois do MVP.

## Consequências

- **Positivas:** sem custo adicional, sem dependência de terceiro para autenticação, controle total do fluxo de verificação.
- **Negativas:** sem login social no MVP — se isso for pedido por usuários reais, é um trabalho adicional a especificar depois.
- **Impacto em código, operação e time:** e-mails de verificação e recuperação de senha são enviados via Resend; nenhum provedor de identidade externo a gerenciar.
