# Integrações — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** alvo (projeto novo: nada implementado)
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04

## Google Maps Platform

- **Propósito:** geocodificação de endereço, busca manual de local (quando a localização por GPS é negada), consultas de distância/raio (junto com PostGIS), imagens de local via Google Places para a capa da partida quando o organizador não envia uma própria.
- **Autenticação:** chave de API (variável de ambiente, nunca commitada).
- **Limites:** ⚠ A DEFINIR: cota de requisições do plano gratuito/pago do Google Maps Platform — impacto: afeta o volume de buscas suportado — dono: Bruno, a confirmar ao provisionar a chave.
- **Timeout/retry:** ⚠ A DEFINIR — dono: Bruno, a decidir na spec de descoberta/localização.
- **Idempotência:** geocodificação é uma consulta, sem efeito colateral — idempotente por natureza.
- **Falha e fallback:** se a API falhar, a busca por localização cai para busca manual por cidade/bairro/endereço digitado (já é um caminho do produto, PRD §3.5); se não houver imagem do Google Places disponível, usar imagem de fallback da marca (PRD §3.12).
- **Dados trocados e PII:** endereço buscado (do organizador, ao criar a partida) é enviado ao Google para geocodificação. Respeitar os termos do Google Maps Platform quanto a atribuição e políticas de armazenamento de imagem (PRD §3.12).
- **Dono:** Bruno.

## Resend

- **Propósito:** e-mail transacional — verificação de e-mail, recuperação de senha, notificações (reserva recebida/aprovada/rejeitada/cancelada, partida atualizada/cancelada, lembrete de partida, vaga de lista de espera disponível).
- **Autenticação:** chave de API (variável de ambiente `RESEND_API_KEY`, sem seção aninhada).
- **Limites:** free tier do Resend — ⚠ A DEFINIR: limite exato de envios/mês — impacto: pode exigir upgrade se o volume de notificações crescer — dono: Bruno, a confirmar ao provisionar a conta.
- **Timeout/retry:** envio de e-mail é assíncrono via Hangfire (storage Postgres, `Hangfire.PostgreSql`); falha de envio é reenfileirada automaticamente, `[AutomaticRetry(Attempts = 3)]` (decidido na spec `0002-user-registration-email-verification`, aplicado primeiro ao e-mail de verificação — vale como padrão para as demais notificações transacionais, salvo exceção registrada por spec futura).
- **Idempotência:** cada job de notificação é identificado pelo evento que o originou, para não duplicar e-mail em caso de retry.
- **Ambiente de desenvolvimento/testes (`Development`):** sem `RESEND_API_KEY` provisionada, um sender fake em memória substitui o `ResendVerificationEmailSender` (`IVerificationEmailSender`, módulo Identity) — guarda o último "e-mail enviado" por destinatário e o expõe via `GET /api/v1/dev/last-email?to=` (minimal API mapeada só em `Development`, nunca em produção). **Fora de `Development`, a ausência de `RESEND_API_KEY` faz o host falhar ao subir** (fail-fast) — nunca degrada silenciosamente para um envio que não funciona. Ver `.adrs/0008-identity-e-persistencia-entre-modulos.md`.
- **Falha e fallback:** notificação in-app não depende do e-mail — se o e-mail falhar, a notificação in-app ainda existe (dois canais independentes, PRD §3.14).
- **Dados trocados e PII:** e-mail do destinatário, nome de exibição, conteúdo da notificação (nunca dados sensíveis como endereço completo).
- **Dono:** Bruno.

## Supabase Storage

- **Propósito:** upload e armazenamento de imagens de capa de partida enviadas pelo organizador (S3-compatível).
- **Autenticação:** chave de serviço do Supabase (variável de ambiente).
- **Limites:** free tier do Supabase — ⚠ A DEFINIR: limite de armazenamento/transferência — impacto: pode exigir upgrade com volume real de imagens — dono: Bruno, a confirmar ao provisionar o projeto Supabase.
- **Timeout/retry:** ⚠ A DEFINIR — dono: Bruno, spec de upload de imagens (P1).
- **Idempotência:** upload gera um identificador único por imagem; reenvio não sobrescreve silenciosamente uma imagem existente sem o usuário escolher substituir.
- **Falha e fallback:** se não houver imagem (nem própria, nem do Google Places), usar imagem de fallback da marca (PRD §3.12).
- **Dados trocados e PII:** só a imagem em si; nenhum dado pessoal estruturado trafega nessa integração.
- **Dono:** Bruno.

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| As 3 integrações (Google Maps, Resend, Supabase Storage) | decidido | PRD + rodadas de stack, 2026-12-04 | Define as specs de descoberta, notificações e upload de imagens | — |
| Cotas/limites exatos de cada provedor free tier | A DEFINIR | Dependem do provisionamento real | Pode afetar volume suportado antes de upgrade | Bruno |
| Política de timeout/retry por integração | parcialmente decidido | Resend: `[AutomaticRetry(Attempts = 3)]` via Hangfire, decidido na spec `0002-user-registration-email-verification`. Google Maps e Supabase Storage: A DEFINIR | Detalhar Maps/Supabase nas specs de cada integração (P1) | Bruno |
