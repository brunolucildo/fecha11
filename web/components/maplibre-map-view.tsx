"use client";

import { useEffect, useImperativeHandle, useRef } from "react";
import * as maplibregl from "maplibre-gl";
import Supercluster from "supercluster";
import "maplibre-gl/dist/maplibre-gl.css";
import type { MapViewProps } from "@/components/match-map";
import { pinAriaLabel, type MatchPin } from "@/lib/match-pins";

// O worker é servido como estático (copiado por `scripts/copy-maplibre-worker.mjs`):
// a URL que o MapLibre deduz sozinho não funciona dentro do bundle do Next.
if (typeof window !== "undefined") {
  maplibregl.setWorkerUrl("/maplibre-gl-worker.mjs");
}

/**
 * Implementação real do `MapView` (spec 0016, ADR 0021): MapLibre GL JS para
 * desenhar o mapa e supercluster para agrupar pins próximos. Carregada por
 * `React.lazy` só quando a visão Mapa é aberta (`maplibre-gl` não pesa na lista).
 *
 * **Sem cobertura automatizada** (jsdom não tem WebGL, plano 0016, riscos): a
 * lógica testável vive em `lib/match-pins.ts` e `components/match-map.tsx`; este
 * arquivo é verificado à mão (Fatia 4) e, opcionalmente, por um smoke Playwright.
 *
 * Os marcadores são botões HTML (focáveis por teclado, R9) com `aria-label`.
 * Pins na mesma coordenada já chegam agrupados (D3); o supercluster só agrupa
 * pins de coordenadas diferentes e próximas, e o clique no cluster dá zoom.
 */

const CLUSTER_RADIUS_PX = 60;
const MAX_CLUSTER_ZOOM = 16;

type PinProperties = { key: string; count: number };

const MARKER_BASE =
  "inline-flex min-w-9 h-9 items-center justify-center rounded-full px-2 text-sm font-semibold ring-2 ring-white outline-none focus-visible:ring-4 focus-visible:ring-black cursor-pointer shadow";

function viewKeyOf(view: MapViewProps["view"]): string {
  return JSON.stringify(view);
}

