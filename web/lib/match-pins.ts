import type { MatchListItem } from "@/components/match-card";

/**
 * Lógica pura dos pins do mapa de `/explorar` (spec 0016,
 * `.plans/0016-interactive-map-plan.md`, Fatia 2). Sem dependência de mapa,
 * de DOM nem de rede — testável direto em Vitest.
 *
 * As coordenadas recebidas já são **aproximadas** (2 casas decimais, ≈ 1,1 km,
 * ADR 0022): nunca a coordenada real do local.
 */

/** Teto de partidas carregadas no mapa (P-3: 4 páginas de 50). */
export const MAP_ITEM_CAP = 200;

/** Tamanho de página usado pelo carregador do mapa (máximo do back, ADR 0011). */
export const MAP_PAGE_SIZE = 50;

/** Centro do Brasil, usado quando não há localização nem pins (P-1). */
export const DEFAULT_MAP_CENTER = { latitude: -14.2, longitude: -51.9 };
export const DEFAULT_MAP_ZOOM = 4;

/** Zoom usado quando só há um ponto no mapa e nenhuma localização de referência. */
const SINGLE_PIN_ZOOM = 13;

const MIN_ZOOM = 3;
const MAX_ZOOM = 16;

/**
 * Um pin = todas as partidas na **mesma** coordenada aproximada (D3). O
 * cluster do mapa não separa pontos idênticos em zoom máximo, então o
 * agrupamento por coordenada garante que nenhuma partida fique escondida (R4).
 */
export type MatchPin = {
  key: string;
  latitude: number;
  longitude: number;
  items: MatchListItem[];
};

export type MapBounds = {
  west: number;
  south: number;
  east: number;
  north: number;
};

export type MapView =
  | { kind: "center"; latitude: number; longitude: number; zoom: number }
  | { kind: "bounds"; bounds: MapBounds }
  | { kind: "default"; latitude: number; longitude: number; zoom: number };

export type ReferenceLocation = { latitude: number; longitude: number };

/** Agrupa por coordenada idêntica, preservando a ordem de chegada (a ordenação é do back). */
export function groupPins(items: readonly MatchListItem[]): MatchPin[] {
  const byKey = new Map<string, MatchPin>();

  for (const item of items) {
    const { latitude, longitude } = item;
    // Item da listagem pública não traz coordenadas: não vira pin.
    if (latitude === undefined || longitude === undefined) {
      continue;
    }
    const key = `${latitude},${longitude}`;
    const existing = byKey.get(key);
    if (existing) {
      existing.items.push(item);
    } else {
      byKey.set(key, {
        key,
        latitude,
        longitude,
        items: [item],
      });
    }
  }

  return [...byKey.values()];
}

export function computeBounds(pins: readonly MatchPin[]): MapBounds | null {
  if (pins.length === 0) {
    return null;
  }

  let west = Infinity;
  let south = Infinity;
  let east = -Infinity;
  let north = -Infinity;

  for (const pin of pins) {
    west = Math.min(west, pin.longitude);
    east = Math.max(east, pin.longitude);
    south = Math.min(south, pin.latitude);
    north = Math.max(north, pin.latitude);
  }

  return { west, south, east, north };
}

/**
 * Zoom (tiles de 512 px, MapLibre) em que o círculo de `radiusKm` cabe em
 * `viewportPx` pixels de largura — R5: "enquadrar o raio da busca".
 */
export function radiusToZoom(
  radiusKm: number,
  latitude: number,
  viewportPx = 500,
): number {
  const metersPerPixelAtZoom0 =
    78271.517 * Math.cos((latitude * Math.PI) / 180);
  const diameterMeters = radiusKm * 1000 * 2;
  const zoom = Math.log2(
    (metersPerPixelAtZoom0 * viewportPx) / Math.max(diameterMeters, 1),
  );

  return Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, Math.floor(zoom * 10) / 10));
}

/**
 * R5: com localização de referência, centraliza nela com o zoom do raio; sem
 * ela, enquadra os pins (`bounds`); sem pins, centro do Brasil (P-1).
 */
export function computeMapView(
  pins: readonly MatchPin[],
  reference: ReferenceLocation | null,
  radiusKm: number,
): MapView {
  if (reference) {
    return {
      kind: "center",
      latitude: reference.latitude,
      longitude: reference.longitude,
      zoom: radiusToZoom(radiusKm, reference.latitude),
    };
  }

  const bounds = computeBounds(pins);
  if (bounds) {
    if (bounds.west === bounds.east && bounds.south === bounds.north) {
      return {
        kind: "center",
        latitude: bounds.south,
        longitude: bounds.west,
        zoom: SINGLE_PIN_ZOOM,
      };
    }

    return { kind: "bounds", bounds };
  }

  return {
    kind: "default",
    latitude: DEFAULT_MAP_CENTER.latitude,
    longitude: DEFAULT_MAP_CENTER.longitude,
    zoom: DEFAULT_MAP_ZOOM,
  };
}

export function pinAriaLabel(pin: MatchPin): string {
  return pin.items.length === 1
    ? "1 partida neste ponto"
    : `${pin.items.length} partidas neste ponto`;
}
