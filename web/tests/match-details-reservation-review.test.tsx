import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { installDuplicateKeyGuard } from "./support/duplicate-key-guard";
import {
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { MatchDetailsView } from "@/app/matches/[id]/match-details-view";
import { clearSearchLocation } from "@/lib/search-location";

/**
 * Tester, Fatia 3 da spec 0011 (`.plans/0011-reservation-manual-review-cancellation-plan.md`),
 * nível de componente: painel do organizador (lista, aprovar, rejeitar, remover,
 * erros, recarga), cancelamento da própria vaga pelo participante e aviso de
 * desfecho (Rejected/Removed).
 *
 * Fetch roteado por chave (método + caminho + status/página), não por ordem de
 * chamada: a tela dispara detalhes e lista em paralelo, então a ordem não é
 * estável. Cada chave tem uma fila de respostas-fábrica (a última se repete).
 * Detalhes/fixture espelham `tests/match-details.test.tsx`.
 */

const USER_ID = "11111111-2222-3333-4444-555555555555";
const EMAIL = "maria@example.com";
const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCCURRENCE_ID = "aaaaaaaa-0000-0000-0000-000000000001";
const DETAILS_PATH = `/api/v1/matches/${MATCH_ID}`;
const LIST_PATH = `${DETAILS_PATH}/occurrences/${OCCURRENCE_ID}/reservations`;
const RESERVE_PATH = LIST_PATH;
const PINNED_NOW = new Date("2026-12-07T15:00:00Z");
const FUTURE_STARTS = "2026-12-20T22:00:00+00:00";
const PAST_STARTS = "2026-12-06T22:00:00+00:00";
const ADDRESS = { street: "Rua das Flores, 100", zipCode: "01310100" };

const RES_A = "aaaa0001-0000-0000-0000-000000000001";
const RES_B = "bbbb0002-0000-0000-0000-000000000002";
const RES_ORG = "cccc0003-0000-0000-0000-000000000003";
const RES_ME = "dddd0004-0000-0000-0000-000000000004";

const GENERIC_CANCEL_ERROR =
  "Não deu pra cancelar sua vaga agora. Tente de novo.";

const replaceMock = vi.fn();
const pushMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: pushMock }),
  useSearchParams: () => new URLSearchParams(),
}));

type AuthValue =
  | {
      status: "authenticated";
      user: { id: string; email: string };
      logout: () => void;
    }
  | { status: "anonymous"; user: null; logout: () => void };

const logoutMock = vi.fn();

let currentAuth: AuthValue = {
  status: "authenticated",
  user: { id: USER_ID, email: EMAIL },
  logout: logoutMock,
};

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => currentAuth,
}));

function jsonResponse(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function detailsBody(overrides: Partial<Record<string, unknown>> = {}) {
  return {
    matchId: MATCH_ID,
    occurrenceId: OCCURRENCE_ID,
    name: "Pelada da Quarta",
    description: null,
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    minAge: null,
    maxAge: null,
    isFree: false,
    pricePerParticipant: 20,
    approvalMode: "Manual",
    additionalInstructions: null,
    startsAt: FUTURE_STARTS,
    endsAt: "2026-12-20T23:30:00+00:00",
    totalCapacity: 10,
    minimumPlayers: 5,
    availableSlots: 8,
    confirmedCount: 2,
    myReservationStatus: null,
    myReservationId: null,
    isOrganizer: false,
    myLastOutcome: null,
    address: null,
    organizerDisplayName: "Rafael M.",
    neighborhood: "Centro",
    city: "São Paulo",
    state: "SP",
    distanceKm: null,
    coverImageUrl: "/brand/match-cover-fallback.svg",
    ...overrides,
  };
}

// ---------------------------------------------------------------------------
// Roteamento do fetch por chave.
// ---------------------------------------------------------------------------

type Factory = () => Response | Promise<Response>;

const queues = new Map<string, Factory[]>();
const calls: string[] = [];

/** Define as respostas de uma chave (uma por chamada; a última se repete). */
function reply(key: string, ...factories: Factory[]) {
  queues.set(key, factories);
}

function keyOf(url: string, init?: RequestInit): string {
  const method = init?.method ?? "GET";
  const [path, query = ""] = url.split("?");
  if (method === "GET" && path === DETAILS_PATH) {
    return "GET details";
  }
  if (method === "GET" && path === LIST_PATH) {
    const params = new URLSearchParams(query);
    return `GET list:${params.get("status")}:${params.get("page")}`;
  }
  const action =
    /\/reservations\/([^/]+)\/(approve|reject|remove|cancel)$/.exec(path);
  if (method === "POST" && action) {
    return `POST ${action[2]}:${action[1]}`;
  }
  if (method === "POST" && path === RESERVE_PATH) {
    return "POST reserve";
  }
  return `${method} ${path}`;
}

function keyCount(key: string): number {
  return calls.filter((call) => call === key).length;
}

let fetchMock: ReturnType<typeof vi.fn>;

function installRouter() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const key = keyOf(String(url), init);
    calls.push(key);
    const queue = queues.get(key);
    if (queue === undefined || queue.length === 0) {
      return Promise.reject(new Error(`fetch não mapeado: ${key}`));
    }
    const factory = queue.length > 1 ? queue.shift()! : queue[0];
    return Promise.resolve().then(factory);
  });
}

