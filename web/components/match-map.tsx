"use client";

import {
  lazy,
  Suspense,
  useEffect,
  useImperativeHandle,
  useMemo,
  useRef,
  useState,
  type ComponentType,
  type KeyboardEvent,
  type Ref,
} from "react";
import Link from "next/link";
import { useTheme } from "next-themes";
import { Button } from "@/components/ui/button";
import type { MatchListItem } from "@/components/match-card";
import { SPORT_CATEGORY_LABELS } from "@/lib/match-reference-data";
import {
  groupPins,
  pinAriaLabel,
  computeMapView,
  type MapView,
  type MatchPin,
  type ReferenceLocation,
} from "@/lib/match-pins";
import { pickStyleUrl, readMapConfig, type MapConfig } from "@/lib/maps-config";

/**
 * Mapa de `/explorar` (spec 0016, `.plans/0016-interactive-map-plan.md`,
 * Fatia 2; ADR 0021: MapLibre GL + supercluster, sem chave).
 *
 * `MatchMap` cuida de tudo o que é testável sem um mapa de verdade: agrupar
 * pins por coordenada (D3), o mini-card, os estados (carregando, vazio, erro
 * total, erro parcial, truncamento) e a acessibilidade. O desenho do mapa em si
 * fica atrás da abstração `MapView` (D5): `FakeMapView` (testes, E2E,
 * desenvolvimento) ou `MapLibreMapView` (carregada só quando a visão Mapa é
 * aberta, para não pesar a lista).
 *
 * As coordenadas recebidas já são aproximadas (2 casas, ADR 0022).
 */

export type MapViewHandle = {
  /** Devolve o foco do teclado ao pin (R9, ao fechar o mini-card). */
  focusPin: (key: string) => void;
};

export type MapViewProps = {
  pins: MatchPin[];
  view: MapView;
  styleUrl: string | null;
  selectedKey: string | null;
  onSelect: (key: string) => void;
  /** Falha fatal do mapa (sem WebGL, estilo não carrega): vira o estado de erro R8. */
  onError: () => void;
  ref?: Ref<MapViewHandle>;
};

export type MatchMapStatus = "loading" | "ready" | "error";

export type MatchMapProps = {
  items: MatchListItem[];
  status: MatchMapStatus;
  /** Uma página posterior à 1ª falhou: mantém os pins e mostra aviso com retry. */
  partialError?: boolean;
  /** `totalCount` da busca, para o aviso de truncamento (P-3). */
  totalCount: number;
  truncated?: boolean;
  reference: ReferenceLocation | null;
  radiusKm: number;
  /** Mesma mensagem de vazio de `/explorar` (R6). */
  emptyMessage: string;
  onRetry: () => void;
  onRetryPartial?: () => void;
  onBackToList: () => void;
  /** Injeção para testes: substitui o mapa. */
  mapView?: ComponentType<MapViewProps>;
  /** Injeção para testes: substitui a leitura das variáveis `NEXT_PUBLIC_*`. */
  config?: MapConfig;
};

// Carregada só quando a visão Mapa é aberta: `maplibre-gl` não entra no bundle da lista.
const MapLibreMapView = lazy(() => import("@/components/maplibre-map-view"));

const dateTimeFormatter = new Intl.DateTimeFormat("pt-BR", {
  day: "2-digit",
  month: "2-digit",
  hour: "2-digit",
  minute: "2-digit",
});

type ErrorKind = "results" | "map" | "unconfigured";

const ERROR_MESSAGES: Record<ErrorKind, string> = {
  results: "Não foi possível carregar as partidas no mapa.",
  map: "Não foi possível carregar o mapa.",
  unconfigured: "O mapa não está disponível neste ambiente.",
};

