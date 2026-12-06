/**
 * Helper compartilhado de acesso à API (extraído de `app/health/page.tsx`,
 * Fatia 4, `.plans/0002-user-registration-email-verification-plan.md`), para
 * não duplicar a leitura de `NEXT_PUBLIC_API_URL` entre as telas de
 * cadastro/verificação/confirmação de e-mail e o health-check.
 */

// Porta real do `Fecha11.Api` em desenvolvimento local (`src/Api/Properties/launchSettings.json`,
// perfil "http"). Sobrescrita em produção via `NEXT_PUBLIC_API_URL` (ver `.env.local.example`).
const DEFAULT_API_URL = "http://localhost:5047";

export function getApiUrl() {
  return process.env.NEXT_PUBLIC_API_URL ?? DEFAULT_API_URL;
}
