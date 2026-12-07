/**
 * Última localização de busca da `/explorar` (spec 0009,
 * `.plans/0009-match-details-plan.md`, P4/Abordagem 7). Variável de módulo
 * **em memória** (mesmo padrão de `lib/session.ts`): nunca vai para
 * `localStorage`/`sessionStorage` nem para a URL (o "compartilhar" copia a
 * URL) — preserva a decisão de privacidade da spec 0008 (coordenada nunca
 * persistida). Só serve para a navegação client-side card -> detalhe; link
 * direto, reload ou outra aba começam sem localização (distância "—").
 */

export type SearchLocation = {
  latitude: number;
  longitude: number;
};

let searchLocation: SearchLocation | null = null;

export function setSearchLocation(location: SearchLocation): void {
  searchLocation = {
    latitude: location.latitude,
    longitude: location.longitude,
  };
}

export function getSearchLocation(): SearchLocation | null {
  return searchLocation;
}

export function clearSearchLocation(): void {
  searchLocation = null;
}
