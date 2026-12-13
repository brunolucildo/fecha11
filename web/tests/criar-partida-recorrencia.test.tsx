import { pickOption } from "./support/pick-option";
import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import CriarPartidaPage from "@/app/partidas/criar/page";
import { routeApiFetchWithGroups } from "./support/groups-fetch";

/**
 * Tester, Fatia 3 da `.plans/0013-match-recurrence-creation-plan.md`: formulário
 * de recorrência em `/partidas/criar` (select "Repetição", limite por data final
 * ou quantidade, prévia, corpo enviado, erros 400 por campo e tela de sucesso
 * de série). Mesmo padrão de `tests/criar-partida.test.tsx`: `useAuth` e
 * `apiFetch` mockados, sem back-end. Jornada real em `e2e/match-series.spec.ts`.
 */

const pushMock = vi.fn();
const apiFetchMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: pushMock, replace: vi.fn() }),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => ({
    status: "authenticated",
    user: { id: "u-1", email: "maria@example.com" },
    login: vi.fn(),
    logout: vi.fn(),
  }),
}));

// O sino (spec 0018) consulta o unread-count ao montar: é respondido pelo
// helper, sem consumir os mockResolvedValueOnce da tela.
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => routeApiFetchWithGroups(apiFetchMock, args),
}));

const SINGLE_RESPONSE = {
  id: "match-1",
  name: "Pelada de quinta",
  description: null,
  sportCategoryId: "Futsal",
  competitionLevelId: "Recreativo",
  minAge: null,
  maxAge: null,
  isFree: true,
  pricePerParticipant: null,
  approvalMode: "Manual",
  additionalInstructions: null,
  status: "Scheduled",
  startsAt: "2027-03-10T22:00:00.000Z",
  endsAt: "2027-03-10T23:00:00.000Z",
  totalCapacity: 10,
  minimumPlayers: 5,
  addressStreet: "Rua das Flores, 100",
  addressNeighborhood: "Centro",
  addressCity: "São Paulo",
  addressState: "SP",
  addressZipCode: "01310100",
  coverImageUrl: "/brand/match-cover-fallback.svg",
  occurrenceCount: 1,
  occurrences: [
    {
      occurrenceId: "occ-single",
      startsAt: "2027-03-10T22:00:00.000Z",
      endsAt: "2027-03-10T23:00:00.000Z",
    },
  ],
};

const SERIES_RESPONSE = {
  ...SINGLE_RESPONSE,
  id: "series-1",
  occurrenceCount: 3,
  occurrences: [
    {
      occurrenceId: "occ-1",
      startsAt: "2027-03-10T22:00:00.000Z",
      endsAt: "2027-03-10T23:00:00.000Z",
    },
    {
      occurrenceId: "occ-2",
      startsAt: "2027-03-17T22:00:00.000Z",
      endsAt: "2027-03-17T23:00:00.000Z",
    },
    {
      occurrenceId: "occ-3",
      startsAt: "2027-03-24T22:00:00.000Z",
      endsAt: "2027-03-24T23:00:00.000Z",
    },
  ],
};