export default function MapLibreMapView({
  pins,
  view,
  styleUrl,
  selectedKey,
  onSelect,
  onError,
  ref,
}: MapViewProps) {
  const containerRef = useRef<HTMLDivElement>(null);
  const mapRef = useRef<maplibregl.Map | null>(null);
  const markersRef = useRef<maplibregl.Marker[]>([]);
  const pinElementsRef = useRef<Map<string, HTMLElement>>(new Map());
  const indexRef = useRef<Supercluster<PinProperties, PinProperties> | null>(
    null,
  );
  const pinsRef = useRef<MatchPin[]>(pins);
  const selectedKeyRef = useRef<string | null>(selectedKey);
  const onSelectRef = useRef(onSelect);
  const onErrorRef = useRef(onError);
  const renderMarkersRef = useRef<() => void>(() => {});

  useEffect(() => {
    pinsRef.current = pins;
    selectedKeyRef.current = selectedKey;
    onSelectRef.current = onSelect;
    onErrorRef.current = onError;
  });

  useImperativeHandle(ref, () => ({
    focusPin(key: string) {
      pinElementsRef.current.get(key)?.focus();
    },
  }));

  // Cria o mapa uma única vez (o estilo muda por `setStyle`, abaixo).
  useEffect(() => {
    const container = containerRef.current;
    if (!container || !styleUrl) {
      return;
    }

    let map: maplibregl.Map;
    try {
      map = new maplibregl.Map({
        container,
        style: styleUrl,
        center: [-51.9, -14.2],
        zoom: 4,
        attributionControl: false,
      });
    } catch {
      // Sem WebGL (ou contexto recusado): estado de erro R8.
      onErrorRef.current();
      return;
    }

    map.addControl(
      new maplibregl.AttributionControl({
        compact: false,
        customAttribution: "© OpenStreetMap contributors",
      }),
    );
    map.addControl(new maplibregl.NavigationControl({ showCompass: false }));

    // Só falhas do estilo são fatais; erros pontuais de tile não derrubam o mapa.
    map.on("error", () => {
      if (!map.isStyleLoaded()) {
        onErrorRef.current();
      }
    });
    map.on("moveend", () => renderMarkersRef.current());

    mapRef.current = map;
    const pinElements = pinElementsRef.current;

    return () => {
      markersRef.current.forEach((marker) => marker.remove());
      markersRef.current = [];
      pinElements.clear();
      map.remove();
      mapRef.current = null;
    };
    // O estilo inicial só vale na criação; trocas passam pelo efeito de `setStyle`.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Troca de tema/estilo depois de criado.
  const appliedStyleRef = useRef(styleUrl);
  useEffect(() => {
    const map = mapRef.current;
    if (!map || !styleUrl || appliedStyleRef.current === styleUrl) {
      return;
    }

    appliedStyleRef.current = styleUrl;
    map.setStyle(styleUrl);
  }, [styleUrl]);

  // Posição inicial / enquadramento (R5), só quando a visão calculada muda.
  const viewKey = viewKeyOf(view);
  useEffect(() => {
    const map = mapRef.current;
    if (!map) {
      return;
    }

    if (view.kind === "bounds") {
      map.fitBounds(
        [
          [view.bounds.west, view.bounds.south],
          [view.bounds.east, view.bounds.north],
        ],
        { padding: 48, maxZoom: 14, duration: 0 },
      );
    } else {
      map.jumpTo({
        center: [view.longitude, view.latitude],
        zoom: view.zoom,
      });
    }
    // `view` é derivada de `viewKey`; evita reenquadrar a cada novo array de pins.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [viewKey]);

  // Reconstrói o índice de clusters e os marcadores quando pins ou seleção mudam.
  useEffect(() => {
    const index = new Supercluster<PinProperties, PinProperties>({
      radius: CLUSTER_RADIUS_PX,
      maxZoom: MAX_CLUSTER_ZOOM,
      map: (properties) => ({ key: properties.key, count: properties.count }),
      reduce: (accumulated, properties) => {
        accumulated.count += properties.count;
      },
    });
    index.load(
      pins.map((pin) => ({
        type: "Feature" as const,
        properties: { key: pin.key, count: pin.items.length },
        geometry: {
          type: "Point" as const,
          coordinates: [pin.longitude, pin.latitude],
        },
      })),
    );
    indexRef.current = index;

    function renderMarkers() {
      const map = mapRef.current;
      const currentIndex = indexRef.current;
      if (!map || !currentIndex) {
        return;
      }

      markersRef.current.forEach((marker) => marker.remove());
      markersRef.current = [];
      pinElementsRef.current.clear();

      const bounds = map.getBounds();
      const zoom = Math.floor(map.getZoom());
      const clusters = currentIndex.getClusters(
        [
          bounds.getWest(),
          bounds.getSouth(),
          bounds.getEast(),
          bounds.getNorth(),
        ],
        zoom,
      );

      for (const feature of clusters) {
        const [longitude, latitude] = feature.geometry.coordinates;
        const properties = feature.properties as PinProperties & {
          cluster?: boolean;
          cluster_id?: number;
        };
        const element = document.createElement("button");
        element.type = "button";

        if (properties.cluster && properties.cluster_id !== undefined) {
          const clusterId = properties.cluster_id;
          element.className = `${MARKER_BASE} bg-neutral-900 text-white`;
          element.textContent = String(properties.count);
          element.setAttribute(
            "aria-label",
            `${properties.count} partidas agrupadas. Ampliar o mapa`,
          );
          element.addEventListener("click", () => {
            const targetZoom = Math.min(
              currentIndex.getClusterExpansionZoom(clusterId),
              18,
            );
            map.easeTo({ center: [longitude, latitude], zoom: targetZoom });
          });
        } else {
          const pin = pinsRef.current.find(
            (candidate) => candidate.key === properties.key,
          );
          if (!pin) {
            continue;
          }

          const selected = pin.key === selectedKeyRef.current;
          element.className = `${MARKER_BASE} ${
            selected
              ? "bg-neutral-900 text-white"
              : "bg-lime-300 text-neutral-900"
          }`;
          element.textContent = String(pin.items.length);
          element.setAttribute("aria-label", pinAriaLabel(pin));
          element.setAttribute("aria-pressed", String(selected));
          element.addEventListener("click", () => onSelectRef.current(pin.key));
          pinElementsRef.current.set(pin.key, element);
        }

        markersRef.current.push(
          new maplibregl.Marker({ element })
            .setLngLat([longitude, latitude])
            .addTo(map),
        );
      }
    }

    renderMarkersRef.current = renderMarkers;
    renderMarkers();
  }, [pins, selectedKey]);

  return (
    <div ref={containerRef} data-testid="map-libre" className="h-full w-full" />
  );
}
