import { useEffect } from "react";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { MatchListItem } from "@/components/match-card";
import {
  FakeMapView,
  MatchMap,
  type MapViewProps,
  type MatchMapProps,
} from "@/components/match-map";
import type { MapConfig } from "@/lib/maps-config";
import { radiusToZoom } from "@/lib/match-pins";

const FAKE_CONFIG: MapConfig = {
  styleUrl: null,
  styleUrlDark: null,
  useFake: true,
};

function makeItem(
  id: string,
  latitude: number,
  longitude: number,
  overrides: Partial<MatchListItem> = {},
): MatchListItem {
  return {
    matchId: `match-${id}`,
    occurrenceId: `occ-${id}`,
    name: `Partida ${id}`,
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    startsAt: "2030-03-05T23:30:00Z",
    endsAt: "2030-03-06T01:30:00Z",
    isFree: true,
    pricePerParticipant: null,
    totalCapacity: 10,
    availableSlots: 4,
    coverImageUrl: "/brand/match-cover-fallback.svg",
    distanceKm: null,
    latitude,
    longitude,
    ...overrides,
  };
}

function renderMap(overrides: Partial<MatchMapProps> = {}) {
  const props: MatchMapProps = {
    items: [],
    status: "ready",
    totalCount: 0,
    reference: null,
    radiusKm: 10,
    emptyMessage: "Nenhuma partida encontrada. Tente remover alguns filtros.",
    onRetry: vi.fn(),
    onBackToList: vi.fn(),
    config: FAKE_CONFIG,
    ...overrides,
  };

  return { props, ...render(<MatchMap {...props} />) };
}

describe("MatchMap — pins (R1, R4)", () => {
  it("mostra um pin por coordenada, com a contagem de partidas", () => {
    renderMap({
      items: [
        makeItem("a", -23.55, -46.63),
        makeItem("b", -23.56, -46.64),
        makeItem("c", -23.55, -46.63),
      ],
    });

    expect(screen.getByTestId("map-pin--23.55,-46.63")).toHaveTextContent("2");
    expect(screen.getByTestId("map-pin--23.56,-46.64")).toHaveTextContent("1");
    expect(screen.getAllByRole("button", { name: /neste ponto/ })).toHaveLength(
      2,
    );
  });

  it("R4: um pin com várias partidas lista todas no mini-card", () => {
    renderMap({
      items: [
        makeItem("a", -23.55, -46.63),
        makeItem("b", -23.55, -46.63),
        makeItem("c", -23.55, -46.63),
      ],
    });

    fireEvent.click(screen.getByTestId("map-pin--23.55,-46.63"));

    const card = screen.getByTestId("map-mini-card");
    expect(card).toHaveAccessibleName("3 partidas neste ponto");
    for (const id of ["a", "b", "c"]) {
      expect(
        within(card).getByTestId(`map-mini-card-item-occ-${id}`),
      ).toBeInTheDocument();
    }
  });
});

describe("MatchMap — mini-card (R3)", () => {
  it("mostra nome, categoria, horário e vagas, com link para os detalhes", () => {
    renderMap({
      items: [
        makeItem("a", -23.55, -46.63, {
          name: "Pelada da Quarta",
          sportCategoryId: "Society",
          availableSlots: 7,
        }),
      ],
    });

    fireEvent.click(screen.getByTestId("map-pin--23.55,-46.63"));

    const card = screen.getByTestId("map-mini-card");
    expect(within(card).getByTestId("map-mini-card-name")).toHaveTextContent(
      "Pelada da Quarta",
    );
    expect(
      within(card).getByTestId("map-mini-card-category"),
    ).toHaveTextContent("Society");
    expect(
      within(card).getByTestId("map-mini-card-datetime"),
    ).toHaveTextContent(/\d{2}\/\d{2}/);
    expect(within(card).getByTestId("map-mini-card-vagas")).toHaveTextContent(
      "7 vagas",
    );
    expect(within(card).getByTestId("map-mini-card-link")).toHaveAttribute(
      "href",
      "/matches/match-a?occurrenceId=occ-a",
    );
  });

  it("o mini-card some quando o pin selecionado deixa de existir", () => {
    const first = renderMap({ items: [makeItem("a", -23.55, -46.63)] });
    fireEvent.click(screen.getByTestId("map-pin--23.55,-46.63"));
    expect(screen.getByTestId("map-mini-card")).toBeInTheDocument();

    first.rerender(
      <MatchMap {...first.props} items={[makeItem("z", -23.7, -46.7)]} />,
    );

    expect(screen.queryByTestId("map-mini-card")).not.toBeInTheDocument();
  });
});

describe("MatchMap — centralização (R5)", () => {
  it("com localização de referência, centraliza nela com o zoom do raio", () => {
    renderMap({
      items: [makeItem("a", -23.55, -46.63)],
      reference: { latitude: -23.561, longitude: -46.655 },
      radiusKm: 20,
    });

    const fake = screen.getByTestId("map-fake");
    expect(fake).toHaveAttribute("data-view-kind", "center");
    expect(fake).toHaveAttribute("data-center", "-23.561,-46.655");
    expect(fake).toHaveAttribute(
      "data-zoom",
      String(radiusToZoom(20, -23.561)),
    );
  });

  it("sem localização, enquadra os pins", () => {
    renderMap({
      items: [makeItem("a", -23.5, -46.7), makeItem("b", -23.6, -46.5)],
    });

    const fake = screen.getByTestId("map-fake");
    expect(fake).toHaveAttribute("data-view-kind", "bounds");
    expect(JSON.parse(fake.getAttribute("data-bounds") ?? "{}")).toEqual({
      west: -46.7,
      south: -23.6,
      east: -46.5,
      north: -23.5,
    });
  });
});

