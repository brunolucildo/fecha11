import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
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

function detailsCalls(): string[] {
  return fetchCalls()
    .map(([url]) => String(url))
    .filter((url) => url.startsWith(`/api/v1/matches/${MATCH_ID}`));
}

function renderView() {
  return render(<MatchDetailsView matchId={MATCH_ID} />);
}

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

    fetchMock = vi.fn();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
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

      const reserve = screen.getByTestId("match-details-reserve");
      expect(reserve).toBeDisabled();
      expect(reserve).toHaveTextContent("Quero jogar");
      expect(reserve).toHaveTextContent("Em breve");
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

    it("nunca renderiza rua, CEP, coordenadas nem dados de contato do organizador, mesmo que a resposta os traga", async () => {
      fetchMock.mockResolvedValueOnce(
        jsonResponse(detailsBody({ ...FORBIDDEN_FIELDS })),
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
      // Bairro/cidade continuam aparecendo (é a localização aproximada).
      expect(screen.getByTestId("match-details-location")).toHaveTextContent(
        "Centro, São Paulo",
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
});
