import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import {
  OrganizedCard,
  type MyOrganizedItem,
} from "@/app/minhas-partidas/my-matches-section";

/**
 * Tester, Fatia 7 (R10a, R18): ação "Compartilhar" no cartão da aba
 * "Organizadas". Presente em partida/data ativa, ausente quando a data ou a
 * partida está cancelada, e abre o painel com o link curto e "Gerar novo link".
 */

vi.mock("@/lib/session", () => ({
  apiFetch: vi.fn(),
}));

const OCC = "aaaaaaaa-0000-0000-0000-000000000001";
const MATCH = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const ORIGIN = window.location.origin;

function item(overrides: Partial<MyOrganizedItem> = {}): MyOrganizedItem {
  return {
    matchId: MATCH,
    occurrenceId: OCC,
    name: "Pelada da Quarta",
    sportCategoryId: "Futsal",
    startsAt: "2026-12-23T22:00:00Z",
    city: "São Paulo",
    state: "SP",
    matchStatus: "Active",
    occurrenceStatus: "Active",
    totalCapacity: 10,
    confirmedCount: 4,
    availableSlots: 6,
    pendingCount: 0,
    shareCode: "abcdefgh",
    neighborhood: "Pinheiros",
    isSeries: true,
    ...overrides,
  };
}

function renderCard(
  overrides: Partial<MyOrganizedItem> = {},
  shareCode?: string,
) {
  return render(
    <OrganizedCard
      item={item(overrides)}
      allowPendingLink={false}
      shareCode={shareCode}
    />,
  );
}

describe("OrganizedCard: ação Compartilhar", () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it("partida e data ativas mostram 'Compartilhar'", () => {
    renderCard();
    expect(screen.getByTestId(`my-organized-share-${OCC}`)).toHaveTextContent(
      "Compartilhar",
    );
  });

  it("data cancelada não mostra 'Compartilhar'", () => {
    renderCard({ occurrenceStatus: "Cancelled" });
    expect(screen.queryByTestId(`my-organized-share-${OCC}`)).toBeNull();
  });

  it("partida cancelada não mostra 'Compartilhar'", () => {
    renderCard({ matchStatus: "Cancelled" });
    expect(screen.queryByTestId(`my-organized-share-${OCC}`)).toBeNull();
  });

  it("abre o painel com o link curto da data e a opção de gerar novo link", () => {
    renderCard();
    expect(screen.queryByTestId("share-panel")).toBeNull();

    fireEvent.click(screen.getByTestId(`my-organized-share-${OCC}`));

    const panel = screen.getByTestId("share-panel");
    expect(screen.getByTestId("share-panel-url")).toHaveValue(
      `${ORIGIN}/p/abcdefgh?occurrenceId=${OCC}`,
    );
    expect(
      within(panel).getByTestId("share-panel-regenerate"),
    ).toBeInTheDocument();
  });

  it("usa o código vigente quando o organizador já gerou um novo", () => {
    renderCard({}, "zyxwvuts");
    fireEvent.click(screen.getByTestId(`my-organized-share-${OCC}`));
    expect(screen.getByTestId("share-panel-url")).toHaveValue(
      `${ORIGIN}/p/zyxwvuts?occurrenceId=${OCC}`,
    );
  });

  it("série envia occurrenceId no link e o texto do WhatsApp inclui o bairro", () => {
    renderCard({ isSeries: true, neighborhood: "Pinheiros" });
    fireEvent.click(screen.getByTestId(`my-organized-share-${OCC}`));
    expect(screen.getByTestId("share-panel-url")).toHaveValue(
      `${ORIGIN}/p/abcdefgh?occurrenceId=${OCC}`,
    );
    const whatsapp = screen.getByTestId("share-panel-whatsapp");
    const text = decodeURIComponent(
      (whatsapp.getAttribute("href") ?? "").replace(
        /^https:\/\/wa\.me\/\?text=/,
        "",
      ),
    );
    expect(text).toContain("Pinheiros, São Paulo");
    expect(text).toContain(`/p/abcdefgh?occurrenceId=${OCC}`);
    expect(text).not.toContain("Rua");
  });

  it("partida única NÃO envia occurrenceId no link nem no WhatsApp", () => {
    renderCard({ isSeries: false, neighborhood: null });
    fireEvent.click(screen.getByTestId(`my-organized-share-${OCC}`));
    expect(screen.getByTestId("share-panel-url")).toHaveValue(
      `${ORIGIN}/p/abcdefgh`,
    );
    const whatsapp = screen.getByTestId("share-panel-whatsapp");
    expect(
      decodeURIComponent(whatsapp.getAttribute("href") ?? ""),
    ).not.toContain("occurrenceId");
  });

  it("partida única sem bairro usa só a cidade no texto", () => {
    renderCard({ isSeries: false, neighborhood: null });
    fireEvent.click(screen.getByTestId(`my-organized-share-${OCC}`));
    const whatsapp = screen.getByTestId("share-panel-whatsapp");
    const text = decodeURIComponent(
      (whatsapp.getAttribute("href") ?? "").replace(
        /^https:\/\/wa\.me\/\?text=/,
        "",
      ),
    );
    expect(text).toContain("São Paulo");
    expect(text).not.toContain("Pinheiros");
  });
});