describe("MatchMap — estados (R6, R8)", () => {
  it("R6: sem resultados mostra o mapa vazio com a mensagem de /explorar, não erro", () => {
    renderMap({ items: [], status: "ready" });

    expect(screen.getByTestId("map-fake")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /neste ponto/ })).toBeNull();
    expect(screen.getByTestId("map-empty")).toHaveTextContent(
      "Nenhuma partida encontrada. Tente remover alguns filtros.",
    );
    expect(screen.queryByTestId("map-error")).not.toBeInTheDocument();
  });

  it("carregando: mostra o indicador e não mostra a mensagem de vazio", () => {
    renderMap({ items: [], status: "loading" });

    expect(screen.getByTestId("map-loading")).toBeInTheDocument();
    expect(screen.queryByTestId("map-empty")).not.toBeInTheDocument();
  });

  it("erro total: mensagem, 'Tentar de novo' e 'Voltar à lista'", () => {
    const { props } = renderMap({ status: "error" });

    expect(screen.getByTestId("map-error")).toHaveTextContent(
      "Não foi possível carregar as partidas no mapa.",
    );
    expect(screen.queryByTestId("map-fake")).not.toBeInTheDocument();

    fireEvent.click(screen.getByTestId("map-retry"));
    expect(props.onRetry).toHaveBeenCalledTimes(1);

    fireEvent.click(screen.getByTestId("map-back-to-list"));
    expect(props.onBackToList).toHaveBeenCalledTimes(1);
  });

  it("estilo não configurado (sem fake e sem URL): erro, sem tentar carregar o mapa", () => {
    renderMap({
      config: { styleUrl: null, styleUrlDark: null, useFake: false },
    });

    expect(screen.getByTestId("map-error")).toHaveTextContent(
      "O mapa não está disponível neste ambiente.",
    );
    expect(screen.queryByTestId("map-libre")).not.toBeInTheDocument();
  });

  it("falha fatal do mapa (sem WebGL, estilo que não carrega) vira o estado de erro", () => {
    function BrokenMapView({ onError }: MapViewProps) {
      useEffect(() => {
        onError();
      }, [onError]);
      return null;
    }

    const { props } = renderMap({
      items: [makeItem("a", -23.55, -46.63)],
      mapView: BrokenMapView,
    });

    expect(screen.getByTestId("map-error")).toHaveTextContent(
      "Não foi possível carregar o mapa.",
    );

    fireEvent.click(screen.getByTestId("map-retry"));
    expect(props.onRetry).toHaveBeenCalledTimes(1);
  });

  it("erro parcial: mantém os pins já carregados e oferece tentar de novo", () => {
    const onRetryPartial = vi.fn();
    renderMap({
      items: [makeItem("a", -23.55, -46.63)],
      partialError: true,
      onRetryPartial,
    });

    expect(screen.getByTestId("map-partial-error")).toHaveTextContent(
      "Alguns resultados não carregaram.",
    );
    expect(screen.getByTestId("map-pin--23.55,-46.63")).toBeInTheDocument();

    fireEvent.click(screen.getByTestId("map-retry-partial"));
    expect(onRetryPartial).toHaveBeenCalledTimes(1);
  });

  it("truncamento: texto neutro com a contagem real", () => {
    renderMap({
      items: [makeItem("a", -23.55, -46.63)],
      totalCount: 480,
      truncated: true,
    });

    expect(screen.getByTestId("map-truncated")).toHaveTextContent(
      "Mostrando 1 de 480 partidas. Refine os filtros para ver as demais.",
    );
  });
});

describe("MatchMap — acessibilidade (R9)", () => {
  it("pin focável por teclado com rótulo; abrir move o foco ao mini-card e Esc devolve ao pin", () => {
    renderMap({ items: [makeItem("a", -23.55, -46.63)] });

    const pin = screen.getByRole("button", { name: "1 partida neste ponto" });
    pin.focus();
    fireEvent.click(pin);

    const card = screen.getByTestId("map-mini-card");
    expect(card).toHaveFocus();

    fireEvent.keyDown(card, { key: "Escape" });

    expect(screen.queryByTestId("map-mini-card")).not.toBeInTheDocument();
    expect(pin).toHaveFocus();
  });

  it("o botão Fechar também devolve o foco ao pin", () => {
    renderMap({ items: [makeItem("a", -23.55, -46.63)] });

    const pin = screen.getByTestId("map-pin--23.55,-46.63");
    fireEvent.click(pin);
    fireEvent.click(screen.getByTestId("map-mini-card-close"));

    expect(screen.queryByTestId("map-mini-card")).not.toBeInTheDocument();
    expect(pin).toHaveFocus();
  });

  it("o pin selecionado fica marcado como pressionado", () => {
    renderMap({
      items: [makeItem("a", -23.55, -46.63), makeItem("b", -23.6, -46.7)],
    });

    fireEvent.click(screen.getByTestId("map-pin--23.55,-46.63"));

    expect(screen.getByTestId("map-pin--23.55,-46.63")).toHaveAttribute(
      "aria-pressed",
      "true",
    );
    expect(screen.getByTestId("map-pin--23.6,-46.7")).toHaveAttribute(
      "aria-pressed",
      "false",
    );
  });
});

describe("FakeMapView", () => {
  it("é o mapa usado quando a flag fake está ativa, sem precisar de injeção", () => {
    render(
      <MatchMap
        items={[]}
        status="ready"
        totalCount={0}
        reference={null}
        radiusKm={10}
        emptyMessage="vazio"
        onRetry={() => {}}
        onBackToList={() => {}}
        config={FAKE_CONFIG}
      />,
    );

    expect(screen.getByTestId("map-fake")).toBeInTheDocument();
    expect(FakeMapView).toBeTypeOf("function");
  });
});
