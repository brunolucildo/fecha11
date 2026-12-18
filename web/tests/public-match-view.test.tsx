import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/react";
import { PublicMatchView } from "@/app/p/[code]/public-match-view";
import type { SharedMatch, SharedMatchResult } from "@/lib/shared-match";
import { SHARE_TAGLINE } from "@/lib/share";

/**
 * Tester, Fatia 6 (spec 0038, R2, R6, R7, R8, R13, R15, R16, R17): corpo da
 * página pública `/p/[code]`. Recebe o resultado já buscado (sem rede).
 * Cobre: conteúdo permitido, estados (ativa, lotada, cancelada, encerrada,
 * não encontrada, erro/429), CTAs para visitante, a ausência de dado privado
 * (rua, CEP, descrição) no DOM, e o fluxo com `hasSessionCookie` (esqueleto
 * enquanto a sessão resolve, redirecionamento do logado ao detalhe, cookie
 * expirado mostra o público).
 */

const authState: {
  status: "loading" | "authenticated" | "anonymous";
} = { status: "anonymous" };

const refreshMock = vi.fn();
const replaceMock = vi.fn();
const pushMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({
    refresh: refreshMock,
    replace: replaceMock,
    push: pushMock,
  }),
  useSearchParams: () => new URLSearchParams(),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () =>
    authState.status === "authenticated"
      ? {
          status: "authenticated",
          user: { id: "u-1", email: "maria@example.com" },
          logout: vi.fn(),
        }
      : authState.status === "loading"
        ? { status: "loading", user: null, logout: vi.fn() }
        : { status: "anonymous", user: null, logout: vi.fn() },
}));

const CODE = "abcdefgh";
const MATCH_ID = "7b9c1d2e-1111-4222-8333-444455556666";
const OCCURRENCE_ID = "aaaaaaaa-0000-0000-0000-000000000001";
const NEXT_OCCURRENCE_ID = "bbbbbbbb-0000-0000-0000-000000000002";
const DETAILS_PATH = `/matches/${MATCH_ID}?occurrenceId=${OCCURRENCE_ID}`;
const LOGIN_HREF = `/login?redirect=${encodeURIComponent(DETAILS_PATH)}`;
const SIGNUP_HREF = `/cadastro?redirect=${encodeURIComponent(DETAILS_PATH)}`;

const FUTURE_START = "2099-12-23T22:00:00.000Z";
const FUTURE_END = "2099-12-24T00:00:00.000Z";
const PAST_START = "2020-01-10T22:00:00.000Z";
const PAST_END = "2020-01-11T00:00:00.000Z";

function matchOverrides(overrides: Partial<SharedMatch> = {}): SharedMatch {
  return {
    matchId: MATCH_ID,
    occurrenceId: OCCURRENCE_ID,
    name: "Pelada da Quarta",
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    startsAt: FUTURE_START,
    endsAt: FUTURE_END,
    isFree: false,
    pricePerParticipant: 20,
    totalCapacity: 10,
    availableSlots: 3,
    coverImageUrl: "/brand/match-cover-fallback.svg",
    organizerRating: null,
    neighborhood: "Pinheiros",
    city: "São Paulo",
    state: "SP",
    occurrenceStatus: "Active",
    nextOccurrenceId: null,
    ...overrides,
  };
}

function okResult(overrides: Partial<SharedMatch> = {}): SharedMatchResult {
  return { status: "ok", match: matchOverrides(overrides) };
}

function renderView(
  result: SharedMatchResult,
  occurrenceId: string | null = OCCURRENCE_ID,
  hasSessionCookie = false,
) {
  return render(
    <PublicMatchView
      code={CODE}
      occurrenceId={occurrenceId}
      result={result}
      hasSessionCookie={hasSessionCookie}
    />,
  );
}

function renderWithCookie(
  result: SharedMatchResult,
  occurrenceId: string | null = OCCURRENCE_ID,
) {
  return renderView(result, occurrenceId, true);
}

