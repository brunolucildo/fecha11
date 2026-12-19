import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { installDuplicateKeyGuard } from "./support/duplicate-key-guard";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MatchDetailsView } from "@/app/matches/[id]/match-details-view";
import { clearSearchLocation, setSearchLocation } from "@/lib/search-location";

/**
 * Tester, Fatia 2a de `.plans/0009-match-details-plan.md` (R1–R6, nível de
 * componente): tela `/matches/[id]` — redirecionamento de anônimo (sem nenhuma
 * chamada de detalhes), render completo, nenhum dado sensível na tela,
 * estados 404/410/erro (com "Tentar novamente")/carregando, envio de
 * latitude/longitude só quando há localização de busca, e compartilhamento
 * pela própria tela.
 *
 * Mesmo padrão de `tests/explorar.test.tsx`: `next/navigation` e
 * `@/lib/auth-context` mockados; `fetch` global mockado. `apiFetch` é o real
 * (`@/lib/session`), que repassa o caminho relativo e as `RequestInit` ao
 * `fetch`.
 */

const USER_ID = "11111111-2222-3333-4444-555555555555";
const EMAIL = "maria@example.com";
const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const DETAILS_PATH = `/api/v1/matches/${MATCH_ID}`;
const SHARE_TAGLINE = "Faltou jogador? A gente fecha o time.";
const OCCURRENCE_ID = "aaaaaaaa-0000-0000-0000-000000000001";
const RESERVE_PATH = `/api/v1/matches/${MATCH_ID}/occurrences/${OCCURRENCE_ID}/reservations`;
const PINNED_NOW = new Date("2026-12-07T15:00:00Z");
const LOGIN_RETURN = `/login?redirect=${encodeURIComponent(`/matches/${MATCH_ID}`)}`;
const GENERIC_RESERVATION_ERROR =
  "Não deu pra enviar seu pedido agora. Tente de novo.";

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

/** Resposta de detalhes com o contrato de `MatchDetailsResponse` (spec 0009). */
function detailsBody(overrides: Partial<Record<string, unknown>> = {}) {
  return {
    matchId: MATCH_ID,
    occurrenceId: "aaaaaaaa-0000-0000-0000-000000000001",
    name: "Pelada da Quarta",
    description: "Jogo leve, traga colete.",
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    minAge: 18,
    maxAge: 45,
    isFree: false,
    pricePerParticipant: 20,
    approvalMode: "Manual",
    additionalInstructions: "Chegar 10 minutos antes.",
    startsAt: "2026-12-20T22:00:00+00:00",
    endsAt: "2026-12-20T23:30:00+00:00",
    totalCapacity: 10,
    minimumPlayers: 5,
    availableSlots: 10,
    // Contrato da spec 0010 (`GET /api/v1/matches/{id}`): contagem real de
    // confirmados, reserva do usuário logado e endereço só para dono de reserva
    // confirmada/organizador (senão `null`). Teste desatualizado pelo contrato:
    // a fixture antiga não tinha estes campos e a tela quebrava ao ler
    // `address.street` de `undefined`.
    confirmedCount: 0,
    myReservationStatus: null,
    // Spec 0011 (Fatia 3): id da reserva ativa do usuário, flag de organizador
    // e último desfecho (Rejected/Removed) quando não há reserva ativa.
    myReservationId: null,
    isOrganizer: false,
    myLastOutcome: null,
    address: null,
    organizerDisplayName: "Rafael M.",
    neighborhood: "Centro",
    city: "São Paulo",
    state: "SP",
    distanceKm: 2.3,
    coverImageUrl: "/brand/match-cover-fallback.svg",
    ...overrides,
  };
}

/**
 * Campos que a API NUNCA devolve nesta spec (R2/R3). A fixture os inclui de
 * propósito: se a tela os renderizasse, o teste de ausência pegaria.
 */
const FORBIDDEN_FIELDS = {
  addressStreet: "Rua das Flores, 100",
  addressZipCode: "01310-100",
  latitude: -23.5505199,
  longitude: -46.6333094,
  organizerId: "99999999-8888-7777-6666-555555555555",
  organizerEmail: "rafael.mendes@example.com",
  organizerPhone: "11999990000",
};

const FORBIDDEN_TEXTS = [
  "Rua das Flores",
  "01310-100",
  "01310100",
  "-23.5505199",
  "-46.6333094",
  "rafael.mendes@example.com",
  "11999990000",
];

let fetchMock: ReturnType<typeof vi.fn>;

function fetchCalls(): Array<[string, RequestInit | undefined]> {
  return fetchMock.mock.calls as Array<[string, RequestInit | undefined]>;
}

/** Só as chamadas de leitura dos detalhes (exclui o POST de reserva). */
function detailsCalls(): string[] {
  return (
    fetchCalls()
      .filter(([, init]) => (init?.method ?? "GET") === "GET")
      .map(([url]) => String(url))
      .filter((url) => url.startsWith(`/api/v1/matches/${MATCH_ID}`))
      // O chat (spec 0026) tem os próprios GETs; aqui só contam as cargas dos detalhes.
      .filter((url) => !url.includes("/chat"))
  );
}

function renderView() {
  return render(<MatchDetailsView matchId={MATCH_ID} />);
}

installDuplicateKeyGuard();

