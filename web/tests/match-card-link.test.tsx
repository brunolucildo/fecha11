import { describe, expect, it } from "vitest";
import { render, screen, within } from "@testing-library/react";
import { MatchCard, type MatchListItem } from "@/components/match-card";

/**
 * Tester, Fatia 2a de `.plans/0009-match-details-plan.md` (Abordagem 8): o
 * card de `/explorar` inteiro é um `Link` para `/matches/{matchId}`, sem
 * nenhum elemento interativo aninhado (botão/link dentro de link é HTML
 * inválido e quebra a navegação por teclado).
 */

const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCCURRENCE_ID = "aaaaaaaa-0000-0000-0000-000000000001";

function makeItem(overrides: Partial<MatchListItem> = {}): MatchListItem {
  return {
    matchId: MATCH_ID,
    occurrenceId: OCCURRENCE_ID,
    name: "Pelada da Quarta",
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    startsAt: "2026-12-20T19:00:00+00:00",
    endsAt: "2026-12-20T21:00:00+00:00",
    isFree: false,
    pricePerParticipant: 15,
    totalCapacity: 10,
    availableSlots: 8,
    coverImageUrl: "/brand/match-cover-fallback.svg",
    distanceKm: null,
    latitude: -23.55,
    longitude: -46.63,
    ...overrides,
  };
}

describe("MatchCard: selo da turma (spec 0025)", () => {
  it("mostra 'Da sua turma' só quando o organizador divide um grupo comigo", () => {
    const { rerender } = render(
      <MatchCard item={makeItem({ fromMyGroups: true })} />,
    );
    expect(screen.getByTestId("match-card-from-my-groups")).toHaveTextContent(
      "Da sua turma",
    );

    rerender(<MatchCard item={makeItem({ fromMyGroups: false })} />);
    expect(
      screen.queryByTestId("match-card-from-my-groups"),
    ).not.toBeInTheDocument();

    rerender(<MatchCard item={makeItem()} />);
    expect(
      screen.queryByTestId("match-card-from-my-groups"),
    ).not.toBeInTheDocument();
  });
});

describe("MatchCard como link para a tela de detalhes (spec 0009)", () => {
  // Spec 0013 (A5/O5): o link fixa a ocorrência do card (`?occurrenceId=`).
  it("é um único link para /matches/{matchId}?occurrenceId={occurrenceId}", () => {
    render(<MatchCard item={makeItem()} />);

    const links = screen.getAllByRole("link");
    expect(links).toHaveLength(1);
    expect(links[0]).toHaveAttribute(
      "href",
      `/matches/${MATCH_ID}?occurrenceId=${OCCURRENCE_ID}`,
    );
  });

  it("o link contém o conteúdo do card (nome, categoria, nível, data, preço, vagas)", () => {
    render(<MatchCard item={makeItem()} />);

    const link = screen.getByRole("link");
    expect(within(link).getByTestId("match-card-name")).toHaveTextContent(
      "Pelada da Quarta",
    );
    expect(within(link).getByTestId("match-card-category")).toHaveTextContent(
      "Futsal",
    );
    expect(within(link).getByTestId("match-card-level")).toHaveTextContent(
      "Recreativo",
    );
    expect(within(link).getByTestId("match-card-price")).toHaveTextContent(
      "R$ 15,00",
    );
    expect(within(link).getByTestId("match-card-vagas")).toHaveTextContent(
      "Faltam 8",
    );
  });

  it("o article do card continua com o test id por ocorrência (listagem não quebra)", () => {
    render(<MatchCard item={makeItem()} />);

    const article = screen.getByTestId(`match-card-${OCCURRENCE_ID}`);
    expect(article.tagName).toBe("ARTICLE");
    expect(article).toContainElement(screen.getByRole("link"));
  });

  it("não tem botão nem outro link (nem elemento interativo) aninhado dentro do link", () => {
    const { container } = render(
      <MatchCard item={makeItem({ distanceKm: 1.2 })} />,
    );

    const link = screen.getByRole("link");
    expect(
      link.querySelectorAll("a, button, input, select, textarea"),
    ).toHaveLength(0);
    expect(container.querySelectorAll("button")).toHaveLength(0);
    expect(container.querySelectorAll("a")).toHaveLength(1);
  });

  it("mostra a distância dentro do link quando a busca tem localização conhecida", () => {
    render(<MatchCard item={makeItem({ distanceKm: 2.5 })} />);

    expect(
      within(screen.getByRole("link")).getByTestId("match-card-distance"),
    ).toHaveTextContent("2,5 km");
  });

  it("não mostra a distância quando distanceKm é null", () => {
    render(<MatchCard item={makeItem({ distanceKm: null })} />);

    expect(screen.queryByTestId("match-card-distance")).toBeNull();
  });

  it('partida gratuita mostra "Gratuito" no link', () => {
    render(
      <MatchCard
        item={makeItem({ isFree: true, pricePerParticipant: null })}
      />,
    );

    expect(screen.getByTestId("match-card-price")).toHaveTextContent(
      "Gratuito",
    );
  });
});

describe("MatchCard: selo de destaque (spec 0029)", () => {
  it("mostra 'Destaque' só quando o organizador tem assinatura vigente", () => {
    const { rerender } = render(
      <MatchCard item={makeItem({ isFeatured: true })} />,
    );
    expect(screen.getByTestId("match-card-featured")).toHaveTextContent(
      "Destaque",
    );

    rerender(<MatchCard item={makeItem({ isFeatured: false })} />);
    expect(screen.queryByTestId("match-card-featured")).not.toBeInTheDocument();

    rerender(<MatchCard item={makeItem()} />);
    expect(screen.queryByTestId("match-card-featured")).not.toBeInTheDocument();
  });
});

describe("MatchCard: vagas já preenchidas (spec 0033)", () => {
  it("15 vagas com 8 preenchidas mostra 'Faltam 7' (availableSlots já desconta as externas)", () => {
    render(
      <MatchCard item={makeItem({ totalCapacity: 15, availableSlots: 7 })} />,
    );
    expect(screen.getByTestId("match-card-vagas")).toHaveTextContent(
      "Faltam 7",
    );
  });
});