// Fábricas de resposta (cada uma cria um Response novo a cada chamada).
const details =
  (overrides: Partial<Record<string, unknown>> = {}): Factory =>
  () =>
    jsonResponse(detailsBody(overrides));

const listPage =
  (items: unknown[], hasNextPage = false, page = 1): Factory =>
  () =>
    jsonResponse({ items, page, pageSize: 20, hasNextPage });

const ok: Factory = () => new Response(null, { status: 200 });

const fail =
  (code: string, status: number): Factory =>
  () =>
    jsonResponse(
      { type: `https://fecha11.app/errors/${code}`, title: code, status },
      status,
    );

function item(
  reservationId: string,
  displayName: string,
  status: "Pending" | "Confirmed",
  isOrganizer = false,
) {
  return {
    reservationId,
    displayName,
    status,
    createdAt: "2026-12-06T12:00:00+00:00",
    isOrganizer,
  };
}

async function renderView() {
  render(<MatchDetailsView matchId={MATCH_ID} />);
  await screen.findByTestId("match-details-name");
}

function panelFeedback() {
  return screen.getByTestId("organizer-panel-feedback");
}

beforeEach(() => {
  replaceMock.mockReset();
  pushMock.mockReset();
  logoutMock.mockReset();
  currentAuth = {
    status: "authenticated",
    user: { id: USER_ID, email: EMAIL },
    logout: logoutMock,
  };
  clearSearchLocation();
  queues.clear();
  calls.length = 0;
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(PINNED_NOW);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
  installRouter();
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
  clearSearchLocation();
});

// ---------------------------------------------------------------------------
// Painel do organizador
// ---------------------------------------------------------------------------

installDuplicateKeyGuard();