describe("MatchDetailsView (/matches/[id])", () => {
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
    // Relógio fixo: a regra "partida encerrada" (startsAt <= agora) e o
    // "próximo"/"passado" das fixtures não podem depender da data real do dia
    // em que o teste roda (a fixture de 2026-12-20 viraria "encerrada").
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(PINNED_NOW);

    fetchMock = vi.fn();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    clearSearchLocation();
  });

  describe("visitante anônimo (R4)", () => {
    it("redireciona para o login com o retorno à partida e nunca chama a API de detalhes", async () => {
      currentAuth = { status: "anonymous", user: null, logout: logoutMock };

      renderView();

      await waitFor(() => {
        expect(replaceMock).toHaveBeenCalledWith(
          `/login?redirect=${encodeURIComponent(`/matches/${MATCH_ID}`)}`,
        );
      });
      expect(replaceMock).toHaveBeenCalledWith(
        "/login?redirect=%2Fmatches%2F0f1e2d3c-aaaa-4bbb-8ccc-123456789abc",
      );
      expect(fetchMock).not.toHaveBeenCalled();
      expect(detailsCalls()).toHaveLength(0);
    });

    it("não mostra nenhum dado da partida enquanto anônimo", async () => {
      currentAuth = { status: "anonymous", user: null, logout: logoutMock };

      renderView();

      await waitFor(() => expect(replaceMock).toHaveBeenCalled());
      expect(screen.queryByTestId("match-details-name")).toBeNull();
      expect(screen.queryByTestId("match-details-organizer")).toBeNull();
      expect(screen.queryByTestId("match-details-location")).toBeNull();
      expect(screen.getByTestId("match-details-loading")).toBeInTheDocument();
    });
  });

  describe("render completo (R1, R2, R3)", () => {
    it("vagas já preenchidas (spec 0033): 15 vagas, 7 livres e confirmedCount 1 mostra '8 de 15 confirmados', 8 ocupadas e 7 vazias", async () => {
      fetchMock.mockResolvedValueOnce(
        jsonResponse(
          detailsBody({
            totalCapacity: 15,
            availableSlots: 7,
            confirmedCount: 1,
          }),
        ),
      );

      renderView();

      expect(
        await screen.findByTestId("match-details-confirmed-count"),
      ).toHaveTextContent("8 de 15 confirmados");
      expect(screen.getByTestId("match-details-slots")).toHaveTextContent(
        "7 vagas",
      );
      // 8 ocupadas, todas visíveis (limite é 10), sem "+N".
      expect(screen.getAllByTestId("match-details-filled-slot")).toHaveLength(
        8,
      );
      expect(
        screen.queryByTestId("match-details-more-confirmed"),
      ).not.toBeInTheDocument();
      expect(
        screen.getByTestId("match-details-missing-count"),
      ).toHaveTextContent("faltam 7");
      expect(screen.getAllByTestId("match-details-empty-slot")).toHaveLength(7);
    });

    it("mostra nome, categoria · nível · idade, organizador, data, preço, distância, vagas, descrição, instruções, localização aproximada e o botão desabilitado", async () => {
      fetchMock.mockResolvedValueOnce(jsonResponse(detailsBody()));

      renderView();

      expect(await screen.findByTestId("match-details-name")).toHaveTextContent(
        "Pelada da Quarta",
      );
      expect(screen.getByTestId("match-details-category")).toHaveTextContent(
        "Futsal",
      );
      expect(screen.getByTestId("match-details-level")).toHaveTextContent(
        "Recreativo",
      );
      expect(screen.getByTestId("match-details-age")).toHaveTextContent(
        "18–45",
      );
      expect(screen.getByTestId("match-details-organizer")).toHaveTextContent(
        "Rafael M.",
      );
      // Fixture: startsAt 2026-12-20T22:00Z = 19:00 em America/Sao_Paulo (UTC-3);
      // endsAt 2026-12-20T23:30Z = 20:30 em America/Sao_Paulo.
      const datetime = screen.getByTestId("match-details-datetime");
      expect(datetime).toHaveTextContent("20/12");
      expect(datetime).toHaveTextContent("19:00");
      expect(screen.getByTestId("match-details-endtime").textContent).toBe(
        "–20:30",
      );
      expect(datetime.textContent).toContain("19:00–20:30");
      expect(screen.getByTestId("match-details-price")).toHaveTextContent(
        "R$ 20,00",
      );
      expect(screen.getByTestId("match-details-distance")).toHaveTextContent(
        "2,3 km",
      );
      expect(screen.getByTestId("match-details-slots")).toHaveTextContent(
        "10 vagas",
      );
      expect(screen.getByTestId("match-details-min-players")).toHaveTextContent(
        `mín. ${detailsBody().minimumPlayers} jogadores`,
      );
      expect(screen.getAllByTestId("match-details-empty-slot")).toHaveLength(
        10,
      );
      expect(screen.getByTestId("match-details-description")).toHaveTextContent(
        "Jogo leve, traga colete.",
      );
      expect(
        screen.getByTestId("match-details-instructions"),
      ).toHaveTextContent("Chegar 10 minutos antes.");
      // Fixture tem state "SP": o aviso inclui a UF (spec 0009, ajuste pós-Advisor).
      expect(screen.getByTestId("match-details-location")).toHaveTextContent(
        "Local aproximado: Centro, São Paulo/SP.",
      );
      expect(screen.getByTestId("match-details-location")).toHaveTextContent(
        "O endereço completo aparece quando sua vaga for confirmada.",
      );

      // Teste desatualizado pelo contrato (spec 0010): o botão deixou de ser
      // "Em breve" e agora pede a vaga. Partida manual com vaga = habilitado.
      const reserve = screen.getByTestId("match-details-reserve");
      expect(reserve).toBeEnabled();
      expect(reserve).toHaveTextContent("Quero jogar");
      expect(reserve).not.toHaveTextContent("Em breve");
    });

    it('mostra "Gratuito" em partida gratuita e "—" na distância quando não há localização conhecida', async () => {
      fetchMock.mockResolvedValueOnce(
        jsonResponse(
          detailsBody({
            isFree: true,
            pricePerParticipant: null,
            distanceKm: null,
          }),
        ),
      );

      renderView();

      expect(
        await screen.findByTestId("match-details-price"),
      ).toHaveTextContent("Gratuito");
      expect(screen.getByTestId("match-details-distance")).toHaveTextContent(
        /^—$/,
      );
    });

    it("formata data e horário no fuso America/Sao_Paulo (cruza a meia-noite UTC)", async () => {
      // 2026-12-21T02:30Z = 2026-12-20 23:30 em São Paulo (UTC-3);
      // 2026-12-21T04:00Z = 2026-12-21 01:00 em São Paulo.
      fetchMock.mockResolvedValueOnce(
        jsonResponse(
          detailsBody({
            startsAt: "2026-12-21T02:30:00+00:00",
            endsAt: "2026-12-21T04:00:00+00:00",
          }),
        ),
      );

      renderView();

      await screen.findByTestId("match-details-name");
      const datetime = screen.getByTestId("match-details-datetime");
      expect(datetime).toHaveTextContent("20/12");
      expect(datetime).not.toHaveTextContent("21/12");
      expect(datetime.textContent).toContain("23:30–01:00");
    });

    it('mostra 10 vagas tracejadas no máximo e "+N" para o restante', async () => {
      fetchMock.mockResolvedValueOnce(
        jsonResponse(detailsBody({ availableSlots: 12, totalCapacity: 12 })),
      );

      renderView();

      await screen.findByTestId("match-details-name");
      expect(screen.getAllByTestId("match-details-empty-slot")).toHaveLength(
        10,
      );
      expect(screen.getByTestId("match-details-more-slots")).toHaveTextContent(
        "+2",
      );
    });

    it("omite as seções de descrição e instruções quando vierem nulas", async () => {
      fetchMock.mockResolvedValueOnce(
        jsonResponse(
          detailsBody({ description: null, additionalInstructions: null }),
        ),
      );

      renderView();

      await screen.findByTestId("match-details-name");
      expect(screen.queryByTestId("match-details-description")).toBeNull();
      expect(screen.queryByTestId("match-details-instructions")).toBeNull();
    });

    it("nunca renderiza coordenadas nem contato do organizador, nem rua/CEP fora de `address`, mesmo que a resposta os traga", async () => {
      // Teste desatualizado pelo contrato (spec 0010): a rua/CEP só aparecem
      // quando vem `address` preenchido (ver "endereço" abaixo). Aqui `address`
      // é null e os campos de nível raiz são lixo que a tela não pode exibir.
      fetchMock.mockResolvedValueOnce(
        jsonResponse(detailsBody({ ...FORBIDDEN_FIELDS, address: null })),
      );

      const { container } = renderView();

      await screen.findByTestId("match-details-name");
      const text = container.textContent ?? "";
      for (const forbidden of FORBIDDEN_TEXTS) {
        expect(
          text,
          `texto proibido "${forbidden}" apareceu na tela`,
        ).not.toContain(forbidden);
      }
      // Sem `address`: aviso de localização aproximada (bairro/cidade).
      expect(screen.getByTestId("match-details-location")).toHaveTextContent(
        "Local aproximado: Centro, São Paulo/SP.",
      );
      // Nem o `src` das imagens carrega coordenada/endereço.
      for (const img of Array.from(container.querySelectorAll("img"))) {
        expect(img.getAttribute("src") ?? "").not.toContain("Rua");
        expect(img.getAttribute("src") ?? "").not.toContain("-23.5");
      }
    });
  });

  describe("localização de busca (R2, P4)", () => {
    it("não envia latitude/longitude quando setSearchLocation nunca foi chamado", async () => {
      fetchMock.mockResolvedValueOnce(jsonResponse(detailsBody()));

      renderView();

      await screen.findByTestId("match-details-name");
      expect(detailsCalls()).toEqual([DETAILS_PATH]);
      expect(String(detailsCalls()[0])).not.toContain("latitude");
    });

    it("envia latitude/longitude à API quando setSearchLocation foi chamado", async () => {
      setSearchLocation({ latitude: -23.551, longitude: -46.633 });
      fetchMock.mockResolvedValueOnce(jsonResponse(detailsBody()));

      renderView();

      await screen.findByTestId("match-details-name");
      expect(detailsCalls()).toEqual([
        `${DETAILS_PATH}?latitude=-23.551&longitude=-46.633`,
      ]);
    });

    it("chama a rota com o caminho relativo do back (passa pelo rewrite de mesma origem)", async () => {
      fetchMock.mockResolvedValueOnce(jsonResponse(detailsBody()));

      renderView();

      await screen.findByTestId("match-details-name");
      const [url] = fetchCalls()[0];
      expect(String(url).startsWith("/api/v1/matches/")).toBe(true);
      expect(String(url)).not.toMatch(/^https?:\/\//);
    });
  });

  describe("estados (R6 e erros)", () => {
    it('404 mostra "Partida não encontrada" com link para /explorar, sem erro técnico nem retry', async () => {
      fetchMock.mockResolvedValueOnce(
        jsonResponse({ title: "Not Found", status: 404 }, 404),
      );

      renderView();

      const notFound = await screen.findByTestId("match-details-not-found");
      expect(notFound).toHaveTextContent("Partida não encontrada");
      expect(notFound.querySelector('a[href="/explorar"]')).not.toBeNull();
      expect(screen.queryByTestId("match-details-error")).toBeNull();
      expect(screen.queryByTestId("match-details-retry")).toBeNull();
      expect(screen.queryByTestId("match-details-name")).toBeNull();
    });

    it('410 mostra "Esta partida foi cancelada" com link para /explorar, distinto do 404', async () => {
      fetchMock.mockResolvedValueOnce(
        jsonResponse({ title: "Gone", status: 410 }, 410),
      );

      renderView();

      const cancelled = await screen.findByTestId("match-details-cancelled");
      expect(cancelled).toHaveTextContent("Esta partida foi cancelada");
      expect(cancelled.querySelector('a[href="/explorar"]')).not.toBeNull();
      expect(screen.queryByTestId("match-details-not-found")).toBeNull();
      expect(screen.queryByTestId("match-details-error")).toBeNull();
    });

    it('5xx mostra erro com "Tentar novamente", e o botão refaz a chamada até carregar', async () => {
      fetchMock
        .mockResolvedValueOnce(new Response("boom", { status: 500 }))
        .mockResolvedValueOnce(jsonResponse(detailsBody()));

      renderView();

      const error = await screen.findByTestId("match-details-error");
      expect(error).toHaveTextContent("Tente novamente");
      expect(error.getAttribute("role")).toBe("alert");
      expect(screen.queryByTestId("match-details-name")).toBeNull();
      expect(detailsCalls()).toHaveLength(1);

      fireEvent.click(screen.getByRole("button", { name: "Tentar novamente" }));

      expect(await screen.findByTestId("match-details-name")).toHaveTextContent(
        "Pelada da Quarta",
      );
      expect(detailsCalls()).toHaveLength(2);
      expect(screen.queryByTestId("match-details-error")).toBeNull();
    });

    it("erro de rede (fetch rejeitado) mostra o estado de erro, não um erro técnico", async () => {
      fetchMock.mockRejectedValueOnce(new TypeError("Failed to fetch"));

      renderView();

      const error = await screen.findByTestId("match-details-error");
      expect(error).toHaveTextContent(
        "Não foi possível carregar a partida agora.",
      );
      expect(error).not.toHaveTextContent("Failed to fetch");
      expect(screen.getByTestId("match-details-retry")).toBeInTheDocument();
    });

    it('mostra "Carregando…" enquanto a resposta não chega', async () => {
      let resolveFetch: (response: Response) => void = () => {};
      fetchMock.mockImplementationOnce(
        () =>
          new Promise<Response>((resolve) => {
            resolveFetch = resolve;
          }),
      );

      renderView();

      expect(
        await screen.findByTestId("match-details-loading"),
      ).toHaveTextContent("Carregando");
      expect(screen.queryByTestId("match-details-name")).toBeNull();

      resolveFetch(jsonResponse(detailsBody()));

      expect(
        await screen.findByTestId("match-details-name"),
      ).toBeInTheDocument();
      expect(screen.queryByTestId("match-details-loading")).toBeNull();
    });
  });

  describe("compartilhar (R5)", () => {
    const originalShare = Object.getOwnPropertyDescriptor(navigator, "share");
    const originalClipboard = Object.getOwnPropertyDescriptor(
      navigator,
      "clipboard",
    );

    function setNavigatorProperty(name: "share" | "clipboard", value: unknown) {
      Object.defineProperty(navigator, name, {
        configurable: true,
        writable: true,
        value,
      });
    }

    function restoreNavigatorProperty(
      name: "share" | "clipboard",
      descriptor: PropertyDescriptor | undefined,
    ) {
      if (descriptor) {
        Object.defineProperty(navigator, name, descriptor);
      } else {
        Reflect.deleteProperty(navigator, name);
      }
    }

    afterEach(() => {
      restoreNavigatorProperty("share", originalShare);
      restoreNavigatorProperty("clipboard", originalClipboard);
    });

    it("usa navigator.share com título = nome, texto com a tagline e url sem latitude/longitude", async () => {
      const shareMock = vi.fn().mockResolvedValue(undefined);
      setNavigatorProperty("share", shareMock);
      setSearchLocation({ latitude: -23.551, longitude: -46.633 });
      fetchMock.mockResolvedValueOnce(jsonResponse(detailsBody()));

      renderView();
      await screen.findByTestId("match-details-name");

      fireEvent.click(screen.getByTestId("match-details-share"));

      await waitFor(() => expect(shareMock).toHaveBeenCalledTimes(1));
      const payload = shareMock.mock.calls[0][0] as {
        title: string;
        text: string;
        url: string;
      };
      expect(payload.title).toBe("Pelada da Quarta");
      expect(payload.text).toContain("Pelada da Quarta");
      expect(payload.text).toContain(SHARE_TAGLINE);
      expect(payload.url).toBe(`${window.location.origin}/matches/${MATCH_ID}`);
      expect(payload.url).not.toContain("latitude");
      expect(payload.url).not.toContain("longitude");
      expect(payload.url).not.toContain("-23.551");
      expect(
        screen.getByTestId("match-details-share-feedback").textContent,
      ).toBe("");
    });

    it('sem navigator.share, copia o link e mostra "Link copiado"', async () => {
      setNavigatorProperty("share", undefined);
      const writeText = vi.fn().mockResolvedValue(undefined);
      setNavigatorProperty("clipboard", { writeText });
      fetchMock.mockResolvedValueOnce(jsonResponse(detailsBody()));

      renderView();
      await screen.findByTestId("match-details-name");

      fireEvent.click(screen.getByTestId("match-details-share"));

      expect(await screen.findByText("Link copiado")).toBeInTheDocument();
      // Fallback do clipboard: nome + tagline, quebra de linha, url (lib/share.ts).
      expect(writeText).toHaveBeenCalledWith(
        `Pelada da Quarta — ${SHARE_TAGLINE}\n${window.location.origin}/matches/${MATCH_ID}`,
      );
      expect(
        screen.getByTestId("match-details-share-feedback"),
      ).toHaveAttribute("role", "status");
    });

    it("cancelar a folha de compartilhamento (AbortError) não mostra erro nem feedback", async () => {
      const abort = new DOMException("cancelled", "AbortError");
      setNavigatorProperty("share", vi.fn().mockRejectedValue(abort));
      const writeText = vi.fn();
      setNavigatorProperty("clipboard", { writeText });
      fetchMock.mockResolvedValueOnce(jsonResponse(detailsBody()));

      renderView();
      await screen.findByTestId("match-details-name");

      fireEvent.click(screen.getByTestId("match-details-share"));

      await waitFor(() =>
        expect(
          (navigator as unknown as { share: ReturnType<typeof vi.fn> }).share,
        ).toHaveBeenCalled(),
      );
      await new Promise((resolve) => setTimeout(resolve, 0));
      expect(
        screen.getByTestId("match-details-share-feedback").textContent,
      ).toBe("");
      expect(screen.queryByText(/Não foi possível/)).toBeNull();
      expect(writeText).not.toHaveBeenCalled();
      expect(screen.getByTestId("match-details-name")).toBeInTheDocument();
    });

    it("falha ao compartilhar (não AbortError) mostra mensagem de erro", async () => {
      setNavigatorProperty(
        "share",
        vi.fn().mockRejectedValue(new Error("NotAllowedError")),
      );
      fetchMock.mockResolvedValueOnce(jsonResponse(detailsBody()));

      renderView();
      await screen.findByTestId("match-details-name");

      fireEvent.click(screen.getByTestId("match-details-share"));

      expect(
        await screen.findByText("Não foi possível compartilhar o link"),
      ).toBeInTheDocument();
    });
  });

  // ---------------------------------------------------------------------------
  // Spec 0010, Fatia 2 (Tester): "Quero jogar" → POST …/reservations.
  // ---------------------------------------------------------------------------

  const ADDRESS = { street: "Rua das Flores, 100", zipCode: "01310100" };

  function problem(code: string, status: number) {
    return jsonResponse(
      {
        type: `https://fecha11.app/errors/${code}`,
        title: code,
        status,
      },
      status,
    );
  }

  function reserveCalls(): Array<[string, RequestInit | undefined]> {
    return fetchCalls().filter(
      ([url, init]) => url === RESERVE_PATH && init?.method === "POST",
    );
  }

  /** Renderiza a tela já carregada com os overrides dados. */
  async function renderLoaded(
    overrides: Partial<Record<string, unknown>> = {},
  ) {
    fetchMock.mockResolvedValueOnce(jsonResponse(detailsBody(overrides)));
    renderView();
    await screen.findByTestId("match-details-name");
  }

  function reserveButton() {
    return screen.getByTestId("match-details-reserve");
  }

  function clickReserve() {
    fireEvent.click(reserveButton());
  }

  describe("botão 'Quero jogar' (estados, spec 0010)", () => {
    it('pronto: partida automática com vaga mostra "Quero jogar" habilitado', async () => {
      await renderLoaded({ approvalMode: "Automatic", availableSlots: 4 });

      expect(reserveButton()).toHaveTextContent("Quero jogar");
      expect(reserveButton()).toBeEnabled();
      expect(reserveButton()).toHaveAttribute("aria-busy", "false");
    });

    it('enviando: durante o POST o botão mostra "Enviando…", fica desabilitado e aria-busy=true', async () => {
      await renderLoaded({ approvalMode: "Automatic" });
      let resolvePost: (response: Response) => void = () => {};
      fetchMock.mockImplementationOnce(
        () =>
          new Promise<Response>((resolve) => {
            resolvePost = resolve;
          }),
      );

      clickReserve();

      expect(await screen.findByText("Enviando…")).toBeInTheDocument();
      expect(reserveButton()).toBeDisabled();
      expect(reserveButton()).toHaveAttribute("aria-busy", "true");

      // Encerra o POST para não vazar promise pendente entre testes.
      fetchMock.mockResolvedValueOnce(jsonResponse(detailsBody()));
      resolvePost(jsonResponse({ reservationId: "r", status: "Pending" }, 201));
      await waitFor(() => expect(reserveButton()).toBeEnabled());
    });

    it('confirmada: "Vaga confirmada" desabilitado quando myReservationStatus=Confirmed', async () => {
      await renderLoaded({ myReservationStatus: "Confirmed" });

      expect(reserveButton()).toHaveTextContent("Vaga confirmada");
      expect(reserveButton()).toBeDisabled();
    });

    it('pendente: "Aguardando o organizador" desabilitado quando myReservationStatus=Pending', async () => {
      await renderLoaded({
        approvalMode: "Manual",
        myReservationStatus: "Pending",
      });

      expect(reserveButton()).toHaveTextContent("Aguardando o organizador");
      expect(reserveButton()).toBeDisabled();
    });

    it('lotada automática: "Time completo" desabilitado quando availableSlots=0 e aprovação automática', async () => {
      await renderLoaded({
        approvalMode: "Automatic",
        availableSlots: 0,
        confirmedCount: 10,
      });

      expect(reserveButton()).toHaveTextContent("Time completo");
      expect(reserveButton()).toBeDisabled();
    });

    // Spec 0017 (decisão do responsável): manual lotado mostra SÓ a lista de
    // espera. A API continua aceitando `Pending` no manual lotado (contrato da
    // 0010), mas a tela deixou de oferecer "Quero jogar" nesse caso, então o
    // teste antigo ("continua Quero jogar habilitado") passou a ser legado.
    it("lotada manual: mostra só a lista de espera (sem Quero jogar)", async () => {
      await renderLoaded({
        approvalMode: "Manual",
        availableSlots: 0,
        confirmedCount: 10,
      });

      expect(screen.queryByTestId("match-details-reserve")).toBeNull();
      expect(screen.queryByText("Quero jogar")).toBeNull();
      expect(screen.queryByText("Time completo")).toBeNull();
      expect(
        screen.getByTestId("match-details-join-waitlist"),
      ).toHaveTextContent("Entrar na lista de espera");
      expect(screen.getByTestId("match-details-join-waitlist")).toBeEnabled();
    });

    it('encerrada: "Partida encerrada" desabilitado quando startsAt já passou', async () => {
      await renderLoaded({
        startsAt: "2026-12-06T22:00:00+00:00",
        endsAt: "2026-12-06T23:30:00+00:00",
      });

      expect(reserveButton()).toHaveTextContent("Partida encerrada");
      expect(reserveButton()).toBeDisabled();
    });

    it('prioridade: confirmada vence encerrada e lotada (rótulo "Vaga confirmada")', async () => {
      await renderLoaded({
        myReservationStatus: "Confirmed",
        availableSlots: 0,
        startsAt: "2026-12-06T22:00:00+00:00",
      });

      expect(reserveButton()).toHaveTextContent("Vaga confirmada");
    });
  });

  describe("faixas de status (confirmada / pendente)", () => {
    it("mostra a faixa de confirmada quando a reserva do usuário é Confirmed", async () => {
      await renderLoaded({
        myReservationStatus: "Confirmed",
        address: ADDRESS,
      });

      const banner = screen.getByTestId("match-details-confirmed-banner");
      expect(banner).toHaveTextContent("Você tá dentro! Te vemos na quadra.");
      expect(screen.queryByTestId("match-details-pending-banner")).toBeNull();
    });

    it("mostra a faixa de pendente quando a reserva do usuário é Pending", async () => {
      await renderLoaded({
        approvalMode: "Manual",
        myReservationStatus: "Pending",
      });

      const banner = screen.getByTestId("match-details-pending-banner");
      expect(banner).toHaveTextContent(
        "Pedido enviado. O organizador vai confirmar sua vaga.",
      );
      expect(screen.queryByTestId("match-details-confirmed-banner")).toBeNull();
    });

    it("não mostra nenhuma faixa quando não há reserva do usuário", async () => {
      await renderLoaded({ myReservationStatus: null });

      expect(screen.queryByTestId("match-details-confirmed-banner")).toBeNull();
      expect(screen.queryByTestId("match-details-pending-banner")).toBeNull();
    });
  });

  describe("endereço completo x aproximado (R10)", () => {
    it("mostra rua e CEP quando a API devolve address (reserva confirmada ou organizador)", async () => {
      await renderLoaded({
        myReservationStatus: "Confirmed",
        address: ADDRESS,
      });

      const location = screen.getByTestId("match-details-location");
      expect(location).toHaveTextContent(
        "Endereço: Rua das Flores, 100, Centro, São Paulo/SP.",
      );
      expect(screen.getByTestId("match-details-zipcode")).toHaveTextContent(
        "CEP 01310100",
      );
      expect(location).not.toHaveTextContent("Local aproximado");
    });

    it("organizador (address preenchido, sem reserva na própria lista) também vê o endereço completo", async () => {
      await renderLoaded({ myReservationStatus: null, address: ADDRESS });

      expect(screen.getByTestId("match-details-location")).toHaveTextContent(
        "Rua das Flores, 100",
      );
    });

    it('sem address (null) mostra só "Local aproximado" com bairro/cidade e a UF, sem rua nem CEP', async () => {
      await renderLoaded({ myReservationStatus: null, address: null });

      const location = screen.getByTestId("match-details-location");
      expect(location).toHaveTextContent(
        "Local aproximado: Centro, São Paulo/SP.",
      );
      expect(location).toHaveTextContent(
        "O endereço completo aparece quando sua vaga for confirmada.",
      );
      expect(screen.queryByTestId("match-details-zipcode")).toBeNull();
      expect(location.textContent).not.toContain("Rua");
    });

    it("pendente com address null continua sem rua/CEP", async () => {
      await renderLoaded({
        approvalMode: "Manual",
        myReservationStatus: "Pending",
        address: null,
      });

      expect(screen.queryByTestId("match-details-zipcode")).toBeNull();
      expect(screen.getByTestId("match-details-location")).toHaveTextContent(
        "Local aproximado",
      );
    });
  });

  describe("contagem de confirmados", () => {
    it('mostra "X de Y confirmados" com a contagem real', async () => {
      await renderLoaded({
        confirmedCount: 3,
        totalCapacity: 10,
        availableSlots: 7,
      });

      expect(
        screen.getByTestId("match-details-confirmed-count"),
      ).toHaveTextContent("3 de 10 confirmados");
    });
  });

  describe("pedido de vaga (POST)", () => {
    it("automático com vaga: 201 Confirmed mostra a faixa, o endereço completo e atualiza a contagem", async () => {
      await renderLoaded({ approvalMode: "Automatic", availableSlots: 10 });
      fetchMock
        .mockResolvedValueOnce(
          jsonResponse({ reservationId: "r-1", status: "Confirmed" }, 201),
        )
        .mockResolvedValueOnce(
          jsonResponse(
            detailsBody({
              approvalMode: "Automatic",
              availableSlots: 9,
              confirmedCount: 1,
              myReservationStatus: "Confirmed",
              address: ADDRESS,
            }),
          ),
        );

      clickReserve();

      expect(
        await screen.findByTestId("match-details-confirmed-banner"),
      ).toHaveTextContent("Você tá dentro!");
      expect(reserveButton()).toHaveTextContent("Vaga confirmada");
      expect(reserveButton()).toBeDisabled();
      expect(
        await screen.findByText("1 de 10 confirmados"),
      ).toBeInTheDocument();
      expect(screen.getByTestId("match-details-zipcode")).toHaveTextContent(
        "CEP 01310100",
      );
      expect(reserveCalls()).toHaveLength(1);
      const [, init] = reserveCalls()[0];
      expect(init?.method).toBe("POST");
      expect(init?.body).toBeUndefined();
    });

    it("manual: 201 Pending mostra a faixa de pendente e não mostra endereço completo", async () => {
      await renderLoaded({ approvalMode: "Manual", availableSlots: 10 });
      fetchMock
        .mockResolvedValueOnce(
          jsonResponse({ reservationId: "r-2", status: "Pending" }, 201),
        )
        .mockResolvedValueOnce(
          jsonResponse(
            detailsBody({
              approvalMode: "Manual",
              myReservationStatus: "Pending",
              address: null,
            }),
          ),
        );

      clickReserve();

      expect(
        await screen.findByTestId("match-details-pending-banner"),
      ).toHaveTextContent("O organizador vai confirmar sua vaga.");
      expect(reserveButton()).toHaveTextContent("Aguardando o organizador");
      expect(screen.queryByTestId("match-details-zipcode")).toBeNull();
      expect(screen.getByTestId("match-details-location")).toHaveTextContent(
        "Local aproximado",
      );
      expect(screen.queryByTestId("match-details-confirmed-banner")).toBeNull();
    });

    it("duplo clique envia exatamente 1 POST", async () => {
      await renderLoaded({ approvalMode: "Automatic" });
      fetchMock
        .mockResolvedValueOnce(
          jsonResponse({ reservationId: "r-3", status: "Confirmed" }, 201),
        )
        .mockResolvedValueOnce(
          jsonResponse(
            detailsBody({ myReservationStatus: "Confirmed", address: ADDRESS }),
          ),
        );

      clickReserve();
      clickReserve();

      await screen.findByTestId("match-details-confirmed-banner");
      expect(reserveCalls()).toHaveLength(1);
    });

    it('occurrence-full (409): mostra "Time completo" no feedback e recarrega os detalhes', async () => {
      await renderLoaded({ approvalMode: "Automatic", availableSlots: 1 });
      fetchMock
        .mockResolvedValueOnce(problem("occurrence-full", 409))
        .mockResolvedValueOnce(
          jsonResponse(
            detailsBody({
              approvalMode: "Automatic",
              availableSlots: 0,
              confirmedCount: 10,
            }),
          ),
        );

      clickReserve();

      const feedback = await screen.findByTestId(
        "match-details-reserve-feedback",
      );
      // Container fixo: role="status" + aria-live="polite" (acessibilidade
      // pedida pelo Advisor); o erro vai num <p role="alert"> interno.
      expect(feedback).toHaveAttribute("role", "status");
      expect(feedback).toHaveAttribute("aria-live", "polite");
      expect(screen.getByRole("alert")).toHaveTextContent(
        "Time completo. A última vaga acabou de ser fechada.",
      );
      await waitFor(() =>
        expect(reserveButton()).toHaveTextContent("Time completo"),
      );
      expect(detailsCalls()).toHaveLength(2);
    });

    it("occurrence-closed (409): mostra a mensagem de partida encerrada e recarrega", async () => {
      await renderLoaded({ approvalMode: "Automatic" });
      fetchMock
        .mockResolvedValueOnce(problem("occurrence-closed", 409))
        .mockResolvedValueOnce(
          jsonResponse(detailsBody({ startsAt: "2026-12-06T22:00:00+00:00" })),
        );

      clickReserve();

      expect(
        await screen.findByText("Essa partida já foi encerrada ou cancelada."),
      ).toBeInTheDocument();
      await waitFor(() =>
        expect(reserveButton()).toHaveTextContent("Partida encerrada"),
      );
    });

    it("age-not-allowed (422) com faixa conhecida: cita a faixa da partida", async () => {
      await renderLoaded({ approvalMode: "Automatic", minAge: 18, maxAge: 30 });
      fetchMock.mockResolvedValueOnce(problem("age-not-allowed", 422));

      clickReserve();

      expect(
        await screen.findByText(
          "Essa partida é para jogadores de 18–30 anos. Você está fora da faixa.",
        ),
      ).toBeInTheDocument();
      // Container fixo role="status"; o erro é o <p role="alert"> interno.
      expect(
        screen.getByTestId("match-details-reserve-feedback"),
      ).toHaveAttribute("role", "status");
      expect(screen.getByRole("alert")).toHaveTextContent(
        "Essa partida é para jogadores de 18–30 anos. Você está fora da faixa.",
      );
    });

    it("age-not-allowed (422) sem faixa conhecida: mensagem genérica de faixa, sem inventar números", async () => {
      await renderLoaded({
        approvalMode: "Automatic",
        minAge: null,
        maxAge: null,
      });
      fetchMock.mockResolvedValueOnce(problem("age-not-allowed", 422));

      clickReserve();

      expect(
        await screen.findByText(
          "Você está fora da faixa de idade dessa partida.",
        ),
      ).toBeInTheDocument();
    });

    it("birth-date-required (422): orienta completar o perfil com link para /perfil/dados", async () => {
      await renderLoaded({ approvalMode: "Automatic", minAge: 18, maxAge: 45 });
      fetchMock.mockResolvedValueOnce(problem("birth-date-required", 422));

      clickReserve();

      const feedback = await screen.findByTestId(
        "match-details-reserve-feedback",
      );
      expect(feedback).toHaveTextContent(
        "Informe sua data de nascimento no perfil para pedir vaga.",
      );
      const link = screen.getByTestId("match-details-reserve-feedback-link");
      expect(link).toHaveTextContent("Completar perfil");
      expect(link.getAttribute("href")).toBe("/perfil/dados");
    });

    it("403 (e-mail não verificado): mensagem de confirmação com link para /verifique-seu-email", async () => {
      await renderLoaded({ approvalMode: "Automatic" });
      fetchMock.mockResolvedValueOnce(new Response("", { status: 403 }));

      clickReserve();

      const feedback = await screen.findByTestId(
        "match-details-reserve-feedback",
      );
      expect(feedback).toHaveTextContent(
        "Confirme seu e-mail para entrar numa partida.",
      );
      expect(
        screen
          .getByTestId("match-details-reserve-feedback-link")
          .getAttribute("href"),
      ).toBe("/verifique-seu-email");
    });

    it("5xx: mensagem genérica com retry, sem texto técnico", async () => {
      await renderLoaded({ approvalMode: "Automatic" });
      fetchMock.mockResolvedValueOnce(new Response("boom", { status: 500 }));

      clickReserve();

      const feedback = await screen.findByTestId(
        "match-details-reserve-feedback",
      );
      expect(feedback).toHaveTextContent(GENERIC_RESERVATION_ERROR);
      expect(feedback.textContent).not.toContain("boom");
      expect(reserveButton()).toHaveTextContent("Quero jogar");
      expect(reserveButton()).toBeEnabled();
    });

    it("código desconhecido (problem sem type da API) cai na mensagem genérica", async () => {
      await renderLoaded({ approvalMode: "Automatic" });
      fetchMock.mockResolvedValueOnce(problem("algum-erro-novo", 400));

      clickReserve();

      expect(
        await screen.findByText(GENERIC_RESERVATION_ERROR),
      ).toBeInTheDocument();
    });

    it("erro de rede no POST: mensagem genérica e o botão volta a ficar utilizável", async () => {
      await renderLoaded({ approvalMode: "Automatic" });
      fetchMock.mockRejectedValueOnce(new TypeError("Failed to fetch"));

      clickReserve();

      const feedback = await screen.findByTestId(
        "match-details-reserve-feedback",
      );
      expect(feedback).toHaveTextContent(GENERIC_RESERVATION_ERROR);
      expect(feedback.textContent).not.toContain("Failed to fetch");
      await waitFor(() => expect(reserveButton()).toBeEnabled());
      expect(reserveButton()).toHaveTextContent("Quero jogar");
    });

    it("retry após falha de rede: o segundo clique envia novo POST e confirma", async () => {
      await renderLoaded({ approvalMode: "Automatic" });
      fetchMock
        .mockRejectedValueOnce(new TypeError("Failed to fetch"))
        .mockResolvedValueOnce(
          jsonResponse({ reservationId: "r-4", status: "Confirmed" }, 201),
        )
        .mockResolvedValueOnce(
          jsonResponse(
            detailsBody({ myReservationStatus: "Confirmed", address: ADDRESS }),
          ),
        );

      clickReserve();
      await screen.findByText(GENERIC_RESERVATION_ERROR);
      await waitFor(() => expect(reserveButton()).toBeEnabled());

      clickReserve();

      expect(
        await screen.findByTestId("match-details-confirmed-banner"),
      ).toBeInTheDocument();
      expect(reserveCalls()).toHaveLength(2);
      expect(
        screen.queryByTestId("match-details-reserve-feedback")?.textContent ??
          "",
      ).toBe("");
    });

    it("already-reserved (409) conta como sucesso: sem mensagem de erro e recarrega para a faixa certa", async () => {
      await renderLoaded({ approvalMode: "Automatic" });
      fetchMock
        .mockResolvedValueOnce(problem("already-reserved", 409))
        .mockResolvedValueOnce(
          jsonResponse(
            detailsBody({ myReservationStatus: "Confirmed", address: ADDRESS }),
          ),
        );

      clickReserve();

      expect(
        await screen.findByTestId("match-details-confirmed-banner"),
      ).toBeInTheDocument();
      expect(reserveButton()).toHaveTextContent("Vaga confirmada");
      expect(
        screen.getByTestId("match-details-reserve-feedback").textContent,
      ).toBe("");
      expect(screen.queryByRole("alert")).toBeNull();
      expect(detailsCalls()).toHaveLength(2);
    });

    it("401 sem renovação da sessão: manda para /login com retorno à partida", async () => {
      await renderLoaded({ approvalMode: "Automatic" });
      // POST 401 → apiFetch tenta /auth/refresh → também 401 → devolve o 401.
      fetchMock
        .mockResolvedValueOnce(new Response("", { status: 401 }))
        .mockResolvedValueOnce(new Response("", { status: 401 }));

      clickReserve();

      await waitFor(() =>
        expect(replaceMock).toHaveBeenCalledWith(LOGIN_RETURN),
      );
      expect(reserveCalls()).toHaveLength(1);
    });
  });
});
