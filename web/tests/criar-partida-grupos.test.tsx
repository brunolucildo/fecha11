import { pickOption } from "./support/pick-option";
import { describe, expect, it, vi, beforeEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import CriarPartidaPage from "@/app/partidas/criar/page";
import { routeApiFetchWithGroups } from "./support/groups-fetch";

/**
 * Convite de grupo na criação da partida (spec 0025, R1/R2/R3): a opção só
 * aparece com grupos; depois do 201 a tela chama o convite de cada grupo
 * escolhido e mostra o resultado por membro (parcial é esperado). Uma falha do
 * convite nunca desfaz a partida criada.
 */

const apiFetchMock = vi.fn();
let groups: unknown[] = [];

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => ({
    status: "authenticated",
    user: { id: "u-1", email: "maria@example.com" },
    login: vi.fn(),
    logout: vi.fn(),
  }),
}));

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) =>
    routeApiFetchWithGroups(apiFetchMock, args, groups),
}));

const MATCH = {
  id: "match-1",
  name: "Pelada de quinta",
  status: "Scheduled",
  occurrenceCount: 1,
  occurrences: [],
  startsAt: "2027-03-10T22:00:00.000Z",
  endsAt: "2027-03-10T23:00:00.000Z",
  addressStreet: "Rua das Flores, 100",
  addressNeighborhood: "Centro",
  addressCity: "São Paulo",
  addressState: "SP",
  coverImageUrl: "/brand/match-cover-fallback.svg",
};

const GROUP = {
  id: "g-1",
  name: "Turma da Quinta",
  isCreator: true,
  memberCount: 3,
};

function json(status: number, body: unknown) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function fillRequiredFields() {
  const set = (id: string, value: string) =>
    fireEvent.change(screen.getByTestId(id), { target: { value } });
  set("criar-partida-name-input", "Pelada de quinta");
  set("criar-partida-sport-category-select", "Futsal");
  set("criar-partida-competition-level-select", "Recreativo");
  set("criar-partida-price-input", "R$ 25,50");
  set("criar-partida-approval-mode-select", "Manual");
  set("criar-partida-start-date-input", "2027-03-10");
  set("criar-partida-start-time-input", "19:00");
  set("criar-partida-duration-select", "60");
  set("criar-partida-total-capacity-input", "10");
  set("criar-partida-minimum-players-input", "5");
  set("criar-partida-address-street-input", "Rua das Flores, 100");
  set("criar-partida-address-neighborhood-input", "Centro");
  set("criar-partida-address-city-input", "São Paulo");
  pickOption("criar-partida-address-state-select", "SP");
  set("criar-partida-address-zip-code-input", "01310-100");
}

describe("CriarPartidaPage: convidar turma (spec 0025)", () => {
  beforeEach(() => {
    apiFetchMock.mockReset();
    groups = [];
  });

  it("não mostra a opção quando o usuário não tem grupos", async () => {
    render(<CriarPartidaPage />);
    await screen.findByTestId("criar-partida-form");

    expect(
      screen.queryByTestId("criar-partida-groups"),
    ).not.toBeInTheDocument();
  });

  it("convida o grupo escolhido depois de criar e mostra o resultado parcial por membro", async () => {
    groups = [GROUP];
    apiFetchMock.mockResolvedValueOnce(json(201, MATCH)).mockResolvedValueOnce(
      json(200, {
        invited: [{ memberId: "m-1", name: "Ana S.", status: "Pending" }],
        notInvited: [
          { memberId: "m-2", name: "Bia L.", reason: "occurrence-full" },
          { memberId: "m-3", name: "Caio R.", reason: "not-eligible" },
        ],
      }),
    );

    render(<CriarPartidaPage />);
    fireEvent.click(await screen.findByTestId("criar-partida-group-g-1"));
    fillRequiredFields();
    fireEvent.click(screen.getByTestId("criar-partida-submit"));

    const result = await screen.findByTestId("criar-partida-group-result-g-1");
    expect(result).toHaveTextContent("Turma da Quinta");
    expect(result).toHaveTextContent(
      "1 convidado(s), aguardando sua aprovação",
    );
    expect(result).toHaveTextContent("Bia L.: sem vaga");
    expect(result).toHaveTextContent("Caio R.: não elegível");

    const [, inviteCall] = apiFetchMock.mock.calls;
    expect(inviteCall[0]).toBe("/api/v1/matches/match-1/group-invites");
    expect(JSON.parse((inviteCall[1] as RequestInit).body as string)).toEqual({
      groupId: "g-1",
    });
  });

  it("falha no convite não desfaz a partida: mostra a partida criada e o erro da turma", async () => {
    groups = [GROUP];
    apiFetchMock.mockResolvedValueOnce(json(201, MATCH)).mockResolvedValueOnce(
      new Response(
        JSON.stringify({
          type: "https://fecha11.app/errors/no-open-occurrence",
        }),
        {
          status: 409,
          headers: { "Content-Type": "application/problem+json" },
        },
      ),
    );

    render(<CriarPartidaPage />);
    fireEvent.click(await screen.findByTestId("criar-partida-group-g-1"));
    fillRequiredFields();
    fireEvent.click(screen.getByTestId("criar-partida-submit"));

    await waitFor(() =>
      expect(
        screen.getByTestId("criar-partida-success-name"),
      ).toHaveTextContent("Pelada de quinta"),
    );
    expect(
      screen.getByTestId("criar-partida-group-result-g-1"),
    ).toHaveTextContent("Essa partida não tem nenhuma data futura aberta.");
  });

  it("sem grupo marcado, não chama o convite", async () => {
    groups = [GROUP];
    apiFetchMock.mockResolvedValueOnce(json(201, MATCH));

    render(<CriarPartidaPage />);
    await screen.findByTestId("criar-partida-group-g-1");
    fillRequiredFields();
    fireEvent.click(screen.getByTestId("criar-partida-submit"));

    await screen.findByTestId("criar-partida-success");
    expect(apiFetchMock).toHaveBeenCalledTimes(1);
    expect(
      screen.queryByTestId("criar-partida-group-results"),
    ).not.toBeInTheDocument();
  });
});