describe("painel do organizador (spec 0011, Fatia 3)", () => {
  it("não aparece nem busca a lista quando isOrganizer é false", async () => {
    reply("GET details", details({ isOrganizer: false }));

    await renderView();

    expect(screen.queryByTestId("match-details-organizer-panel")).toBeNull();
    expect(calls.some((call) => call.startsWith("GET list"))).toBe(false);
  });

  it("aparece com isOrganizer true e carrega a aba Pendentes (status=Pending, page=1)", async () => {
    reply("GET details", details({ isOrganizer: true }));
    reply("GET list:Pending:1", listPage([item(RES_A, "Carlos", "Pending")]));

    await renderView();

    expect(
      await screen.findByTestId(`reservation-item-${RES_A}`),
    ).toHaveTextContent("Carlos");
    expect(screen.getByTestId("match-details-organizer-panel")).toBeVisible();
    expect(keyCount("GET list:Pending:1")).toBe(1);
  });

  it("mostra 'Carregando…' enquanto a lista não chega", async () => {
    reply("GET details", details({ isOrganizer: true }));
    reply("GET list:Pending:1", () => new Promise<Response>(() => {}));

    await renderView();

    expect(
      await screen.findByTestId("organizer-list-loading"),
    ).toHaveTextContent("Carregando…");
  });

  it('erro da lista mostra "Tentar novamente", que refaz a chamada e carrega os itens', async () => {
    reply("GET details", details({ isOrganizer: true }));
    reply(
      "GET list:Pending:1",
      fail("internal-error", 500),
      listPage([item(RES_A, "Carlos", "Pending")]),
    );

    await renderView();

    const retry = await screen.findByTestId("organizer-list-retry");
    expect(screen.getByTestId("organizer-list-error")).toHaveTextContent(
      "Não foi possível carregar a lista agora. Tente novamente.",
    );
    fireEvent.click(retry);

    expect(
      await screen.findByTestId(`reservation-item-${RES_A}`),
    ).toBeInTheDocument();
    expect(keyCount("GET list:Pending:1")).toBe(2);
    expect(screen.queryByTestId("organizer-list-error")).toBeNull();
  });

  it('lista vazia na aba Pendentes mostra "Nenhum pedido no momento."', async () => {
    reply("GET details", details({ isOrganizer: true }));
    reply("GET list:Pending:1", listPage([]));

    await renderView();

    expect(await screen.findByTestId("organizer-list-empty")).toHaveTextContent(
      "Nenhum pedido no momento.",
    );
  });

  it('lista vazia na aba Confirmados mostra "Nenhum jogador confirmado ainda."', async () => {
    reply("GET details", details({ isOrganizer: true }));
    reply("GET list:Pending:1", listPage([]));
    reply("GET list:Confirmed:1", listPage([]));

    await renderView();
    await screen.findByTestId("organizer-list-empty");
    fireEvent.click(screen.getByTestId("organizer-tab-confirmed"));

    await waitFor(() =>
      expect(screen.getByTestId("organizer-list-empty")).toHaveTextContent(
        "Nenhum jogador confirmado ainda.",
      ),
    );
    expect(keyCount("GET list:Confirmed:1")).toBe(1);
  });

  it('"Carregar mais" busca a página 2 e acrescenta os itens sem trocar os anteriores', async () => {
    reply("GET details", details({ isOrganizer: true }));
    reply(
      "GET list:Pending:1",
      listPage([item(RES_A, "Carlos", "Pending")], true, 1),
    );
    reply(
      "GET list:Pending:2",
      listPage([item(RES_B, "Bruno", "Pending")], false, 2),
    );

    await renderView();
    fireEvent.click(await screen.findByTestId("organizer-list-load-more"));

    expect(
      await screen.findByTestId(`reservation-item-${RES_B}`),
    ).toBeInTheDocument();
    expect(screen.getByTestId(`reservation-item-${RES_A}`)).toBeInTheDocument();
    expect(screen.queryByTestId("organizer-list-load-more")).toBeNull();
  });

  it("aprovar com sucesso: confirma a ação, recarrega a lista e os detalhes", async () => {
    reply("GET details", details({ isOrganizer: true }));
    reply(
      "GET list:Pending:1",
      listPage([item(RES_A, "Carlos", "Pending")]),
      listPage([]),
    );
    reply("POST approve:" + RES_A, ok);

    await renderView();
    const detailsBefore = keyCount("GET details");
    fireEvent.click(await screen.findByTestId(`reservation-approve-${RES_A}`));

    await within(panelFeedback()).findByText(
      "Pedido aprovado. A vaga foi confirmada.",
    );
    await waitFor(() => expect(keyCount("GET list:Pending:1")).toBe(2));
    await waitFor(() =>
      expect(keyCount("GET details")).toBeGreaterThan(detailsBefore),
    );
    expect(screen.queryByTestId(`reservation-item-${RES_A}`)).toBeNull();
    expect(await screen.findByTestId("organizer-list-empty")).toBeVisible();
  });

  it("rejeitar com sucesso: mostra 'Pedido rejeitado.' e recarrega a lista e os detalhes", async () => {
    reply("GET details", details({ isOrganizer: true }));
    reply(
      "GET list:Pending:1",
      listPage([item(RES_A, "Carlos", "Pending")]),
      listPage([]),
    );
    reply("POST reject:" + RES_A, ok);

    await renderView();
    const detailsBefore = keyCount("GET details");
    fireEvent.click(await screen.findByTestId(`reservation-reject-${RES_A}`));

    await within(panelFeedback()).findByText("Pedido rejeitado.");
    await waitFor(() => expect(keyCount("GET list:Pending:1")).toBe(2));
    await waitFor(() =>
      expect(keyCount("GET details")).toBeGreaterThan(detailsBefore),
    );
    expect(keyCount("POST reject:" + RES_A)).toBe(1);
  });

  it("remover: pede confirmação sem POST, e só depois do 'Sim, remover' envia e recarrega", async () => {
    reply("GET details", details({ isOrganizer: true, confirmedCount: 2 }));
    reply("GET list:Pending:1", listPage([]));
    reply(
      "GET list:Confirmed:1",
      listPage([item(RES_B, "Bruno", "Confirmed")]),
      listPage([]),
    );
    reply("POST remove:" + RES_B, ok);

    await renderView();
    await screen.findByTestId("organizer-list-empty");
    fireEvent.click(screen.getByTestId("organizer-tab-confirmed"));
    fireEvent.click(await screen.findByTestId(`reservation-remove-${RES_B}`));

    expect(
      screen.getByTestId(`reservation-remove-confirm-${RES_B}`),
    ).toBeInTheDocument();
    expect(keyCount("POST remove:" + RES_B)).toBe(0);

    fireEvent.click(screen.getByTestId(`reservation-remove-confirm-${RES_B}`));

    await within(panelFeedback()).findByText(
      "Jogador removido. A vaga voltou a ficar livre.",
    );
    await waitFor(() => expect(keyCount("GET list:Confirmed:1")).toBe(2));
    expect(keyCount("POST remove:" + RES_B)).toBe(1);
  });

  it('remover: "Voltar" fecha a confirmação sem enviar POST', async () => {
    reply("GET details", details({ isOrganizer: true, confirmedCount: 2 }));
    reply("GET list:Pending:1", listPage([]));
    reply(
      "GET list:Confirmed:1",
      listPage([item(RES_B, "Bruno", "Confirmed")]),
    );

    await renderView();
    await screen.findByTestId("organizer-list-empty");
    fireEvent.click(screen.getByTestId("organizer-tab-confirmed"));
    fireEvent.click(await screen.findByTestId(`reservation-remove-${RES_B}`));
    fireEvent.click(screen.getByTestId(`reservation-remove-dismiss-${RES_B}`));

    expect(
      screen.queryByTestId(`reservation-remove-confirm-${RES_B}`),
    ).toBeNull();
    expect(keyCount("POST remove:" + RES_B)).toBe(0);
  });

  it("o próprio organizador aparece como '(organizador)' e não tem botão de remover", async () => {
    reply("GET details", details({ isOrganizer: true, confirmedCount: 1 }));
    reply("GET list:Pending:1", listPage([]));
    reply(
      "GET list:Confirmed:1",
      listPage([item(RES_ORG, "Rafael M.", "Confirmed", true)]),
    );

    await renderView();
    await screen.findByTestId("organizer-list-empty");
    fireEvent.click(screen.getByTestId("organizer-tab-confirmed"));

    const row = await screen.findByTestId(`reservation-item-${RES_ORG}`);
    expect(row).toHaveTextContent("(organizador)");
    expect(screen.queryByTestId(`reservation-remove-${RES_ORG}`)).toBeNull();
  });

  it("partida encerrada: lista é lida, mas não há botões de aprovar/rejeitar/remover", async () => {
    reply("GET details", details({ isOrganizer: true, startsAt: PAST_STARTS }));
    reply("GET list:Pending:1", listPage([item(RES_A, "Carlos", "Pending")]));

    await renderView();

    expect(
      await screen.findByTestId(`reservation-item-${RES_A}`),
    ).toBeInTheDocument();
    expect(screen.queryByTestId(`reservation-approve-${RES_A}`)).toBeNull();
    expect(screen.queryByTestId(`reservation-reject-${RES_A}`)).toBeNull();
  });

  it("409 reservation-not-pending: 'já processado', recarrega lista e detalhes", async () => {
    reply("GET details", details({ isOrganizer: true }));
    reply(
      "GET list:Pending:1",
      listPage([item(RES_A, "Carlos", "Pending")]),
      listPage([]),
    );
    reply("POST approve:" + RES_A, fail("reservation-not-pending", 409));

    await renderView();
    const detailsBefore = keyCount("GET details");
    fireEvent.click(await screen.findByTestId(`reservation-approve-${RES_A}`));

    await within(panelFeedback()).findByText(
      "Esse pedido já foi respondido. Atualizamos a lista.",
    );
    await waitFor(() => expect(keyCount("GET list:Pending:1")).toBe(2));
    await waitFor(() =>
      expect(keyCount("GET details")).toBeGreaterThan(detailsBefore),
    );
  });

  it("duplo clique em aprovar envia exatamente 1 POST enquanto a primeira chamada está em voo", async () => {
    let resolvePost: (response: Response) => void = () => {};
    reply("GET details", details({ isOrganizer: true }));
    reply(
      "GET list:Pending:1",
      listPage([item(RES_A, "Carlos", "Pending")]),
      listPage([]),
    );
    reply(
      "POST approve:" + RES_A,
      () =>
        new Promise<Response>((resolve) => {
          resolvePost = resolve;
        }),
    );

    await renderView();
    const button = await screen.findByTestId(`reservation-approve-${RES_A}`);
    fireEvent.click(button);
    fireEvent.click(button);

    await waitFor(() => expect(keyCount("POST approve:" + RES_A)).toBe(1));
    resolvePost(new Response(null, { status: 200 }));

    await within(panelFeedback()).findByText(
      "Pedido aprovado. A vaga foi confirmada.",
    );
    expect(keyCount("POST approve:" + RES_A)).toBe(1);
  });

  // Códigos de erro de aprovar (mensagem certa + recarga quando for "estado mudou").
  it.each([
    [
      "occurrence-full",
      409,
      "Time completo. Não há vaga livre para aprovar esse pedido.",
      true,
    ],
    [
      "occurrence-closed",
      409,
      "Essa partida já foi encerrada ou cancelada.",
      true,
    ],
    [
      "age-not-allowed",
      422,
      "Esse jogador está fora da faixa de idade da partida.",
      false,
    ],
    [
      "birth-date-required",
      422,
      "Esse jogador ainda não informou a data de nascimento, exigida por essa partida.",
      false,
    ],
    [
      "not-organizer",
      403,
      "Só o organizador da partida pode fazer isso.",
      false,
    ],
  ])(
    "aprovar com %s (%i) mostra a mensagem certa",
    async (code, status, message, reloads) => {
      reply("GET details", details({ isOrganizer: true }));
      reply("GET list:Pending:1", listPage([item(RES_A, "Carlos", "Pending")]));
      reply("POST approve:" + RES_A, fail(code, status));

      await renderView();
      fireEvent.click(
        await screen.findByTestId(`reservation-approve-${RES_A}`),
      );

      await within(panelFeedback()).findByText(message);
      expect(panelFeedback()).not.toHaveTextContent("Confirme seu e-mail");
      if (reloads) {
        await waitFor(() => expect(keyCount("GET list:Pending:1")).toBe(2));
      } else {
        expect(keyCount("GET list:Pending:1")).toBe(1);
      }
    },
  );

  it("rejeitar com 403 de e-mail não verificado mostra a mensagem de confirmação com link", async () => {
    reply("GET details", details({ isOrganizer: true }));
    reply("GET list:Pending:1", listPage([item(RES_A, "Carlos", "Pending")]));
    reply("POST reject:" + RES_A, fail("email-not-verified", 403));

    await renderView();
    fireEvent.click(await screen.findByTestId(`reservation-reject-${RES_A}`));

    await within(panelFeedback()).findByText(
      "Confirme seu e-mail para gerenciar pedidos.",
    );
    const link = within(panelFeedback()).getByRole("link", {
      name: "Confirmar e-mail",
    });
    expect(link).toHaveAttribute("href", "/verifique-seu-email");
  });

  it('remover com cannot-remove-organizer (409) mostra "O organizador não pode ser removido"', async () => {
    reply("GET details", details({ isOrganizer: true, confirmedCount: 2 }));
    reply("GET list:Pending:1", listPage([]));
    reply(
      "GET list:Confirmed:1",
      listPage([item(RES_B, "Bruno", "Confirmed")]),
    );
    reply("POST remove:" + RES_B, fail("cannot-remove-organizer", 409));

    await renderView();
    await screen.findByTestId("organizer-list-empty");
    fireEvent.click(screen.getByTestId("organizer-tab-confirmed"));
    fireEvent.click(await screen.findByTestId(`reservation-remove-${RES_B}`));
    fireEvent.click(screen.getByTestId(`reservation-remove-confirm-${RES_B}`));

    await within(panelFeedback()).findByText(
      "O organizador não pode ser removido da própria partida.",
    );
  });

  it("erro de rede no POST de aprovar mostra a mensagem genérica e o botão volta a funcionar", async () => {
    reply("GET details", details({ isOrganizer: true }));
    reply("GET list:Pending:1", listPage([item(RES_A, "Carlos", "Pending")]));
    reply("POST approve:" + RES_A, () =>
      Promise.reject(new TypeError("Failed to fetch")),
    );

    await renderView();
    fireEvent.click(await screen.findByTestId(`reservation-approve-${RES_A}`));

    await within(panelFeedback()).findByText(
      "Não deu pra concluir agora. Tente de novo.",
    );
    await waitFor(() =>
      expect(screen.getByTestId(`reservation-approve-${RES_A}`)).toBeEnabled(),
    );
  });
});