function jsonResponse(status: number, body: unknown) {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

/** Preenche os campos obrigatórios (mesmos valores de criar-partida.test.tsx). */
function fillRequiredFields() {
  fireEvent.change(screen.getByTestId("criar-partida-name-input"), {
    target: { value: "Pelada de quinta" },
  });
  fireEvent.change(screen.getByTestId("criar-partida-sport-category-select"), {
    target: { value: "Futsal" },
  });
  fireEvent.change(
    screen.getByTestId("criar-partida-competition-level-select"),
    { target: { value: "Recreativo" } },
  );
  fireEvent.change(screen.getByTestId("criar-partida-price-input"), {
    target: { value: "R$ 25,50" },
  });
  fireEvent.change(screen.getByTestId("criar-partida-approval-mode-select"), {
    target: { value: "Manual" },
  });
  fireEvent.change(screen.getByTestId("criar-partida-start-date-input"), {
    target: { value: "2027-03-10" },
  });
  fireEvent.change(screen.getByTestId("criar-partida-start-time-input"), {
    target: { value: "19:00" },
  });
  fireEvent.change(screen.getByTestId("criar-partida-duration-select"), {
    target: { value: "60" },
  });
  fireEvent.change(screen.getByTestId("criar-partida-total-capacity-input"), {
    target: { value: "10" },
  });
  fireEvent.change(screen.getByTestId("criar-partida-minimum-players-input"), {
    target: { value: "5" },
  });
  fireEvent.change(screen.getByTestId("criar-partida-address-street-input"), {
    target: { value: "Rua das Flores, 100" },
  });
  fireEvent.change(
    screen.getByTestId("criar-partida-address-neighborhood-input"),
    { target: { value: "Centro" } },
  );
  fireEvent.change(screen.getByTestId("criar-partida-address-city-input"), {
    target: { value: "São Paulo" },
  });
  pickOption("criar-partida-address-state-select", "SP");
  fireEvent.change(screen.getByTestId("criar-partida-address-zip-code-input"), {
    target: { value: "01310-100" },
  });
}

function setRecurrenceType(value: string) {
  fireEvent.change(screen.getByTestId("criar-partida-recurrence-type"), {
    target: { value },
  });
}

function setLimitKind(value: "endDate" | "count") {
  fireEvent.change(screen.getByTestId("criar-partida-recurrence-limit-kind"), {
    target: { value },
  });
}

function submit() {
  fireEvent.click(screen.getByTestId("criar-partida-submit"));
}

/** Corpo JSON da última chamada de POST /api/v1/matches. */
function lastBody(): Record<string, unknown> {
  const [, options] = apiFetchMock.mock.calls[0] as [string, RequestInit];
  return JSON.parse(options.body as string) as Record<string, unknown>;
}

describe("CriarPartidaPage: recorrência (spec 0013, Fatia 3)", () => {
  beforeEach(() => {
    pushMock.mockClear();
    apiFetchMock.mockReset();
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  describe("select Repetição e campos de limite", () => {
    it("tem as 5 opções na ordem certa e começa em Única", () => {
      render(<CriarPartidaPage />);

      const select = screen.getByTestId(
        "criar-partida-recurrence-type",
      ) as HTMLSelectElement;
      expect(select.value).toBe("Single");

      const options = Array.from(select.options).map((option) => [
        option.value,
        option.textContent,
      ]);
      expect(options).toEqual([
        ["Single", "Única"],
        ["Daily", "Diária"],
        ["Weekly", "Semanal"],
        ["Biweekly", "Quinzenal"],
        ["Monthly", "Mensal"],
      ]);
    });

    it("sem recorrência (Única) não há seletor de limite nem campo de data/quantidade", () => {
      render(<CriarPartidaPage />);

      expect(
        screen.queryByTestId("criar-partida-recurrence-limit-kind"),
      ).not.toBeInTheDocument();
      expect(
        screen.queryByTestId("criar-partida-recurrence-end-date"),
      ).not.toBeInTheDocument();
      expect(
        screen.queryByTestId("criar-partida-recurrence-count"),
      ).not.toBeInTheDocument();
    });

    it("com Semanal aparecem o seletor 'Terminar por' e o campo de data final (padrão)", () => {
      render(<CriarPartidaPage />);

      setRecurrenceType("Weekly");

      expect(
        screen.getByTestId("criar-partida-recurrence-limit-kind"),
      ).toBeInTheDocument();
      expect(
        (
          screen.getByTestId(
            "criar-partida-recurrence-limit-kind",
          ) as HTMLSelectElement
        ).value,
      ).toBe("endDate");
      expect(
        screen.getByTestId("criar-partida-recurrence-end-date"),
      ).toBeInTheDocument();
      expect(
        screen.queryByTestId("criar-partida-recurrence-count"),
      ).not.toBeInTheDocument();
    });

    it("trocar Data final por Quantidade alterna o campo e vice-versa", () => {
      render(<CriarPartidaPage />);
      setRecurrenceType("Monthly");

      setLimitKind("count");
      expect(
        screen.getByTestId("criar-partida-recurrence-count"),
      ).toBeInTheDocument();
      expect(
        screen.queryByTestId("criar-partida-recurrence-end-date"),
      ).not.toBeInTheDocument();

      setLimitKind("endDate");
      expect(
        screen.getByTestId("criar-partida-recurrence-end-date"),
      ).toBeInTheDocument();
      expect(
        screen.queryByTestId("criar-partida-recurrence-count"),
      ).not.toBeInTheDocument();
    });

    it("voltar para Única esconde todos os campos de limite", () => {
      render(<CriarPartidaPage />);
      setRecurrenceType("Daily");
      setRecurrenceType("Single");

      expect(
        screen.queryByTestId("criar-partida-recurrence-limit-kind"),
      ).not.toBeInTheDocument();
      expect(
        screen.queryByTestId("criar-partida-recurrence-end-date"),
      ).not.toBeInTheDocument();
    });
  });

  describe("corpo enviado", () => {
    it("Única não envia nenhum campo de recorrência", async () => {
      apiFetchMock.mockResolvedValueOnce(jsonResponse(201, SINGLE_RESPONSE));

      render(<CriarPartidaPage />);
      fillRequiredFields();
      submit();

      await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
      const body = lastBody();
      expect(body).not.toHaveProperty("recurrenceType");
      expect(body).not.toHaveProperty("recurrenceEndDate");
      expect(body).not.toHaveProperty("recurrenceCount");
    });

    it("Semanal por quantidade envia recurrenceType e recurrenceCount (número), sem data final", async () => {
      apiFetchMock.mockResolvedValueOnce(jsonResponse(201, SERIES_RESPONSE));

      render(<CriarPartidaPage />);
      fillRequiredFields();
      setRecurrenceType("Weekly");
      setLimitKind("count");
      fireEvent.change(screen.getByTestId("criar-partida-recurrence-count"), {
        target: { value: "3" },
      });
      submit();

      await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
      const body = lastBody();
      expect(body.recurrenceType).toBe("Weekly");
      expect(body.recurrenceCount).toBe(3);
      expect(body).not.toHaveProperty("recurrenceEndDate");
    });

    it("Mensal por data final envia recurrenceEndDate cru YYYY-MM-DD (sem toISOString)", async () => {
      apiFetchMock.mockResolvedValueOnce(jsonResponse(201, SERIES_RESPONSE));

      render(<CriarPartidaPage />);
      fillRequiredFields();
      setRecurrenceType("Monthly");
      fireEvent.change(
        screen.getByTestId("criar-partida-recurrence-end-date"),
        {
          target: { value: "2027-06-30" },
        },
      );
      submit();

      await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
      const body = lastBody();
      expect(body.recurrenceType).toBe("Monthly");
      expect(body.recurrenceEndDate).toBe("2027-06-30");
      expect(body).not.toHaveProperty("recurrenceCount");
    });
  });

  describe("erros 400 por campo", () => {
    it("RecurrenceType, RecurrenceEndDate e RecurrenceCount aparecem sob o campo correspondente", async () => {
      apiFetchMock.mockResolvedValueOnce(
        jsonResponse(400, {
          errors: {
            RecurrenceType: ["Tipo de repetição inválido."],
          },
        }),
      );

      render(<CriarPartidaPage />);
      fillRequiredFields();
      setRecurrenceType("Weekly");
      // Data final preenchida: o `required` do campo bloquearia o envio (jsdom valida o form).
      fireEvent.change(
        screen.getByTestId("criar-partida-recurrence-end-date"),
        {
          target: { value: "2027-06-30" },
        },
      );
      submit();

      expect(
        await screen.findByTestId("criar-partida-recurrence-type-error"),
      ).toHaveTextContent("Tipo de repetição inválido.");
      expect(
        screen
          .getByTestId("criar-partida-recurrence-type")
          .getAttribute("aria-invalid"),
      ).toBe("true");
    });

    it("erro de data final vai para o campo de data final", async () => {
      apiFetchMock.mockResolvedValueOnce(
        jsonResponse(400, {
          errors: {
            RecurrenceEndDate: [
              "A data final não pode ser anterior ao início.",
            ],
          },
        }),
      );

      render(<CriarPartidaPage />);
      fillRequiredFields();
      setRecurrenceType("Weekly");
      fireEvent.change(
        screen.getByTestId("criar-partida-recurrence-end-date"),
        {
          target: { value: "2027-03-01" },
        },
      );
      submit();

      expect(
        await screen.findByTestId("criar-partida-recurrence-end-date-error"),
      ).toHaveTextContent("A data final não pode ser anterior ao início.");
      expect(
        screen.queryByTestId("criar-partida-error"),
      ).not.toBeInTheDocument();
    });

    // O `max=52` do input bloqueia 60 no próprio navegador (o envio nem sai), então
    // o caso usa 10 (dentro da faixa) e simula a recusa do back.
    it("erro de quantidade vai para o campo de quantidade", async () => {
      apiFetchMock.mockResolvedValueOnce(
        jsonResponse(400, {
          errors: {
            RecurrenceCount: ["A série deve ter entre 2 e 52 datas."],
          },
        }),
      );

      render(<CriarPartidaPage />);
      fillRequiredFields();
      setRecurrenceType("Weekly");
      setLimitKind("count");
      fireEvent.change(screen.getByTestId("criar-partida-recurrence-count"), {
        target: { value: "10" },
      });
      submit();

      expect(
        await screen.findByTestId("criar-partida-recurrence-count-error"),
      ).toHaveTextContent("A série deve ter entre 2 e 52 datas.");
    });
  });

  describe("prévia", () => {
    it("aparece com série válida (dia 10/03/2027 na primeira data) e some em Única", async () => {
      render(<CriarPartidaPage />);
      fillRequiredFields();
      setRecurrenceType("Weekly");
      setLimitKind("count");
      fireEvent.change(screen.getByTestId("criar-partida-recurrence-count"), {
        target: { value: "3" },
      });

      const preview = await screen.findByTestId(
        "criar-partida-recurrence-preview",
      );
      // Datas exatas dependem do fuso do navegador de teste: confere o texto e o dia.
      expect(preview).toHaveTextContent(/^3 datas: de 10\/03\/2027/);
      expect(preview).toHaveTextContent(/a 24\/03\/2027/);

      setRecurrenceType("Single");
      expect(
        screen.queryByTestId("criar-partida-recurrence-preview"),
      ).not.toBeInTheDocument();
    });

    it("não aparece com quantidade 1 (sem série para exibir)", () => {
      render(<CriarPartidaPage />);
      fillRequiredFields();
      setRecurrenceType("Weekly");
      setLimitKind("count");
      fireEvent.change(screen.getByTestId("criar-partida-recurrence-count"), {
        target: { value: "1" },
      });

      expect(
        screen.queryByTestId("criar-partida-recurrence-preview"),
      ).not.toBeInTheDocument();
    });

    it("a prévia fica numa região aria-live='polite'", () => {
      render(<CriarPartidaPage />);
      fillRequiredFields();
      setRecurrenceType("Weekly");
      setLimitKind("count");
      fireEvent.change(screen.getByTestId("criar-partida-recurrence-count"), {
        target: { value: "3" },
      });

      expect(
        screen
          .getByTestId("criar-partida-recurrence-preview")
          .closest('[aria-live="polite"]'),
      ).not.toBeNull();
    });

    it("série com mais de 52 datas (data final 01/05/2027 = 53): some a prévia e avisa, em aria-live", () => {
      render(<CriarPartidaPage />);
      fillRequiredFields();
      setRecurrenceType("Daily");
      fireEvent.change(
        screen.getByTestId("criar-partida-recurrence-end-date"),
        {
          target: { value: "2027-05-01" },
        },
      );

      const warning = screen.getByTestId("criar-partida-recurrence-too-long");
      expect(warning).toHaveTextContent(
        "A série passa de 52 datas; escolha uma data final mais próxima.",
      );
      expect(warning.closest('[aria-live="polite"]')).not.toBeNull();
      expect(
        screen.queryByTestId("criar-partida-recurrence-preview"),
      ).not.toBeInTheDocument();
    });

    it("exatamente 52 datas (data final 30/04/2027): mostra a prévia e não avisa", () => {
      render(<CriarPartidaPage />);
      fillRequiredFields();
      setRecurrenceType("Daily");
      fireEvent.change(
        screen.getByTestId("criar-partida-recurrence-end-date"),
        {
          target: { value: "2027-04-30" },
        },
      );

      expect(
        screen.getByTestId("criar-partida-recurrence-preview"),
      ).toHaveTextContent(/^52 datas/);
      expect(
        screen.queryByTestId("criar-partida-recurrence-too-long"),
      ).not.toBeInTheDocument();
    });

    it("quantidade 53 também avisa e não mostra prévia", () => {
      render(<CriarPartidaPage />);
      fillRequiredFields();
      setRecurrenceType("Weekly");
      setLimitKind("count");
      fireEvent.change(screen.getByTestId("criar-partida-recurrence-count"), {
        target: { value: "53" },
      });

      expect(
        screen.getByTestId("criar-partida-recurrence-too-long"),
      ).toBeInTheDocument();
      expect(
        screen.queryByTestId("criar-partida-recurrence-preview"),
      ).not.toBeInTheDocument();
    });

    it("não aparece enquanto a data final está vazia", () => {
      render(<CriarPartidaPage />);
      fillRequiredFields();
      setRecurrenceType("Daily");

      expect(
        screen.queryByTestId("criar-partida-recurrence-preview"),
      ).not.toBeInTheDocument();
    });
  });

  describe("tela de sucesso", () => {
    it("série: 'Série criada com 3 datas' com um link por data para /matches/{id}?occurrenceId=…", async () => {
      apiFetchMock.mockResolvedValueOnce(jsonResponse(201, SERIES_RESPONSE));

      render(<CriarPartidaPage />);
      fillRequiredFields();
      setRecurrenceType("Weekly");
      setLimitKind("count");
      fireEvent.change(screen.getByTestId("criar-partida-recurrence-count"), {
        target: { value: "3" },
      });
      submit();

      expect(
        await screen.findByTestId("criar-partida-success"),
      ).toHaveTextContent("Série criada com 3 datas");

      const list = screen.getByTestId("criar-partida-success-occurrences");
      expect(list.querySelectorAll("a")).toHaveLength(3);
      expect(
        screen.getByTestId("criar-partida-success-occurrence-occ-1"),
      ).toHaveAttribute("href", "/matches/series-1?occurrenceId=occ-1");
      expect(
        screen.getByTestId("criar-partida-success-occurrence-occ-2"),
      ).toHaveAttribute("href", "/matches/series-1?occurrenceId=occ-2");
      expect(
        screen.getByTestId("criar-partida-success-occurrence-occ-3"),
      ).toHaveAttribute("href", "/matches/series-1?occurrenceId=occ-3");
    });

    it("partida única: mensagem de sucesso atual, sem lista de datas", async () => {
      apiFetchMock.mockResolvedValueOnce(jsonResponse(201, SINGLE_RESPONSE));

      render(<CriarPartidaPage />);
      fillRequiredFields();
      submit();

      expect(
        await screen.findByTestId("criar-partida-success"),
      ).toHaveTextContent("Partida criada com sucesso!");
      expect(
        screen.queryByTestId("criar-partida-success-occurrences"),
      ).not.toBeInTheDocument();
      expect(
        screen.getByTestId("criar-partida-success-name"),
      ).toHaveTextContent("Pelada de quinta");
    });
  });
});
