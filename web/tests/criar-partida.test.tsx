import { pickOption } from "./support/pick-option";
import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import CriarPartidaPage from "@/app/partidas/criar/page";
import { routeApiFetchWithGroups } from "./support/groups-fetch";

/**
 * Tester, Fatia 3 da `.plans/0006-match-creation-plan.md`: testes de
 * componente da tela `/partidas/criar` (validação client-side e estados de
 * resposta do `POST /api/v1/matches`). `useAuth` (sessão já resolvida como
 * `authenticated`) e `apiFetch` são mockados — sem back-end real; a jornada
 * completa fica em `e2e/match-creation.spec.ts`.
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

const MATCH_RESPONSE = {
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
};

function jsonResponse(status: number, body: unknown) {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

/** Preenche todos os campos obrigatórios com valores válidos. */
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

function submit() {
  fireEvent.click(screen.getByTestId("criar-partida-submit"));
}

describe("CriarPartidaPage", () => {
  beforeEach(() => {
    pushMock.mockClear();
    apiFetchMock.mockReset();
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("renderiza o formulário vazio, sem modo de aprovação pré-selecionado (R6)", () => {
    render(<CriarPartidaPage />);

    expect(screen.getByTestId("criar-partida-form")).toBeInTheDocument();

    const approval = screen.getByTestId(
      "criar-partida-approval-mode-select",
    ) as HTMLSelectElement;
    expect(approval.value).toBe("");
    expect(approval.required).toBe(true);

    expect(
      (screen.getByTestId("criar-partida-name-input") as HTMLInputElement)
        .value,
    ).toBe("");
    expect(
      (
        screen.getByTestId(
          "criar-partida-sport-category-select",
        ) as HTMLSelectElement
      ).value,
    ).toBe("");
    expect(
      (
        screen.getByTestId(
          "criar-partida-competition-level-select",
        ) as HTMLSelectElement
      ).value,
    ).toBe("");
  });

  it("oferece exatamente as 2 opções de modo de aprovação, com o rótulo 'Automática'", () => {
    render(<CriarPartidaPage />);

    const approval = screen.getByTestId(
      "criar-partida-approval-mode-select",
    ) as HTMLSelectElement;
    const values = Array.from(approval.options)
      .filter((option) => option.value !== "")
      .map((option) => [option.value, option.textContent]);

    expect(values).toEqual([
      ["Manual", "Manual"],
      ["Automatic", "Automática"],
    ]);
  });

  it("oferece as 3 categorias e os 3 níveis esperados", () => {
    render(<CriarPartidaPage />);

    const categories = Array.from(
      (
        screen.getByTestId(
          "criar-partida-sport-category-select",
        ) as HTMLSelectElement
      ).options,
    )
      .filter((option) => option.value !== "")
      .map((option) => option.value);
    expect(categories).toEqual(["Futsal", "Society", "Campo"]);

    const levels = Array.from(
      (
        screen.getByTestId(
          "criar-partida-competition-level-select",
        ) as HTMLSelectElement
      ).options,
    )
      .filter((option) => option.value !== "")
      .map((option) => [option.value, option.textContent]);
    expect(levels).toEqual([
      ["Recreativo", "Recreativo"],
      ["Rachao", "Rachão"],
      ["Campeonato", "Campeonato"],
    ]);
  });

  it("não envia nada ao back enquanto os campos obrigatórios estão vazios", () => {
    render(<CriarPartidaPage />);

    // Os campos obrigatórios têm `required` (validação nativa do HTML5).
    expect(screen.getByTestId("criar-partida-name-input")).toBeRequired();
    expect(screen.getByTestId("criar-partida-start-date-input")).toBeRequired();
    expect(
      screen.getByTestId("criar-partida-address-zip-code-input"),
    ).toBeRequired();

    submit();

    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("partida gratuita desabilita o preço e remove o required; desmarcar reabilita", () => {
    render(<CriarPartidaPage />);

    const price = screen.getByTestId(
      "criar-partida-price-input",
    ) as HTMLInputElement;
    const free = screen.getByTestId(
      "criar-partida-is-free-checkbox",
    ) as HTMLInputElement;

    expect(price.disabled).toBe(false);
    expect(price.required).toBe(true);

    fireEvent.click(free);

    expect(free.checked).toBe(true);
    expect(price.disabled).toBe(true);
    expect(price.required).toBe(false);

    fireEvent.click(free);

    expect(price.disabled).toBe(false);
    expect(price.required).toBe(true);
  });

  it("envia isFree=true e pricePerParticipant=null quando a partida é gratuita", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(201, MATCH_RESPONSE));

    render(<CriarPartidaPage />);
    fillRequiredFields();
    fireEvent.click(screen.getByTestId("criar-partida-is-free-checkbox"));
    submit();

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    const [path, options] = apiFetchMock.mock.calls[0] as [string, RequestInit];
    expect(path).toBe("/api/v1/matches");
    expect(options.method).toBe("POST");

    const body = JSON.parse(options.body as string);
    expect(body.isFree).toBe(true);
    expect(body.pricePerParticipant).toBeNull();
    expect(body.approvalMode).toBe("Manual");
    expect(body.addressZipCode).toBe("01310100");
  });

  it("não envia prefilledSlots quando o campo fica em branco", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(201, MATCH_RESPONSE));

    render(<CriarPartidaPage />);
    fillRequiredFields();
    submit();

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    const [, options] = apiFetchMock.mock.calls[0] as [string, RequestInit];
    expect(JSON.parse(options.body as string)).not.toHaveProperty(
      "prefilledSlots",
    );
  });

  it("envia prefilledSlots como número quando preenchido (spec 0033)", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(201, MATCH_RESPONSE));

    render(<CriarPartidaPage />);
    fillRequiredFields();
    fireEvent.change(
      screen.getByTestId("criar-partida-prefilled-slots-input"),
      { target: { value: "8" } },
    );
    submit();

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    const [, options] = apiFetchMock.mock.calls[0] as [string, RequestInit];
    expect(JSON.parse(options.body as string).prefilledSlots).toBe(8);
  });

  it("mostra 'N vagas abertas' ao vivo: capacidade menos o valor (ou menos 1 se vazio)", () => {
    render(<CriarPartidaPage />);
    const openSlots = screen.getByTestId("criar-partida-open-slots");
    expect(openSlots).toHaveAttribute("role", "status");
    expect(
      screen.getByTestId("criar-partida-prefilled-slots-input"),
    ).toHaveAttribute(
      "aria-describedby",
      expect.stringContaining("prefilledSlots-open"),
    );

    fireEvent.change(screen.getByTestId("criar-partida-total-capacity-input"), {
      target: { value: "15" },
    });
    expect(openSlots).toHaveTextContent("14 vagas abertas");

    fireEvent.change(
      screen.getByTestId("criar-partida-prefilled-slots-input"),
      { target: { value: "8" } },
    );
    expect(openSlots).toHaveTextContent("7 vagas abertas");

    fireEvent.change(
      screen.getByTestId("criar-partida-prefilled-slots-input"),
      { target: { value: "14" } },
    );
    expect(openSlots).toHaveTextContent("1 vaga aberta");
  });

  it("bloqueia o envio e mostra erro no campo quando prefilledSlots está fora de 1..capacidade", () => {
    render(<CriarPartidaPage />);
    fillRequiredFields();

    fireEvent.change(
      screen.getByTestId("criar-partida-prefilled-slots-input"),
      { target: { value: "11" } },
    );
    submit();
    expect(
      screen.getByTestId("criar-partida-prefilled-slots-error"),
    ).toHaveTextContent("capacidade total (10)");

    fireEvent.change(
      screen.getByTestId("criar-partida-prefilled-slots-input"),
      { target: { value: "0" } },
    );
    submit();
    expect(
      screen.getByTestId("criar-partida-prefilled-slots-error"),
    ).toHaveTextContent("a partir de 1");
    expect(apiFetchMock).not.toHaveBeenCalledWith(
      "/api/v1/matches",
      expect.anything(),
    );
  });

  it("mapeia o erro 400 'prefilledSlots' do back para o campo", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(400, {
        title: "One or more validation errors occurred.",
        status: 400,
        errors: { PrefilledSlots: ["Valor fora da faixa."] },
      }),
    );

    render(<CriarPartidaPage />);
    fillRequiredFields();
    submit();

    expect(
      await screen.findByTestId("criar-partida-prefilled-slots-error"),
    ).toHaveTextContent("Valor fora da faixa.");
  });

  it("mostra o estado de sucesso com o nome da partida e a imagem de capa após 201", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(201, MATCH_RESPONSE));

    render(<CriarPartidaPage />);
    fillRequiredFields();
    fireEvent.click(screen.getByTestId("criar-partida-is-free-checkbox"));
    submit();

    const success = await screen.findByTestId("criar-partida-success");
    expect(success).toBeInTheDocument();
    expect(screen.getByTestId("criar-partida-success-name")).toHaveTextContent(
      "Pelada de quinta",
    );

    const cover = screen.getByTestId("criar-partida-success-cover-image");
    expect(cover).toHaveAttribute(
      "src",
      expect.stringContaining("match-cover-fallback.svg"),
    );

    // Sem navegação para tela de detalhes/listagem nesta spec.
    expect(pushMock).not.toHaveBeenCalled();
    expect(screen.queryByTestId("criar-partida-form")).not.toBeInTheDocument();
  });

  it("oferece 'Adicionar capa' depois da criação e uma falha de upload não desfaz a partida criada", async () => {
    apiFetchMock
      .mockResolvedValueOnce(jsonResponse(201, MATCH_RESPONSE))
      .mockResolvedValueOnce(
        jsonResponse(503, {
          type: "https://fecha11.app/errors/image-storage-unavailable",
        }),
      );

    render(<CriarPartidaPage />);
    fillRequiredFields();
    fireEvent.click(screen.getByTestId("criar-partida-is-free-checkbox"));
    submit();
    await screen.findByTestId("criar-partida-success");

    expect(screen.getByTestId("criar-partida-capa-picker")).toBeInTheDocument();

    fireEvent.change(screen.getByTestId("criar-partida-capa-file-input"), {
      target: {
        files: [
          new File([new Uint8Array(10)], "foto.jpg", { type: "image/jpeg" }),
        ],
      },
    });

    expect(
      await screen.findByTestId("criar-partida-capa-error"),
    ).toHaveTextContent("Não foi possível salvar");
    // A partida criada continua na tela, com o nome e o fallback.
    expect(screen.getByTestId("criar-partida-success-name")).toHaveTextContent(
      "Pelada de quinta",
    );
    expect(
      screen.getByTestId("criar-partida-success-cover-image"),
    ).toHaveAttribute(
      "src",
      expect.stringContaining("match-cover-fallback.svg"),
    );
  });

  it("mostra a mensagem de erro sob os campos 'name' e 'approvalMode' ao receber 400 de validação", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(400, {
        type: "https://tools.ietf.org/html/rfc9110#section-15.5.1",
        title: "One or more validation errors occurred.",
        status: 400,
        errors: {
          Name: ["O nome da partida é obrigatório."],
          ApprovalMode: ["Modo de aprovação inválido."],
        },
      }),
    );

    render(<CriarPartidaPage />);
    fillRequiredFields();
    submit();

    expect(
      await screen.findByTestId("criar-partida-name-error"),
    ).toHaveTextContent("O nome da partida é obrigatório.");
    expect(
      screen.getByTestId("criar-partida-approval-mode-error"),
    ).toHaveTextContent("Modo de aprovação inválido.");

    // Erro de campo não cai na caixa geral de erro.
    expect(
      screen.queryByTestId("criar-partida-success"),
    ).not.toBeInTheDocument();
    expect(
      screen
        .getByTestId("criar-partida-name-input")
        .getAttribute("aria-invalid"),
    ).toBe("true");
  });

  it("mapeia erro de desserialização por path JSON (ex. '$.approvalMode') para o campo correto", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(400, {
        errors: {
          "$.approvalMode": ["The JSON value could not be converted."],
        },
      }),
    );

    render(<CriarPartidaPage />);
    fillRequiredFields();
    submit();

    expect(
      await screen.findByTestId("criar-partida-approval-mode-error"),
    ).toHaveTextContent("The JSON value could not be converted.");
  });

  it("mostra o limite de partidas com link para a assinatura ao receber 409 match-limit-reached (spec 0029)", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(409, {
        type: "https://fecha11.app/errors/match-limit-reached",
        title: "Limite de partidas atingido",
        detail: "Você já tem 3 partidas ativas.",
        status: 409,
      }),
    );

    render(<CriarPartidaPage />);
    fillRequiredFields();
    submit();

    expect(await screen.findByTestId("criar-partida-limit")).toHaveTextContent(
      "Você já tem 3 partidas ativas.",
    );
    expect(screen.getByTestId("criar-partida-limit-assinar")).toHaveAttribute(
      "href",
      "/assinatura",
    );
    expect(
      screen.queryByTestId("criar-partida-success"),
    ).not.toBeInTheDocument();
  });

  it("mostra a mensagem específica de endereço não encontrado ao receber 400 address-not-geocoded", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(400, {
        type: "https://fecha11.app/errors/address-not-geocoded",
        title: "Endereço não encontrado",
        status: 400,
      }),
    );

    render(<CriarPartidaPage />);
    fillRequiredFields();
    submit();

    expect(await screen.findByTestId("criar-partida-error")).toHaveTextContent(
      "Não foi possível localizar o endereço informado.",
    );
    expect(
      screen.queryByTestId("criar-partida-success"),
    ).not.toBeInTheDocument();
  });

  it("mostra a mensagem específica de serviço indisponível ao receber 503 geocoding-unavailable", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(503, {
        type: "https://fecha11.app/errors/geocoding-unavailable",
        title: "Serviço de localização indisponível",
        status: 503,
      }),
    );

    render(<CriarPartidaPage />);
    fillRequiredFields();
    submit();

    expect(await screen.findByTestId("criar-partida-error")).toHaveTextContent(
      "serviço de localização indisponível",
    );
    expect(
      screen.queryByTestId("criar-partida-success"),
    ).not.toBeInTheDocument();
  });
});