// ---------------------------------------------------------------------------
// Participante: cancelar a própria vaga e aviso de desfecho
// ---------------------------------------------------------------------------

describe("cancelar a própria vaga (spec 0011, Fatia 3)", () => {
  const CANCEL_PATH_KEY = `POST cancel:${RES_ME}`;

  it("mostra 'Cancelar vaga' com reserva ativa; a confirmação só envia o POST depois de 'Sim, cancelar vaga'", async () => {
    reply(
      "GET details",
      details({
        myReservationStatus: "Pending",
        myReservationId: RES_ME,
        approvalMode: "Manual",
      }),
    );
    reply(CANCEL_PATH_KEY, ok);

    await renderView();
    fireEvent.click(
      await screen.findByTestId("match-details-cancel-reservation"),
    );

    expect(
      screen.getByTestId("match-details-cancel-reservation-confirm"),
    ).toHaveTextContent("Sim, cancelar vaga");
    expect(keyCount(CANCEL_PATH_KEY)).toBe(0);
  });

  it("participante confirmado vê o próprio pagamento e o aviso de fora do app (spec 0028)", async () => {
    reply(
      "GET details",
      details({
        myReservationStatus: "Confirmed",
        myReservationId: RES_ME,
        myPaymentStatus: "Paid",
      }),
    );

    await renderView();

    expect(
      (await screen.findByTestId("match-details-payment-status")).textContent,
    ).toBe("Pago");
    expect(screen.getByTestId("match-details-payment").textContent).toContain(
      "fora do app",
    );
  });

  it("sem myPaymentStatus (gratuita, organizador, não confirmado): sem linha de pagamento", async () => {
    reply(
      "GET details",
      details({
        myReservationStatus: "Confirmed",
        myReservationId: RES_ME,
        myPaymentStatus: null,
      }),
    );

    await renderView();
    await screen.findByTestId("match-details-cancel-reservation");

    expect(screen.queryByTestId("match-details-payment")).toBeNull();
  });

  it('"Voltar" na confirmação de cancelamento não envia POST', async () => {
    reply(
      "GET details",
      details({ myReservationStatus: "Confirmed", myReservationId: RES_ME }),
    );

    await renderView();
    fireEvent.click(
      await screen.findByTestId("match-details-cancel-reservation"),
    );
    fireEvent.click(
      screen.getByTestId("match-details-cancel-reservation-dismiss"),
    );

    expect(
      screen.queryByTestId("match-details-cancel-reservation-confirm"),
    ).toBeNull();
    expect(
      screen.getByTestId("match-details-cancel-reservation"),
    ).toBeVisible();
    expect(keyCount(CANCEL_PATH_KEY)).toBe(0);
  });

  it('sucesso: volta a "Quero jogar" habilitado e mostra o feedback de vaga cancelada', async () => {
    reply(
      "GET details",
      details({
        approvalMode: "Automatic",
        myReservationStatus: "Confirmed",
        myReservationId: RES_ME,
        address: ADDRESS,
        confirmedCount: 3,
      }),
      details({ approvalMode: "Automatic", confirmedCount: 2 }),
    );
    reply(CANCEL_PATH_KEY, ok);

    await renderView();
    fireEvent.click(
      await screen.findByTestId("match-details-cancel-reservation"),
    );
    fireEvent.click(
      screen.getByTestId("match-details-cancel-reservation-confirm"),
    );

    await within(
      screen.getByTestId("match-details-reserve-feedback"),
    ).findByText("Vaga cancelada. Você pode pedir de novo quando quiser.");
    expect(screen.getByTestId("match-details-reserve")).toHaveTextContent(
      "Quero jogar",
    );
    expect(screen.getByTestId("match-details-reserve")).toBeEnabled();
    expect(screen.queryByTestId("match-details-cancel-reservation")).toBeNull();
    expect(keyCount(CANCEL_PATH_KEY)).toBe(1);
    await waitFor(() => expect(keyCount("GET details")).toBe(2));
  });

  it.each([
    [
      "reservation-not-active",
      409,
      "Sua vaga já não está ativa. Atualizamos a tela.",
    ],
    [
      "reservation-not-found",
      404,
      "Reserva não encontrada. Atualizamos a tela.",
    ],
    ["occurrence-closed", 409, "Essa partida já foi encerrada ou cancelada."],
  ])(
    "erro %s (%i) mostra a mensagem certa e recarrega os detalhes",
    async (code, status, message) => {
      reply(
        "GET details",
        details({ myReservationStatus: "Confirmed", myReservationId: RES_ME }),
        details({ myReservationStatus: null, myReservationId: null }),
      );
      reply(CANCEL_PATH_KEY, fail(code, status));

      await renderView();
      fireEvent.click(
        await screen.findByTestId("match-details-cancel-reservation"),
      );
      fireEvent.click(
        screen.getByTestId("match-details-cancel-reservation-confirm"),
      );

      await within(
        screen.getByTestId("match-details-reserve-feedback"),
      ).findByText(message);
      await waitFor(() => expect(keyCount("GET details")).toBe(2));
    },
  );

  it("erro genérico (5xx) do cancelamento mostra a mensagem genérica e não recarrega", async () => {
    reply(
      "GET details",
      details({ myReservationStatus: "Confirmed", myReservationId: RES_ME }),
    );
    reply(CANCEL_PATH_KEY, fail("internal-error", 500));

    await renderView();
    fireEvent.click(
      await screen.findByTestId("match-details-cancel-reservation"),
    );
    fireEvent.click(
      screen.getByTestId("match-details-cancel-reservation-confirm"),
    );

    await within(
      screen.getByTestId("match-details-reserve-feedback"),
    ).findByText(GENERIC_CANCEL_ERROR);
    expect(keyCount("GET details")).toBe(1);
  });

  it("com a ocorrência encerrada (startsAt passado) o botão de cancelar não aparece", async () => {
    reply(
      "GET details",
      details({
        startsAt: PAST_STARTS,
        myReservationStatus: "Confirmed",
        myReservationId: RES_ME,
      }),
    );

    await renderView();

    expect(screen.queryByTestId("match-details-cancel-reservation")).toBeNull();
  });

  it("sem myReservationId o botão de cancelar não aparece, mesmo com reserva ativa", async () => {
    reply(
      "GET details",
      details({ myReservationStatus: "Pending", myReservationId: null }),
    );

    await renderView();

    expect(screen.queryByTestId("match-details-cancel-reservation")).toBeNull();
  });
});

