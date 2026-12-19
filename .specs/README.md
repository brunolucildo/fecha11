# Specs

Especificações de funcionalidade, uma por arquivo.

**Padrão de nome:** `NNNN-slug.md` (numeração sequencial, `kebab-case`), ex.: `0001-cadastro-de-usuario.md`.

Toda spec parte de `_template.md` (criado na Fase 4 do fluxo Spec Driven) e é gerada pelas skills `create-spec`, `refine-spec`, `feature-concept` ou `breakdown-specs`. Ver `.docs/RULES.md`, seção 3.

## Índice

As specs 0001–0039 estão implementadas e mescladas na `main` (na 0036, R3 e R4 passaram para a 0037). **Evidência dos critérios de aceite:** a evidência de cada spec concluída vive no plano correspondente (`.plans/NNNN-*-plan.md`, seção "Critério de pronto"); os checkboxes de critérios de aceite das specs antigas (anteriores à 0036) **não foram marcados retroativamente**. Mapas de épico: [P0](../.plans/p0-core-mvp-breakdown.md), [P1](../.plans/p1-mvp-completion-breakdown.md), [P2](../.plans/p2-future-breakdown.md). A spec 0039 (adaptador Stripe) está implementada no código; a evidência em sandbox (R9) aguarda a conta Stripe e a assinatura segue desligada em produção.