export function MatchMap({
  items,
  status,
  partialError = false,
  totalCount,
  truncated = false,
  reference,
  radiusKm,
  emptyMessage,
  onRetry,
  onRetryPartial,
  onBackToList,
  mapView,
  config: injectedConfig,
}: MatchMapProps) {
  const { resolvedTheme } = useTheme();
  const config = injectedConfig ?? readMapConfig();
  const styleUrl = pickStyleUrl(config, resolvedTheme);

  const [mapFailed, setMapFailed] = useState(false);
  const [selectedKey, setSelectedKey] = useState<string | null>(null);
  const mapHandleRef = useRef<MapViewHandle>(null);
  const cardRef = useRef<HTMLElement>(null);

  const pins = useMemo(() => groupPins(items), [items]);
  const view = useMemo(
    () => computeMapView(pins, reference, radiusKm),
    [pins, reference, radiusKm],
  );

  // Um pin selecionado que sumiu (filtro mudou) simplesmente deixa de existir.
  const selectedPin = pins.find((pin) => pin.key === selectedKey) ?? null;

  useEffect(() => {
    if (selectedPin) {
      cardRef.current?.focus();
    }
  }, [selectedPin]);

  const ViewComponent: ComponentType<MapViewProps> | null =
    mapView ??
    (config.useFake ? FakeMapView : styleUrl ? MapLibreMapView : null);

  let errorKind: ErrorKind | null = null;
  if (status === "error") {
    errorKind = "results";
  } else if (mapFailed) {
    errorKind = "map";
  } else if (!ViewComponent) {
    errorKind = "unconfigured";
  }

  function closeCard() {
    const key = selectedKey;
    setSelectedKey(null);
    if (key) {
      mapHandleRef.current?.focusPin(key);
    }
  }

  function handleRetry() {
    setMapFailed(false);
    setSelectedKey(null);
    onRetry();
  }

  if (errorKind || !ViewComponent) {
    return (
      <div
        role="alert"
        data-testid="map-error"
        className="flex flex-col items-center gap-4 rounded-2xl border border-border bg-card p-6 text-center"
      >
        <p className="text-sm text-foreground">
          {ERROR_MESSAGES[errorKind ?? "unconfigured"]}
        </p>
        <div className="flex flex-wrap justify-center gap-2">
          <Button
            type="button"
            variant="outline"
            data-testid="map-retry"
            onClick={handleRetry}
          >
            Tentar de novo
          </Button>
          <Button
            type="button"
            variant="default"
            data-testid="map-back-to-list"
            onClick={onBackToList}
          >
            Voltar à lista
          </Button>
        </div>
      </div>
    );
  }

  const isEmpty = status === "ready" && items.length === 0;

  return (
    <div className="flex flex-col gap-3" data-testid="match-map">
      {partialError && (
        <div
          role="status"
          data-testid="map-partial-error"
          className="flex flex-wrap items-center gap-3 rounded-xl border border-border bg-card px-4 py-2 text-sm"
        >
          <span>Alguns resultados não carregaram.</span>
          {onRetryPartial && (
            <Button
              type="button"
              variant="outline"
              size="sm"
              data-testid="map-retry-partial"
              onClick={onRetryPartial}
            >
              Tentar de novo
            </Button>
          )}
        </div>
      )}

      <div className="relative h-[60dvh] min-h-[22rem] overflow-hidden rounded-2xl border border-border bg-muted shadow-card md:h-[34rem]">
        <Suspense
          fallback={
            <p className="p-4 text-sm text-muted-foreground">
              Carregando mapa…
            </p>
          }
        >
          <ViewComponent
            ref={mapHandleRef}
            pins={pins}
            view={view}
            styleUrl={styleUrl}
            selectedKey={selectedPin?.key ?? null}
            onSelect={setSelectedKey}
            onError={() => setMapFailed(true)}
          />
        </Suspense>

        {status === "loading" && (
          <p
            role="status"
            data-testid="map-loading"
            className="absolute left-3 top-3 rounded-full bg-card px-3 py-1.5 text-sm text-muted-foreground shadow-lift"
          >
            Carregando partidas…
          </p>
        )}

        {isEmpty && (
          <p
            data-testid="map-empty"
            className="absolute inset-x-3 top-3 rounded-xl bg-card px-3 py-2 text-sm text-muted-foreground shadow-lift"
          >
            {emptyMessage}
          </p>
        )}
      </div>

      {truncated && (
        <p
          data-testid="map-truncated"
          className="text-sm text-muted-foreground"
        >
          Mostrando {items.length} de {totalCount} partidas. Refine os filtros
          para ver as demais.
        </p>
      )}

      {selectedPin && (
        <MatchMiniCard ref={cardRef} pin={selectedPin} onClose={closeCard} />
      )}
    </div>
  );
}

