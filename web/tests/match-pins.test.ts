import { describe, expect, it } from "vitest";
import type { MatchListItem } from "@/components/match-card";
import {
  DEFAULT_MAP_CENTER,
  DEFAULT_MAP_ZOOM,
  computeBounds,
  computeMapView,
  groupPins,
  pinAriaLabel,
  radiusToZoom,
} from "@/lib/match-pins";

function makeItem(
  id: string,
  latitude: number,
  longitude: number,
): MatchListItem {
  return {
    matchId: `match-${id}`,
    occurrenceId: `occ-${id}`,
    name: `Partida ${id}`,
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    startsAt: "2030-01-01T20:00:00Z",
    endsAt: "2030-01-01T22:00:00Z",
    isFree: true,
    pricePerParticipant: null,
    totalCapacity: 10,
    availableSlots: 5,
    coverImageUrl: "/brand/match-cover-fallback.svg",
    distanceKm: null,
    latitude,
    longitude,
  };
}

describe("groupPins (R4: nenhuma partida escondida)", () => {
  it("agrupa partidas na mesma coordenada aproximada em um único pin", () => {
    const pins = groupPins([
      makeItem("a", -23.55, -46.63),
      makeItem("b", -23.55, -46.63),
      makeItem("c", -23.55, -46.63),
    ]);

    expect(pins).toHaveLength(1);
    expect(pins[0].items.map((item) => item.occurrenceId)).toEqual([
      "occ-a",
      "occ-b",
      "occ-c",
    ]);
  });

  it("mantém coordenadas diferentes em pins separados, na ordem de chegada", () => {
    const pins = groupPins([
      makeItem("a", -23.55, -46.63),
      makeItem("b", -23.56, -46.63),
      makeItem("c", -23.55, -46.64),
      makeItem("d", -23.55, -46.63),
    ]);

    expect(pins.map((pin) => pin.key)).toEqual([
      "-23.55,-46.63",
      "-23.56,-46.63",
      "-23.55,-46.64",
    ]);
    expect(pins[0].items.map((item) => item.occurrenceId)).toEqual([
      "occ-a",
      "occ-d",
    ]);
    // Todas as partidas continuam presentes, só reagrupadas.
    expect(pins.reduce((total, pin) => total + pin.items.length, 0)).toBe(4);
  });

  it("devolve lista vazia sem itens", () => {
    expect(groupPins([])).toEqual([]);
  });

  it("item sem coordenada (listagem anônima, spec 0031) não vira pin e não some dos demais", () => {
    const semCoordenada: MatchListItem = {
      ...makeItem("x", 0, 0),
      latitude: undefined,
      longitude: undefined,
    };
    const pins = groupPins([
      makeItem("a", -23.55, -46.63),
      semCoordenada,
      makeItem("b", -23.55, -46.63),
    ]);

    expect(pins).toHaveLength(1);
    expect(pins[0].items.map((item) => item.occurrenceId)).toEqual([
      "occ-a",
      "occ-b",
    ]);
  });

  it("lista só com itens sem coordenada devolve nenhum pin", () => {
    const semCoordenada: MatchListItem = {
      ...makeItem("x", 0, 0),
      latitude: undefined,
      longitude: undefined,
    };
    expect(groupPins([semCoordenada])).toEqual([]);
  });
});

describe("computeBounds", () => {
  it("devolve null sem pins", () => {
    expect(computeBounds([])).toBeNull();
  });

  it("envolve todos os pins", () => {
    const bounds = computeBounds(
      groupPins([
        makeItem("a", -23.5, -46.7),
        makeItem("b", -23.6, -46.5),
        makeItem("c", -23.55, -46.6),
      ]),
    );

    expect(bounds).toEqual({
      west: -46.7,
      south: -23.6,
      east: -46.5,
      north: -23.5,
    });
  });
});

describe("radiusToZoom (R5: enquadrar o raio)", () => {
  it("raio maior dá zoom menor", () => {
    const zoom5 = radiusToZoom(5, -23.55);
    const zoom10 = radiusToZoom(10, -23.55);
    const zoom50 = radiusToZoom(50, -23.55);

    expect(zoom5).toBeGreaterThan(zoom10);
    expect(zoom10).toBeGreaterThan(zoom50);
  });

  it("fica dentro dos limites do mapa", () => {
    expect(radiusToZoom(0.001, -23.55)).toBeLessThanOrEqual(16);
    expect(radiusToZoom(100000, -23.55)).toBeGreaterThanOrEqual(3);
  });

  it("o círculo de 10 km cabe na largura de 500 px (≈ 20 km / 500 px)", () => {
    const zoom = radiusToZoom(10, -23.55);
    // metros por pixel do MapLibre (tiles de 512 px) nesse zoom e latitude.
    const metersPerPixel =
      (78271.517 * Math.cos((-23.55 * Math.PI) / 180)) / 2 ** zoom;

    expect(metersPerPixel * 500).toBeGreaterThanOrEqual(20000);
    // ...e sem sobra exagerada (não mais que ~1,5x o diâmetro).
    expect(metersPerPixel * 500).toBeLessThan(30000);
  });
});

describe("computeMapView (R5)", () => {
  const pins = groupPins([
    makeItem("a", -23.5, -46.7),
    makeItem("b", -23.6, -46.5),
  ]);

  it("com localização de referência, centraliza nela com o zoom do raio", () => {
    const view = computeMapView(
      pins,
      { latitude: -23.561, longitude: -46.655 },
      10,
    );

    expect(view).toEqual({
      kind: "center",
      latitude: -23.561,
      longitude: -46.655,
      zoom: radiusToZoom(10, -23.561),
    });
  });

  it("sem localização, enquadra os pins", () => {
    const view = computeMapView(pins, null, 10);

    expect(view).toEqual({
      kind: "bounds",
      bounds: { west: -46.7, south: -23.6, east: -46.5, north: -23.5 },
    });
  });

  it("sem localização e com um único ponto, centraliza nele", () => {
    const view = computeMapView(
      groupPins([makeItem("a", -23.55, -46.63)]),
      null,
      10,
    );

    expect(view).toMatchObject({
      kind: "center",
      latitude: -23.55,
      longitude: -46.63,
    });
  });

  it("sem localização e sem pins, usa o centro do Brasil", () => {
    expect(computeMapView([], null, 10)).toEqual({
      kind: "default",
      latitude: DEFAULT_MAP_CENTER.latitude,
      longitude: DEFAULT_MAP_CENTER.longitude,
      zoom: DEFAULT_MAP_ZOOM,
    });
  });
});

describe("pinAriaLabel (R9)", () => {
  it("usa singular e plural", () => {
    const [one] = groupPins([makeItem("a", -23.5, -46.7)]);
    const [many] = groupPins([
      makeItem("a", -23.5, -46.7),
      makeItem("b", -23.5, -46.7),
    ]);

    expect(pinAriaLabel(one)).toBe("1 partida neste ponto");
    expect(pinAriaLabel(many)).toBe("2 partidas neste ponto");
  });
});
