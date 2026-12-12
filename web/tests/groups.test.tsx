import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { GroupsView } from "@/app/grupos/groups-view";
import { GroupView } from "@/app/grupos/[id]/group-view";
import { groupErrorMessage } from "@/lib/groups";

/**
 * Spec 0024 (Fatia 4): telas de grupos em nível de componente. Fetch roteado
 * por método + caminho; auth e navegação simulados.
 */

const GROUP_ID = "aaaaaaaa-0000-0000-0000-000000000001";

const { apiFetch, pushMock, replaceMock } = vi.hoisted(() => ({
  apiFetch: vi.fn(),
  pushMock: vi.fn(),
  replaceMock: vi.fn(),
}));

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetch(...args),
}));
vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: pushMock, replace: replaceMock }),
  useParams: () => ({ id: GROUP_ID }),
}));

let currentAuth: { status: string; user: { id: string } | null };
vi.mock("@/lib/auth-context", () => ({ useAuth: () => currentAuth }));

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
const problem = (status: number, code: string) =>
  json(status, { type: `https://fecha11.app/errors/${code}` });

type Route = () => Response | Promise<Response>;
function route(routes: Record<string, Route>) {
  apiFetch.mockImplementation((path: string, options?: RequestInit) => {
    const key = `${options?.method ?? "GET"} ${path}`;
    const handler = routes[key];
    return Promise.resolve(handler ? handler() : json(404, {}));
  });
}

const detail = (overrides: Record<string, unknown> = {}) => ({
  id: GROUP_ID,
  name: "Turma da Quinta",
  isCreator: true,
  members: [
    { memberId: "m1", displayName: "Ana S.", role: "Creator", isMe: true },
  ],
  invitations: [],
  ...overrides,
});

beforeEach(() => {
  apiFetch.mockReset();
  pushMock.mockReset();
  replaceMock.mockReset();
  currentAuth = { status: "authenticated", user: { id: "u1" } };
});

describe("GroupsView (spec 0024)", () => {
  it("vazio: convite para criar, e criar leva ao grupo", async () => {
    route({
      "GET /api/v1/groups": () => json(200, { items: [] }),
      "GET /api/v1/groups/invitations": () => json(200, { items: [] }),
      "POST /api/v1/groups": () =>
        json(201, {
          id: GROUP_ID,
          name: "Turma",
          isCreator: true,
          memberCount: 1,
        }),
    });
    render(<GroupsView />);

    expect(await screen.findByTestId("groups-empty")).toBeTruthy();
    fireEvent.change(screen.getByTestId("groups-create-name"), {
      target: { value: "Turma" },
    });
    fireEvent.click(screen.getByTestId("groups-create-submit"));

    await waitFor(() =>
      expect(pushMock).toHaveBeenCalledWith(`/grupos/${GROUP_ID}`),
    );
  });

  it("lista grupos e mostra convites com aceitar e recusar", async () => {
    route({
      "GET /api/v1/groups": () =>
        json(200, {
          items: [
            { id: GROUP_ID, name: "Turma", isCreator: false, memberCount: 3 },
          ],
        }),
      "GET /api/v1/groups/invitations": () =>
        json(200, {
          items: [
            {
              groupId: "g2",
              groupName: "Pelada",
              creatorDisplayName: "Bia L.",
              invitedAt: "2026-12-12T10:00:00Z",
            },
          ],
        }),
      "POST /api/v1/groups/g2/invitations/accept": () =>
        new Response(null, { status: 204 }),
    });
    render(<GroupsView />);

    expect(
      (await screen.findByTestId(`group-item-${GROUP_ID}`)).textContent,
    ).toContain("3 pessoas");
    expect(screen.getByTestId("invitation-g2").textContent).toContain("Bia L.");
    fireEvent.click(screen.getByTestId("invitation-accept-g2"));

    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith(
        "/api/v1/groups/g2/invitations/accept",
        expect.objectContaining({ method: "POST" }),
      ),
    );
  });

  it("erro de criação mostra a mensagem específica", async () => {
    route({
      "GET /api/v1/groups": () => json(200, { items: [] }),
      "GET /api/v1/groups/invitations": () => json(200, { items: [] }),
      "POST /api/v1/groups": () => problem(409, "group-limit-reached"),
    });
    render(<GroupsView />);
    await screen.findByTestId("groups-empty");
    fireEvent.change(screen.getByTestId("groups-create-name"), {
      target: { value: "Mais um" },
    });
    fireEvent.click(screen.getByTestId("groups-create-submit"));

    expect((await screen.findByTestId("groups-message")).textContent).toContain(
      "10 grupos",
    );
    expect(pushMock).not.toHaveBeenCalled();
  });

  it("falha de carga mostra erro isolado com retry", async () => {
    route({
      "GET /api/v1/groups": () => json(500, {}),
      "GET /api/v1/groups/invitations": () => json(200, { items: [] }),
    });
    render(<GroupsView />);
    expect(await screen.findByTestId("groups-retry")).toBeTruthy();
  });

  it("anônimo vai para o login", () => {
    currentAuth = { status: "anonymous", user: null };
    render(<GroupsView />);
    expect(replaceMock).toHaveBeenCalledWith("/login?redirect=%2Fgrupos");
    expect(apiFetch).not.toHaveBeenCalled();
  });
});