describe("aviso de desfecho do pedido (spec 0011, Fatia 3)", () => {
  it("Rejected sem reserva ativa mostra 'Seu pedido não foi aceito desta vez.'", async () => {
    reply("GET details", details({ myLastOutcome: "Rejected" }));

    await renderView();

    expect(
      screen.getByTestId("match-details-outcome-notice"),
    ).toHaveTextContent("Seu pedido não foi aceito desta vez.");
  });

  it("Removed sem reserva ativa mostra 'Você foi removido desta partida.'", async () => {
    reply("GET details", details({ myLastOutcome: "Removed" }));

    await renderView();

    expect(
      screen.getByTestId("match-details-outcome-notice"),
    ).toHaveTextContent("Você foi removido desta partida.");
  });

  it("Cancelled (myLastOutcome null) não mostra aviso", async () => {
    reply("GET details", details({ myLastOutcome: null }));

    await renderView();

    expect(screen.queryByTestId("match-details-outcome-notice")).toBeNull();
  });

  it("com reserva ativa o aviso de desfecho some, mesmo que myLastOutcome venha preenchido", async () => {
    reply(
      "GET details",
      details({
        myLastOutcome: "Rejected",
        myReservationStatus: "Pending",
        myReservationId: RES_ME,
      }),
    );

    await renderView();

    expect(screen.queryByTestId("match-details-outcome-notice")).toBeNull();
  });

  it("campos novos ausentes (undefined, contrato antigo) não quebram a tela", async () => {
    const legacy: Record<string, unknown> = { ...detailsBody() };
    delete legacy.myReservationId;
    delete legacy.isOrganizer;
    delete legacy.myLastOutcome;
    reply("GET details", () => jsonResponse(legacy));

    await renderView();

    expect(screen.getByTestId("match-details-name")).toHaveTextContent(
      "Pelada da Quarta",
    );
    expect(screen.queryByTestId("match-details-organizer-panel")).toBeNull();
    expect(screen.queryByTestId("match-details-cancel-reservation")).toBeNull();
    expect(screen.queryByTestId("match-details-outcome-notice")).toBeNull();
    expect(calls.some((call) => call.startsWith("GET list"))).toBe(false);
  });
});

