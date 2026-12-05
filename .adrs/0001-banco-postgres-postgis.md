# 0001 — Banco de dados: PostgreSQL com PostGIS

- **Status:** aceito
- **Data:** 2026-12-04

## Contexto

O Fecha11 precisa de descoberta de partidas por proximidade geográfica (raio configurável, distância, ordenação por "mais perto"), além de armazenamento relacional comum (usuários, partidas, reservas). O PRD já sugeria PostgreSQL + PostGIS como stack recomendada.

## Decisão

Usar PostgreSQL como banco relacional único, com a extensão PostGIS para consultas geográficas (distância, raio de busca).

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| PostgreSQL + PostGIS | Suporte geográfico maduro, open source, free tier disponível (Supabase) | Nenhuma relevante para o escopo | — |
| Banco de documentos (ex.: MongoDB) | Flexível para schema | Suporte geográfico menos maduro para o tipo de consulta necessária; menos natural para dados fortemente relacionais (reservas, capacidade transacional) | Reservas exigem consistência transacional forte |
| Relacional sem suporte geográfico nativo (ex.: MySQL puro) | Mais simples | Exigiria cálculo de distância na aplicação ou extensão externa | PostGIS já resolve isso nativamente |

Não avaliadas outras alternativas além das listadas.

## Consequências

- **Positivas:** consultas de proximidade eficientes e nativas; consistência transacional forte para o domínio de reservas/capacidade.
- **Negativas:** acopla a infraestrutura a um provedor que ofereça PostGIS no free tier (Supabase confirmado).
- **Impacto em código, operação e time:** todas as consultas de descoberta usam funções PostGIS; migrations precisam habilitar a extensão `postgis` na criação do banco.