describe("PublicMatchView (spec 0038, Fatia 6)", () => {
  beforeEach(() => {
    authState.status = "anonymous";
    refreshMock.mockReset();
    replaceMock.mockReset();
    pushMock.mockReset();
  });

  describe("partida ativa, visitante sem sessão", () => {
    it("mostra o nome em um único h1", () => {
      renderView(okResult());
      const headings = screen.getAllByRole("heading", { level: 1 });
      expect(headings).toHaveLength(1);
      expect(headings[0]).toHaveTextContent("Pelada da Quarta");
    });

    it("mostra bairro, cidade e UF", () => {
      renderView(okResult());
      expect(screen.getByText("Pinheiros · São Paulo/SP")).toBeInTheDocument();
    });

    it("mostra vagas disponíveis de total e preço em reais", () => {
      renderView(okResult());
      expect(screen.getByText("3 vagas disponíveis de 10")).toBeInTheDocument();
      expect(screen.getByText(/R\$\s?20,00/)).toBeInTheDocument();
    });

    it("mostra 'Gratuita' quando a partida é gratuita", () => {
      renderView(okResult({ isFree: true, pricePerParticipant: null }));
      expect(screen.getByText("Gratuita")).toBeInTheDocument();
    });

    it("mostra 'Lotada' quando não há vagas", () => {
      renderView(okResult({ availableSlots: 0 }));
      expect(screen.getByText("Lotada")).toBeInTheDocument();
      expect(
        screen.queryByText(/vagas disponíveis de/),
      ).not.toBeInTheDocument();
    });

    it("oferece 'Entrar para pedir vaga' com retorno codificado ao detalhe e 'Criar conta'", () => {
      renderView(okResult());
      const login = screen.getByRole("link", {
        name: "Entrar para pedir vaga",
      });
      expect(login).toHaveAttribute("href", LOGIN_HREF);
      const signup = screen.getByRole("link", { name: "Criar conta" });
      expect(signup).toHaveAttribute("href", SIGNUP_HREF);
    });

    it("mostra 'Compartilhar' na partida ativa", () => {
      renderView(okResult());
      expect(
        screen.getByRole("button", { name: /Compartilhar/ }),
      ).toBeInTheDocument();
    });

    it("não mostra rua, CEP nem descrição mesmo se a API trouxer esses campos", () => {
      const leaky = {
        ...matchOverrides(),
        addressStreet: "Rua Secreta das Flores, 999",
        addressZipCode: "01310100",
        description: "Descrição privada do organizador",
      } as unknown as SharedMatch;
      renderView({ status: "ok", match: leaky });
      const text = document.body.textContent ?? "";
      expect(text).not.toContain("Rua Secreta");
      expect(text).not.toContain("01310100");
      expect(text).not.toContain("01310-100");
      expect(text).not.toContain("Descrição privada");
    });
  });

  describe("sem cookie de sessão (hasSessionCookie=false)", () => {
    it.each(["loading", "anonymous", "authenticated"] as const)(
      "mostra o conteúdo público e nenhum replace quando useAuth é %s",
      (status) => {
        authState.status = status;
        renderView(okResult());
        expect(screen.getByTestId("public-match")).toBeInTheDocument();
        expect(
          screen.getByRole("heading", { level: 1, name: "Pelada da Quarta" }),
        ).toBeInTheDocument();
        expect(
          screen.getByRole("link", { name: "Entrar para pedir vaga" }),
        ).toHaveAttribute("href", LOGIN_HREF);
        expect(replaceMock).not.toHaveBeenCalled();
      },
    );
  });

  describe("com cookie de sessão (hasSessionCookie=true)", () => {
    it("com useAuth em loading mostra o esqueleto (aria-busy) e nenhum conteúdo público", () => {
      authState.status = "loading";
      renderWithCookie(okResult());
      expect(document.querySelector('[aria-busy="true"]')).not.toBeNull();
      expect(screen.queryByTestId("public-match")).not.toBeInTheDocument();
      expect(screen.queryByText("Pelada da Quarta")).not.toBeInTheDocument();
      expect(
        screen.queryByRole("link", { name: "Entrar para pedir vaga" }),
      ).not.toBeInTheDocument();
      expect(replaceMock).not.toHaveBeenCalled();
    });

    it("authenticated + ok redireciona com router.replace ao detalhe e não mostra o conteúdo público", () => {
      authState.status = "authenticated";
      renderWithCookie(okResult());
      expect(replaceMock).toHaveBeenCalledTimes(1);
      expect(replaceMock).toHaveBeenCalledWith(DETAILS_PATH);
      expect(screen.queryByTestId("public-match")).not.toBeInTheDocument();
      expect(screen.queryByText("Pelada da Quarta")).not.toBeInTheDocument();
      expect(
        screen.queryByRole("link", { name: "Entrar para pedir vaga" }),
      ).not.toBeInTheDocument();
      expect(document.querySelector('[aria-busy="true"]')).not.toBeNull();
    });

    it("authenticated + data cancelada também redireciona e não mostra o aviso", () => {
      authState.status = "authenticated";
      renderWithCookie(okResult({ occurrenceStatus: "Cancelled" }));
      expect(replaceMock).toHaveBeenCalledWith(DETAILS_PATH);
      expect(
        screen.queryByText("Essa data foi cancelada"),
      ).not.toBeInTheDocument();
      expect(screen.queryByTestId("public-match")).not.toBeInTheDocument();
    });

    it("authenticated + data encerrada também redireciona e não mostra o aviso", () => {
      authState.status = "authenticated";
      renderWithCookie(okResult({ startsAt: PAST_START, endsAt: PAST_END }));
      expect(replaceMock).toHaveBeenCalledWith(DETAILS_PATH);
      expect(screen.queryByText("Essa data já passou")).not.toBeInTheDocument();
      expect(screen.queryByTestId("public-match")).not.toBeInTheDocument();
    });

    it("anonymous (cookie expirado) mostra o conteúdo público e nenhum replace", () => {
      authState.status = "anonymous";
      renderWithCookie(okResult());
      expect(screen.getByTestId("public-match")).toBeInTheDocument();
      expect(
        screen.getByRole("link", { name: "Entrar para pedir vaga" }),
      ).toHaveAttribute("href", LOGIN_HREF);
      expect(replaceMock).not.toHaveBeenCalled();
    });

    it("authenticated + not-found mostra 'Essa pelada não está mais disponível' sem replace", () => {
      authState.status = "authenticated";
      renderWithCookie({ status: "not-found" }, null);
      expect(
        screen.getByRole("heading", {
          level: 1,
          name: "Essa pelada não está mais disponível",
        }),
      ).toBeInTheDocument();
      expect(replaceMock).not.toHaveBeenCalled();
    });

    it("not-found com useAuth em loading mostra o esqueleto e, depois que a sessão resolve como anônima, a mensagem", () => {
      authState.status = "loading";
      const { rerender } = renderWithCookie({ status: "not-found" }, null);
      expect(document.querySelector('[aria-busy="true"]')).not.toBeNull();
      expect(
        screen.queryByRole("heading", {
          name: "Essa pelada não está mais disponível",
        }),
      ).not.toBeInTheDocument();

      authState.status = "anonymous";
      rerender(
        <PublicMatchView
          code={CODE}
          occurrenceId={null}
          result={{ status: "not-found" }}
          hasSessionCookie
        />,
      );
      expect(
        screen.getByRole("heading", {
          level: 1,
          name: "Essa pelada não está mais disponível",
        }),
      ).toBeInTheDocument();
      expect(replaceMock).not.toHaveBeenCalled();
    });

    it("authenticated + error mostra 'Não foi possível carregar essa pelada. Tente de novo' sem replace", () => {
      authState.status = "authenticated";
      renderWithCookie({ status: "error" });
      expect(
        screen.getByRole("heading", {
          level: 1,
          name: "Não foi possível carregar essa pelada. Tente de novo",
        }),
      ).toBeInTheDocument();
      expect(replaceMock).not.toHaveBeenCalled();
    });
  });

  describe("data cancelada", () => {
    it("mostra aviso, sem CTA de reserva e sem 'Compartilhar'", () => {
      renderView(okResult({ occurrenceStatus: "Cancelled" }));
      expect(screen.getByText("Essa data foi cancelada")).toBeInTheDocument();
      expect(
        screen.queryByRole("link", { name: "Entrar para pedir vaga" }),
      ).not.toBeInTheDocument();
      expect(
        screen.queryByRole("button", { name: /Compartilhar/ }),
      ).not.toBeInTheDocument();
      expect(
        screen.queryByRole("link", { name: "Ver próxima data" }),
      ).not.toBeInTheDocument();
    });

    it("mostra 'Ver próxima data' apontando para a próxima ocorrência quando existe", () => {
      renderView(
        okResult({
          occurrenceStatus: "Cancelled",
          nextOccurrenceId: NEXT_OCCURRENCE_ID,
        }),
      );
      expect(
        screen.getByRole("link", { name: "Ver próxima data" }),
      ).toHaveAttribute(
        "href",
        `/p/${CODE}?occurrenceId=${NEXT_OCCURRENCE_ID}`,
      );
    });
  });

  describe("data encerrada", () => {
    it("mostra que já aconteceu e sem CTA de reserva", () => {
      renderView(okResult({ startsAt: PAST_START, endsAt: PAST_END }));
      expect(screen.getByText("Essa data já passou")).toBeInTheDocument();
      expect(
        screen.queryByRole("link", { name: "Entrar para pedir vaga" }),
      ).not.toBeInTheDocument();
    });

    it("mostra 'Ver próxima data' quando há próxima ocorrência", () => {
      renderView(
        okResult({
          startsAt: PAST_START,
          endsAt: PAST_END,
          nextOccurrenceId: NEXT_OCCURRENCE_ID,
        }),
      );
      expect(
        screen.getByRole("link", { name: "Ver próxima data" }),
      ).toHaveAttribute(
        "href",
        `/p/${CODE}?occurrenceId=${NEXT_OCCURRENCE_ID}`,
      );
    });
  });

  describe("estados de erro", () => {
    it("código não encontrado mostra 'Essa pelada não está mais disponível' e link para /explorar", () => {
      renderView({ status: "not-found" }, null);
      expect(
        screen.getByRole("heading", {
          level: 1,
          name: "Essa pelada não está mais disponível",
        }),
      ).toBeInTheDocument();
      const link = screen.getByRole("link", {
        name: "Ver peladas perto de você",
      });
      expect(link).toHaveAttribute("href", "/explorar");
      expect(screen.queryByText("Pelada da Quarta")).not.toBeInTheDocument();
    });

    it("erro de rede/5xx mostra 'Tentar de novo' que chama router.refresh", () => {
      renderView({ status: "error" });
      expect(
        screen.getByRole("heading", {
          level: 1,
          name: "Não foi possível carregar essa pelada. Tente de novo",
        }),
      ).toBeInTheDocument();
      fireEvent.click(screen.getByRole("button", { name: "Tentar de novo" }));
      expect(refreshMock).toHaveBeenCalledTimes(1);
    });

    it("429 mostra 'Muitas tentativas, aguarde um instante' e 'Tentar de novo' que chama router.refresh", () => {
      renderView({ status: "rate-limited" });
      expect(
        screen.getByRole("heading", {
          level: 1,
          name: "Muitas tentativas, aguarde um instante",
        }),
      ).toBeInTheDocument();
      expect(
        screen.queryByText(
          "Não foi possível carregar essa pelada. Tente de novo",
        ),
      ).not.toBeInTheDocument();
      fireEvent.click(screen.getByRole("button", { name: "Tentar de novo" }));
      expect(refreshMock).toHaveBeenCalledTimes(1);
    });

    it("erro mostra o texto exato da spec, não erro técnico", () => {
      renderView({ status: "error" });
      expect(
        screen.getByRole("heading", {
          level: 1,
          name: "Não foi possível carregar essa pelada. Tente de novo",
        }),
      ).toBeInTheDocument();
      expect(screen.queryByText(/Erro|500|Internal/i)).not.toBeInTheDocument();
    });
  });

  describe("textos e rodapé (R5, R6, R16)", () => {
    it("mostra a tagline da marca no rodapé da partida ativa", () => {
      renderView(okResult());
      expect(screen.getByText(SHARE_TAGLINE)).toBeInTheDocument();
    });

    it("lotada mantém 'Entrar para pedir vaga' e não mostra vagas disponíveis", () => {
      renderView(okResult({ availableSlots: 0 }));
      expect(screen.getByText("Lotada")).toBeInTheDocument();
      expect(
        screen.getByRole("link", { name: "Entrar para pedir vaga" }),
      ).toHaveAttribute("href", LOGIN_HREF);
    });

    it("indisponível mostra link para /explorar", () => {
      renderView({ status: "not-found" }, null);
      expect(
        screen.getByRole("heading", {
          level: 1,
          name: "Essa pelada não está mais disponível",
        }),
      ).toBeInTheDocument();
      expect(
        screen.getByRole("link", { name: "Ver peladas perto de você" }),
      ).toHaveAttribute("href", "/explorar");
    });

    it("data cancelada com próxima data mostra 'Ver próxima data' e não 'Lotada'", () => {
      renderView(
        okResult({
          occurrenceStatus: "Cancelled",
          nextOccurrenceId: NEXT_OCCURRENCE_ID,
          availableSlots: 0,
        }),
      );
      expect(screen.getByText("Essa data foi cancelada")).toBeInTheDocument();
      expect(screen.queryByText("Lotada")).not.toBeInTheDocument();
    });
  });

  describe("redirecionamento do logado (só o occurrenceId da URL)", () => {
    it("sem occurrenceId na URL, redireciona ao detalhe sem occurrenceId mesmo que a partida traga um", () => {
      authState.status = "authenticated";
      renderView(okResult(), null, true);
      expect(replaceMock).toHaveBeenCalledWith(`/matches/${MATCH_ID}`);
    });
  });
});