describe("GroupView (spec 0024)", () => {
  it("criador sozinho vê o convite a convidar e 'Excluir grupo' no lugar de 'Sair'", async () => {
    route({ [`GET /api/v1/groups/${GROUP_ID}`]: () => json(200, detail()) });
    render(<GroupView />);

    expect(await screen.findByTestId("group-empty-hint")).toBeTruthy();
    expect(screen.getByTestId("group-delete")).toBeTruthy();
    expect(screen.queryByTestId("group-leave")).toBeNull();
    expect(screen.queryByTestId("group-remove-m1")).toBeNull();
  });

  it("convidar mostra o erro específico de nome ambíguo e limpa o campo no sucesso", async () => {
    let attempt = 0;
    route({
      [`GET /api/v1/groups/${GROUP_ID}`]: () => json(200, detail()),
      [`POST /api/v1/groups/${GROUP_ID}/invitations`]: () =>
        attempt++ === 0
          ? problem(409, "user-ambiguous")
          : json(201, { memberId: "m2", displayName: "Rafael M." }),
    });
    render(<GroupView />);
    const input = await screen.findByTestId("group-invite-query");

    fireEvent.change(input, { target: { value: "Carlos Silva" } });
    fireEvent.click(screen.getByTestId("group-invite-submit"));
    expect((await screen.findByTestId("group-message")).textContent).toContain(
      "Use o e-mail completo",
    );

    fireEvent.change(input, { target: { value: "rafael@example.com" } });
    fireEvent.click(screen.getByTestId("group-invite-submit"));
    await waitFor(() => expect((input as HTMLInputElement).value).toBe(""));
    // O corpo enviado leva só o texto digitado.
    const body = JSON.parse(
      (
        apiFetch.mock.calls.find((call) => call[1]?.method === "POST") as [
          string,
          RequestInit,
        ]
      )[1].body as string,
    );
    expect(body).toEqual({ query: "Carlos Silva" });
  });

  it("criador com outros membros remove e cancela convite; excluir pede confirmação", async () => {
    route({
      [`GET /api/v1/groups/${GROUP_ID}`]: () =>
        json(
          200,
          detail({
            members: [
              {
                memberId: "m1",
                displayName: "Ana S.",
                role: "Creator",
                isMe: true,
              },
              {
                memberId: "m2",
                displayName: "Bia L.",
                role: "Member",
                isMe: false,
              },
            ],
            invitations: [{ memberId: "i1", displayName: "Rafael M." }],
          }),
        ),
      [`DELETE /api/v1/groups/${GROUP_ID}/members/m2`]: () =>
        new Response(null, { status: 204 }),
      [`DELETE /api/v1/groups/${GROUP_ID}/invitations/i1`]: () =>
        new Response(null, { status: 204 }),
      [`DELETE /api/v1/groups/${GROUP_ID}`]: () =>
        new Response(null, { status: 204 }),
    });
    render(<GroupView />);

    fireEvent.click(await screen.findByTestId("group-remove-m2"));
    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith(
        `/api/v1/groups/${GROUP_ID}/members/m2`,
        expect.objectContaining({ method: "DELETE" }),
      ),
    );
    fireEvent.click(await screen.findByTestId("group-invite-cancel-i1"));
    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith(
        `/api/v1/groups/${GROUP_ID}/invitations/i1`,
        expect.objectContaining({ method: "DELETE" }),
      ),
    );

    fireEvent.click(await screen.findByTestId("group-delete"));
    expect(pushMock).not.toHaveBeenCalled();
    fireEvent.click(screen.getByTestId("group-delete-confirm"));
    await waitFor(() => expect(pushMock).toHaveBeenCalledWith("/grupos"));
  });

  it("membro comum não vê convidar nem remover e sai do grupo", async () => {
    route({
      [`GET /api/v1/groups/${GROUP_ID}`]: () =>
        json(
          200,
          detail({
            isCreator: false,
            members: [
              {
                memberId: "m1",
                displayName: "Ana S.",
                role: "Creator",
                isMe: false,
              },
              {
                memberId: "m2",
                displayName: "Bia L.",
                role: "Member",
                isMe: true,
              },
            ],
          }),
        ),
      [`POST /api/v1/groups/${GROUP_ID}/leave`]: () =>
        new Response(null, { status: 204 }),
    });
    render(<GroupView />);

    await screen.findByTestId("group-members");
    expect(screen.queryByTestId("group-invite-query")).toBeNull();
    expect(screen.queryByTestId("group-remove-m1")).toBeNull();
    expect(screen.queryByTestId("group-delete")).toBeNull();
    fireEvent.click(screen.getByTestId("group-leave"));
    await waitFor(() => expect(pushMock).toHaveBeenCalledWith("/grupos"));
  });

  it("não membro (404) vê 'Grupo não encontrado'", async () => {
    route({});
    render(<GroupView />);
    expect((await screen.findByTestId("group-error")).textContent).toContain(
      "Grupo não encontrado",
    );
  });
});

describe("groupErrorMessage", () => {
  it("traduz os códigos do back e cai no genérico", () => {
    expect(groupErrorMessage("group-full")).toContain("50");
    expect(groupErrorMessage("user-not-found")).toContain("conta verificada");
    expect(groupErrorMessage("creator-cannot-leave")).toContain("criador");
    expect(groupErrorMessage(null)).toContain("Tente de novo");
    expect(groupErrorMessage("desconhecido")).toContain("Tente de novo");
  });
});
