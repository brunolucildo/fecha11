/**
 * Wrapper fino sobre `navigator.geolocation` (spec 0008,
 * `.plans/0008-location-discovery-filters-plan.md`, Fatia 2a, R1/R2/R13).
 *
 * `getCurrentLocation` nunca rejeita — sempre resolve para um resultado
 * discriminado (`granted`/`denied`/`unavailable`), para que o chamador nunca
 * precise de `try/catch` nem trate "sem localização" como um erro de tela
 * (R2/R13: permissão negada ou API indisponível é um caminho esperado, não
 * uma falha). `navigator.geolocation` ausente (SSR, navegador sem suporte)
 * resolve `unavailable` de imediato, sem lançar.
 */

export type GeolocationOutcome =
  | { kind: "granted"; latitude: number; longitude: number }
  | { kind: "denied" }
  | { kind: "unavailable" };

// Timeout passado para a própria API do navegador (`PositionOptions.timeout`).
const GEOLOCATION_API_TIMEOUT_MS = 8000;

// Fallback redundante do lado do wrapper: cobre o caso (raro, mas visto em
// alguns navegadores/versões) de `getCurrentPosition` nunca chamar nem o
// callback de sucesso nem o de erro dentro do timeout informado.
const WRAPPER_FALLBACK_TIMEOUT_MS = GEOLOCATION_API_TIMEOUT_MS + 2000;

export function getCurrentLocation(): Promise<GeolocationOutcome> {
  return new Promise((resolve) => {
    if (
      typeof navigator === "undefined" ||
      !("geolocation" in navigator) ||
      !navigator.geolocation
    ) {
      resolve({ kind: "unavailable" });
      return;
    }

    let settled = false;

    const settle = (outcome: GeolocationOutcome) => {
      if (settled) {
        return;
      }
      settled = true;
      resolve(outcome);
    };

    const fallbackTimer = setTimeout(() => {
      settle({ kind: "unavailable" });
    }, WRAPPER_FALLBACK_TIMEOUT_MS);

    navigator.geolocation.getCurrentPosition(
      (position) => {
        clearTimeout(fallbackTimer);
        settle({
          kind: "granted",
          latitude: position.coords.latitude,
          longitude: position.coords.longitude,
        });
      },
      (error) => {
        clearTimeout(fallbackTimer);
        if (error.code === error.PERMISSION_DENIED) {
          settle({ kind: "denied" });
          return;
        }
        // Qualquer outro erro (timeout, posição indisponível, erro genérico)
        // é tratado como "indisponível" — mesmo caminho de UI que a negação
        // de permissão (busca manual em destaque), já que não há como
        // recuperar a localização do dispositivo nesses casos.
        settle({ kind: "unavailable" });
      },
      { timeout: GEOLOCATION_API_TIMEOUT_MS, maximumAge: 0 },
    );
  });
}

/**
 * Arredonda uma coordenada a 3 casas decimais (~110 m de imprecisão,
 * irrelevante para raios de 5–50 km) antes de reusá-la em qualquer chamada a
 * `GET /api/v1/matches?lat=&lng=` — mitigação de PII em trânsito (coordenada
 * resolvida por GPS ou por `POST /api/v1/matches/search-location` pode
 * corresponder ao endereço residencial do usuário), ver `SECURITY.md` e a
 * seção "PII em trânsito" do plano desta spec.
 */
export function roundCoordinate(value: number): number {
  return Math.round(value * 1000) / 1000;
}