| #    | Spec                                                                                                            | Plano                                                                      |
| ---- | --------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------- |
| 0001 | [0001 — Project foundation](0001-project-foundation.md)                                                         | [plano](../.plans/0001-project-foundation-plan.md)                         |
| 0002 | [0002 — User registration & email verification](0002-user-registration-email-verification.md)                   | [plano](../.plans/0002-user-registration-email-verification-plan.md)       |
| 0003 | [0003 — Login, session & protected routes](0003-login-session-protected-routes.md)                              | [plano](../.plans/0003-login-session-protected-routes-plan.md)             |
| 0004 | [0004 — Password recovery & change](0004-password-recovery-change.md)                                           | [plano](../.plans/0004-password-recovery-change-plan.md)                   |
| 0005 | [0005 — User profile & preferences](0005-user-profile-preferences.md)                                           | [plano](../.plans/0005-user-profile-preferences-plan.md)                   |
| 0006 | [0006 — Match creation (single occurrence)](0006-match-creation.md)                                             | [plano](../.plans/0006-match-creation-plan.md)                             |
| 0007 | [0007 — Match listing](0007-match-listing.md)                                                                   | [plano](../.plans/0007-match-listing-plan.md)                              |
| 0008 | [0008 — Location-based discovery & filters](0008-location-discovery-filters.md)                                 | [plano](../.plans/0008-location-discovery-filters-plan.md)                 |
| 0009 | [0009 — Match details page](0009-match-details.md)                                                              | [plano](../.plans/0009-match-details-plan.md)                              |
| 0010 | [0010 — Reservation request, automatic approval & capacity](0010-reservation-request-auto-approval-capacity.md) | [plano](../.plans/0010-reservation-request-auto-approval-capacity-plan.md) |
| 0011 | [0011 — Manual review, cancellation & removal of reservations](0011-reservation-manual-review-cancellation.md)  | [plano](../.plans/0011-reservation-manual-review-cancellation-plan.md)     |
| 0012 | [0012 — My Matches](0012-my-matches.md)                                                                         | [plano](../.plans/0012-my-matches-plan.md)                                 |
| 0013 | [0013 — Match recurrence creation](0013-match-recurrence-creation.md)                                           | [plano](../.plans/0013-match-recurrence-creation-plan.md)                  |
| 0014 | [0014 — Edit/cancel a single occurrence vs. the whole series](0014-match-occurrence-independent-editing.md)     | [plano](../.plans/0014-match-occurrence-independent-editing-plan.md)       |
| 0015 | [0015 — Match image upload](0015-match-image-upload.md)                                                         | [plano](../.plans/0015-match-image-upload-plan.md)                         |
| 0016 | [0016 — Interactive map](0016-interactive-map.md)                                                               | [plano](../.plans/0016-interactive-map-plan.md)                            |
| 0017 | [0017 — Match waitlist](0017-match-waitlist.md)                                                                 | [plano](../.plans/0017-match-waitlist-plan.md)                             |
| 0018 | [0018 — In-app notifications](0018-in-app-notifications.md)                                                     | [plano](../.plans/0018-in-app-notifications-plan.md)                       |
| 0019 | [0019 — Email notifications](0019-email-notifications.md)                                                       | [plano](../.plans/0019-email-notifications-plan.md)                        |
| 0020 | [0020 — Push notifications](0020-push-notifications.md)                                                         | [plano](../.plans/0020-push-notifications-plan.md)                         |
| 0021 | [0021 — Match & organizer reviews](0021-match-organizer-reviews.md)                                             | [plano](../.plans/0021-match-organizer-reviews-plan.md)                    |
| 0022 | [0022 — Player statistics](0022-player-statistics.md)                                                           | [plano](../.plans/0022-player-statistics-plan.md)                          |
| 0023 | [0023 — Achievement badges](0023-achievement-badges.md)                                                         | [plano](../.plans/0023-achievement-badges-plan.md)                         |
| 0024 | [0024 — Friend groups: create & manage](0024-friend-groups-manage.md)                                           | [plano](../.plans/0024-friend-groups-manage-plan.md)                       |
| 0025 | [0025 — Friend groups: match integration](0025-friend-groups-match-integration.md)                              | [plano](../.plans/0025-friend-groups-match-integration-plan.md)            |
| 0026 | [0026 — Match group chat](0026-match-group-chat.md)                                                             | [plano](../.plans/0026-match-group-chat-plan.md)                           |
| 0027 | [0027 — Direct messages](0027-direct-messages.md)                                                               | [plano](../.plans/0027-direct-messages-plan.md)                            |
| 0028 | [0028 — Match payment tracking](0028-match-payment-tracking.md)                                                 | [plano](../.plans/0028-match-payment-tracking-plan.md)                     |
| 0029 | [0029 — Organizer subscription plans](0029-organizer-subscription-plans.md)                                     | [plano](../.plans/0029-organizer-subscription-plans-plan.md)               |
| 0030 | [0030 — Global navigation & home](0030-global-navigation-home.md)                                               | [plano](../.plans/0030-global-navigation-home-plan.md)                     |
| 0031 | [0031 — Public explore](0031-public-explore.md)                                                                 | [plano](../.plans/0031-public-explore-plan.md)                             |
| 0032 | [0032 — UI redesign](0032-ui-redesign.md)                                                                       | [plano](../.plans/0032-ui-redesign-plan.md)                                |
| 0033 | [0033 — Prefilled slots](0033-prefilled-slots.md)                                                               | [plano](../.plans/0033-prefilled-slots-plan.md)                            |
| 0034 | [0034 — Profile photo](0034-profile-photo.md)                                                                   | [plano](../.plans/0034-profile-photo-plan.md)                              |
| 0035 | [0035 — Edit start and duration](0035-edit-start-and-duration.md)                                               | [plano](../.plans/0035-edit-start-and-duration-plan.md)                    |
| 0036 | [0036 — Layout polish at 390 px](0036-layout-polish-390.md)                                                     | [plano](../.plans/0036-layout-polish-390-plan.md)                          |
| 0037 | [0037 — Profile menu sections](0037-profile-menu-sections.md)                                                   | [plano](../.plans/0037-profile-menu-sections-plan.md) — concluído          |
| 0038 | [0038 — Shareable match link](0038-shareable-match-link.md)                                                     | [plano](../.plans/0038-shareable-match-link-plan.md)                       |
| 0039 | [0039 — Stripe billing adapter](0039-stripe-billing-adapter.md)                                                 | [plano](../.plans/0039-stripe-billing-adapter-plan.md)                     |