// ---------------------------------------------------------------------------
// Tester (Haiku): sessão expirada no painel e confirmações com "Voltar".
// ---------------------------------------------------------------------------

describe("painel do organizador: 401 e confirmações (spec 0011, Fatia 3 — tester)", () => {
  // Spec 0013 (A3): o painel do organizador agora devolve à ocorrência exibida.
  const LOGIN_RETURN = `/login?redirect=${encodeURIComponent(`/matches/${MATCH_ID}?occurrenceId=${OCCURRENCE_ID}`)}`;
  const unauthorized: Factory = () => new Response("", { status: 401 });

  it("401 na lista do organizador manda para /login com retorno à partida", async () => {
    reply("GET details", details({ isOrganizer: true }));
    reply("GET list:Pending:1", unauthorized);
    // apiFetch tenta renovar a sessão; a renovação também falha.
    reply("POST /api/v1/auth/refresh", unauthorized);

    render(<MatchDetailsView matchId={MATCH_ID} />);

    await waitFor(() => expect(replaceMock).toHaveBeenCalledWith(LOGIN_RETURN));
  });

  it("401 numa ação do organizador (aprovar) manda para /login com retorno à partida", async () => {
    reply("GET details", details({ isOrganizer: true }));
    reply("GET list:Pending:1", listPage([item(RES_A, "Carlos", "Pending")]));
    reply(`POST approve:${RES_A}`, unauthorized);
    reply("POST /api/v1/auth/refresh", unauthorized);

    await renderView();
    fireEvent.click(await screen.findByTestId(`reservation-approve-${RES_A}`));

    await waitFor(() => expect(replaceMock).toHaveBeenCalledWith(LOGIN_RETURN));
    expect(keyCount(`POST approve:${RES_A}`)).toBe(1);
  });

  it("remover: ao enviar, a confirmação fecha (não há 'Voltar' disponível) e o POST sai uma única vez", async () => {
    reply("GET details", details({ isOrganizer: true, confirmedCount: 2 }));
    reply("GET list:Pending:1", listPage([]));
    reply(
      "GET list:Confirmed:1",
      listPage([item(RES_B, "Bruno", "Confirmed")]),
    );
    // Resposta que nunca chega: mantém o envio em andamento.
    reply(`POST remove:${RES_B}`, () => new Promise<Response>(() => {}));

    await renderView();
    await screen.findByTestId("organizer-list-empty");
    fireEvent.click(screen.getByTestId("organizer-tab-confirmed"));
    fireEvent.click(await screen.findByTestId(`reservation-remove-${RES_B}`));
    fireEvent.click(screen.getByTestId(`reservation-remove-confirm-${RES_B}`));

    await waitFor(() => expect(keyCount(`POST remove:${RES_B}`)).toBe(1));
    expect(
      screen.queryByTestId(`reservation-remove-confirm-${RES_B}`),
    ).toBeNull();
    expect(
      screen.queryByTestId(`reservation-remove-dismiss-${RES_B}`),
    ).toBeNull();
  });

  it("cancelar vaga: ao enviar, a confirmação fecha (não há 'Voltar' disponível) e o POST sai uma única vez", async () => {
    reply(
      "GET details",
      details({ myReservationStatus: "Confirmed", myReservationId: RES_ME }),
    );
    reply(`POST cancel:${RES_ME}`, () => new Promise<Response>(() => {}));

    await renderView();
    fireEvent.click(
      await screen.findByTestId("match-details-cancel-reservation"),
    );
    fireEvent.click(
      screen.getByTestId("match-details-cancel-reservation-confirm"),
    );

    await waitFor(() => expect(keyCount(`POST cancel:${RES_ME}`)).toBe(1));
    expect(
      screen.queryByTestId("match-details-cancel-reservation-confirm"),
    ).toBeNull();
    expect(
      screen.queryByTestId("match-details-cancel-reservation-dismiss"),
    ).toBeNull();
  });
});