function MatchMiniCard({
  pin,
  onClose,
  ref,
}: {
  pin: MatchPin;
  onClose: () => void;
  ref: Ref<HTMLElement>;
}) {
  function handleKeyDown(event: KeyboardEvent<HTMLElement>) {
    if (event.key === "Escape") {
      event.stopPropagation();
      onClose();
    }
  }

  return (
    <section
      ref={ref}
      tabIndex={-1}
      role="region"
      aria-label={pinAriaLabel(pin)}
      data-testid="map-mini-card"
      onKeyDown={handleKeyDown}
      className="flex flex-col gap-2 rounded-2xl border border-border bg-card p-4 shadow-card outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
    >
      <div className="flex items-center justify-between gap-2">
        <h3 className="text-sm font-semibold text-foreground">
          {pinAriaLabel(pin)}
        </h3>
        <Button
          type="button"
          variant="ghost"
          size="sm"
          aria-label="Fechar"
          data-testid="map-mini-card-close"
          onClick={onClose}
        >
          Fechar
        </Button>
      </div>

      <ul className="flex max-h-60 flex-col gap-2 overflow-y-auto">
        {pin.items.map((item) => (
          <li
            key={item.occurrenceId}
            data-testid={`map-mini-card-item-${item.occurrenceId}`}
            className="flex flex-col gap-1 rounded-md border border-border p-3"
          >
            <span
              data-testid="map-mini-card-name"
              className="font-display text-base font-semibold uppercase tracking-tight"
            >
              {item.name}
            </span>
            <span className="flex flex-wrap items-center gap-2 text-sm text-muted-foreground">
              <span data-testid="map-mini-card-category">
                {SPORT_CATEGORY_LABELS[item.sportCategoryId] ??
                  item.sportCategoryId}
              </span>
              <span aria-hidden="true">·</span>
              <span data-testid="map-mini-card-datetime">
                {dateTimeFormatter.format(new Date(item.startsAt))}
              </span>
              <span aria-hidden="true">·</span>
              <span data-testid="map-mini-card-vagas">
                {item.availableSlots} vagas
              </span>
            </span>
            <Link
              href={`/matches/${item.matchId}?occurrenceId=${item.occurrenceId}`}
              data-testid="map-mini-card-link"
              className="text-sm font-medium text-primary underline-offset-4 outline-none hover:underline focus-visible:ring-3 focus-visible:ring-ring/50"
            >
              Ver detalhes
            </Link>
          </li>
        ))}
      </ul>
    </section>
  );
}

/**
 * Mapa falso (D5): só fora de produção (`NEXT_PUBLIC_MAPS_FAKE=1`, ver
 * `lib/maps-config.ts`) e nos testes. Um botão por pin, sem rede nem WebGL; expõe
 * `data-center`/`data-zoom`/`data-bounds` para provar R5 sem um mapa real.
 */
export function FakeMapView({
  pins,
  view,
  selectedKey,
  onSelect,
  ref,
}: MapViewProps) {
  const containerRef = useRef<HTMLDivElement>(null);

  useImperativeHandle(ref, () => ({
    focusPin(key: string) {
      containerRef.current
        ?.querySelector<HTMLButtonElement>(`[data-pin-key="${key}"]`)
        ?.focus();
    },
  }));

  const viewAttributes =
    view.kind === "bounds"
      ? { "data-bounds": JSON.stringify(view.bounds) }
      : {
          "data-center": `${view.latitude},${view.longitude}`,
          "data-zoom": String(view.zoom),
        };

  return (
    <div
      ref={containerRef}
      data-testid="map-fake"
      data-view-kind={view.kind}
      {...viewAttributes}
      className="flex h-full flex-wrap content-start gap-2 p-3"
    >
      {pins.map((pin) => (
        <button
          key={pin.key}
          type="button"
          data-testid={`map-pin-${pin.key}`}
          data-pin-key={pin.key}
          aria-label={pinAriaLabel(pin)}
          aria-pressed={pin.key === selectedKey}
          onClick={() => onSelect(pin.key)}
          className="inline-flex size-9 items-center justify-center rounded-full bg-primary text-sm font-semibold text-primary-foreground ring-2 ring-background outline-none focus-visible:ring-3 focus-visible:ring-ring"
        >
          {pin.items.length}
        </button>
      ))}
    </div>
  );
}
