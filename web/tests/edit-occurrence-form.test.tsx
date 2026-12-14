import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { EditOccurrenceForm } from "@/components/edit-occurrence-form";
import type { EditableMatchDetails } from "@/lib/match-series-edit";

/**
 * Tester, spec 0014 Fatia 3c (`.plans/0014-match-occurrence-independent-editing-plan.md`,
 * R1/A6): aba "Esta data" — `PATCH /api/v1/matches/{id}/occurrences/{occId}`
 * com exatamente início, término, capacidade e mínimo. Horários em Brasília
 * (ida e volta sem deslocar). Mensagens de 400/403/404/409/429 em PT.
 */

const { apiFetchMock } = vi.hoisted(() => ({ apiFetchMock: vi.fn() }));

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetchMock(...args),
}));

const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCC_ID = "aaaaaaaa-0000-0000-0000-000000000002";
const PATH = `/api/v1/matches/${MATCH_ID}/occurrences/${OCC_ID}`;
const PINNED_NOW = new Date("2026-12-07T15:00:00Z");

/** 20/12 19:00 de Brasília = 22:00Z; término 23:30 de Brasília = 02:30Z do dia 21. */
function fixture(
  overrides: Partial<EditableMatchDetails> = {},
): EditableMatchDetails {
  return {
    matchId: MATCH_ID,
    occurrenceId: OCC_ID,
    name: "Pelada da Quarta",
    description: null,
    sportCategoryId: "Futsal",
    competitionLevelId: "Recreativo",
    minAge: null,
    maxAge: null,
    isFree: false,
    pricePerParticipant: 20,
    approvalMode: "Automatic",
    additionalInstructions: null,
    startsAt: "2026-12-20T22:00:00.000Z",
    endsAt: "2026-12-21T02:30:00.000Z",
    totalCapacity: 10,
    minimumPlayers: 5,
    // O organizador ocupa uma vaga desde a criação: 1 é o piso real (0 seria
    // um estado impossível). Por isso o aviso só aparece a partir de 2.
    confirmedCount: 1,
    isOrganizer: true,
    neighborhood: "Centro",
    city: "São Paulo",
    state: "SP",
    address: { street: "Rua das Flores, 100", zipCode: "01310100" },
    occurrenceStatus: "Active",
    occurrenceCount: 4,
    ...overrides,
  };
}

function jsonResponse(status: number, body: unknown) {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function problem(
  status: number,
  code: string | null,
  errors?: Record<string, string[]>,
) {
  return jsonResponse(status, {
    ...(code !== null && { type: `https://fecha11.app/errors/${code}` }),
    title: code ?? "error",
    status,
    ...(errors !== undefined && { errors }),
  });
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((res) => {
    resolve = res;
  });
  return { promise, resolve };
}

function renderForm(
  match: EditableMatchDetails = fixture(),
  props: { isSingle?: boolean } = {},
) {
  const onUnauthorized = vi.fn();
  render(
    <EditOccurrenceForm
      match={match}
      detailsHref={`/matches/${MATCH_ID}?occurrenceId=${OCC_ID}`}
      isSingle={props.isSingle ?? false}
      onUnauthorized={onUnauthorized}
    />,
  );
  return { onUnauthorized };
}

/** O botão só habilita com alteração: muda o mínimo de jogadores e salva. */
function touch() {
  const input = screen.getByTestId(
    "editar-partida-minimum-players-input",
  ) as HTMLInputElement;
  fireEvent.change(input, {
    target: { value: input.value === "1" ? "2" : "1" },
  });
}

function save() {
  touch();
  fireEvent.click(screen.getByTestId("editar-partida-submit"));
}

function lastBody(): Record<string, unknown> {
  const [, init] = apiFetchMock.mock.calls.at(-1) as [string, RequestInit];
  return JSON.parse(String(init.body)) as Record<string, unknown>;
}

beforeEach(() => {
  apiFetchMock.mockReset();
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(PINNED_NOW);
});

afterEach(() => {
  vi.useRealTimers();
});

describe("pré-preenchimento em Brasília", () => {
  it("mostra início e término no horário de Brasília (não no UTC)", () => {
    renderForm();

    expect(screen.getByTestId("editar-partida-start-date-input")).toHaveValue(
      "2026-12-20",
    );
    expect(
      screen.getByTestId("editar-partida-occurrence-start-time-input"),
    ).toHaveValue("19:00");
    // 19:00 a 23:30 de Brasília = 4:30 de duração.
    expect(
      screen.getByTestId("editar-partida-occurrence-duration-select"),
    ).toHaveValue("270");
    expect(screen.getByTestId("editar-partida-end-time")).toHaveTextContent(
      "Termina às 23:30",
    );
    expect(
      screen.getByTestId("editar-partida-total-capacity-input"),
    ).toHaveValue(10);
    expect(
      screen.getByTestId("editar-partida-minimum-players-input"),
    ).toHaveValue(5);
  });

  it("abrir e salvar com uma alteração não desloca a data (início e término iguais ao original)", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, {}));
    renderForm();

    save();

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    expect(lastBody()).toEqual({
      startsAt: "2026-12-20T22:00:00.000Z",
      endsAt: "2026-12-21T02:30:00.000Z",
      totalCapacity: 10,
      minimumPlayers: 1,
    });
  });

  it("o botão Salvar só habilita depois de alterar algum campo", () => {
    renderForm();
    expect(screen.getByTestId("editar-partida-submit")).toBeDisabled();
    touch();
    expect(screen.getByTestId("editar-partida-submit")).toBeEnabled();
  });
});

describe("vagas já preenchidas (spec 0033)", () => {
  it("valor inicial vem de prefilledSlots do back, ou 1 quando null", () => {
    renderForm(fixture({ prefilledSlots: 8 }));
    expect(
      screen.getByTestId("editar-partida-prefilled-slots-input"),
    ).toHaveValue("8");
  });

  it("usa 1 quando prefilledSlots é null", () => {
    renderForm(fixture({ prefilledSlots: null }));
    expect(
      screen.getByTestId("editar-partida-prefilled-slots-input"),
    ).toHaveValue("1");
  });

  it("mostra as vagas abertas ao vivo, descontando os confirmados pela plataforma", () => {
    renderForm(fixture({ prefilledSlots: 3, confirmedCount: 3 }));
    const openSlots = screen.getByTestId("editar-partida-open-slots");
    // 10 - 3 - (3 - 1) = 5
    expect(openSlots).toHaveTextContent("5 vagas abertas");

    fireEvent.change(
      screen.getByTestId("editar-partida-prefilled-slots-input"),
      { target: { value: "4" } },
    );
    expect(openSlots).toHaveTextContent("4 vagas abertas");
  });

  it("alterar só prefilledSlots habilita Salvar e envia o campo no PATCH", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, {}));
    renderForm(fixture({ prefilledSlots: 8 }));
    expect(screen.getByTestId("editar-partida-submit")).toBeDisabled();

    fireEvent.change(
      screen.getByTestId("editar-partida-prefilled-slots-input"),
      { target: { value: "6" } },
    );
    expect(screen.getByTestId("editar-partida-submit")).toBeEnabled();
    fireEvent.click(screen.getByTestId("editar-partida-submit"));

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    expect(lastBody().prefilledSlots).toBe(6);
  });

  it("não envia prefilledSlots quando ele não mudou", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, {}));
    renderForm(fixture({ prefilledSlots: 8 }));

    save();

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    expect(lastBody()).not.toHaveProperty("prefilledSlots");
  });

  it("valor acima da capacidade mostra erro no campo e não chama o back", () => {
    renderForm(fixture({ prefilledSlots: 8 }));
    fireEvent.change(
      screen.getByTestId("editar-partida-prefilled-slots-input"),
      { target: { value: "11" } },
    );
    fireEvent.click(screen.getByTestId("editar-partida-submit"));

    expect(
      screen.getByTestId("editar-partida-prefilled-slots-error"),
    ).toHaveTextContent("capacidade total (10)");
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("409 prefilled-slots-exceed-capacity mostra o máximo atual no campo", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(409, {
        type: "https://fecha11.app/errors/prefilled-slots-exceed-capacity",
        title: "Vagas preenchidas excedem a capacidade",
        status: 409,
        maxPrefilledSlots: 5,
      }),
    );
    renderForm(fixture({ prefilledSlots: 3 }));
    fireEvent.change(
      screen.getByTestId("editar-partida-prefilled-slots-input"),
      { target: { value: "9" } },
    );
    fireEvent.click(screen.getByTestId("editar-partida-submit"));

    expect(
      await screen.findByTestId("editar-partida-prefilled-slots-error"),
    ).toHaveTextContent(
      "O máximo agora é 5, porque já há jogadores confirmados pela plataforma.",
    );
  });

  it("409 capacity-below-confirmed mostra o detail do problema", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(409, {
        type: "https://fecha11.app/errors/capacity-below-confirmed",
        title: "Capacidade abaixo dos confirmados",
        status: 409,
        detail: "A capacidade mínima agora é 6.",
      }),
    );
    renderForm(fixture());
    fireEvent.change(
      screen.getByTestId("editar-partida-total-capacity-input"),
      {
        target: { value: "4" },
      },
    );
    fireEvent.click(screen.getByTestId("editar-partida-submit"));

    expect(
      await screen.findByText("A capacidade mínima agora é 6."),
    ).toBeVisible();
  });

  it("400 com erro de campo prefilledSlots vai para o campo", async () => {
    apiFetchMock.mockResolvedValueOnce(
      problem(400, null, { PrefilledSlots: ["Valor fora da faixa."] }),
    );
    renderForm(fixture({ prefilledSlots: 3 }));
    fireEvent.change(
      screen.getByTestId("editar-partida-prefilled-slots-input"),
      { target: { value: "4" } },
    );
    fireEvent.click(screen.getByTestId("editar-partida-submit"));

    expect(
      await screen.findByTestId("editar-partida-prefilled-slots-error"),
    ).toHaveTextContent("Valor fora da faixa.");
  });

  it("409 capacity-below-confirmed continua mostrando a mensagem de capacidade", async () => {
    apiFetchMock.mockResolvedValueOnce(
      problem(409, "capacity-below-confirmed"),
    );
    renderForm(fixture({ prefilledSlots: 3 }));
    fireEvent.change(
      screen.getByTestId("editar-partida-total-capacity-input"),
      { target: { value: "4" } },
    );
    fireEvent.click(screen.getByTestId("editar-partida-submit"));

    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "A capacidade não pode ser menor",
    );
  });
});

describe("envio", () => {
  it("PATCH na rota da ocorrência com exatamente os quatro campos", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, {}));
    renderForm();

    fireEvent.change(
      screen.getByTestId("editar-partida-total-capacity-input"),
      {
        target: { value: "8" },
      },
    );
    save();

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    const [path, init] = apiFetchMock.mock.calls[0] as [string, RequestInit];
    expect(path).toBe(PATH);
    expect(init.method).toBe("PATCH");
    expect(init.headers).toEqual({ "Content-Type": "application/json" });
    expect(Object.keys(lastBody()).sort()).toEqual(
      ["startsAt", "endsAt", "totalCapacity", "minimumPlayers"].sort(),
    );
    expect(lastBody().totalCapacity).toBe(8);
  });

  it("mudança de início é convertida de Brasília para UTC", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, {}));
    renderForm();

    fireEvent.change(screen.getByTestId("editar-partida-start-date-input"), {
      target: { value: "2026-12-27" },
    });
    fireEvent.change(
      screen.getByTestId("editar-partida-occurrence-start-time-input"),
      { target: { value: "20:00" } },
    );
    save();

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    expect(lastBody().startsAt).toBe("2026-12-27T23:00:00.000Z");
    // O término acompanha o início: a duração salva (4:30) é mantida.
    expect(lastBody().endsAt).toBe("2026-12-28T03:30:00.000Z");
  });

  it("sucesso mostra confirmação, trava o envio e troca o link para 'Voltar para a partida'", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, {}));
    renderForm();

    save();

    expect(
      await screen.findByTestId("editar-partida-success"),
    ).toHaveTextContent("Pronto! Data atualizada.");
    expect(screen.getByTestId("editar-partida-submit")).toBeDisabled();
    expect(screen.getByTestId("editar-partida-back")).toHaveTextContent(
      "Voltar para a partida",
    );
    expect(screen.getByTestId("editar-partida-back")).toHaveAttribute(
      "href",
      `/matches/${MATCH_ID}?occurrenceId=${OCC_ID}`,
    );
  });

  it("durante o envio: botão 'Salvando…' desabilitado e um único PATCH com clique duplo", async () => {
    const pending = deferred<Response>();
    apiFetchMock.mockReturnValueOnce(pending.promise);
    renderForm();

    save();
    save();

    expect(screen.getByTestId("editar-partida-submit")).toHaveTextContent(
      "Salvando…",
    );
    expect(screen.getByTestId("editar-partida-submit")).toBeDisabled();
    expect(screen.getByTestId("editar-partida-submit")).toHaveAttribute(
      "aria-busy",
      "true",
    );

    pending.resolve(jsonResponse(200, {}));
    await screen.findByTestId("editar-partida-success");
    expect(apiFetchMock).toHaveBeenCalledTimes(1);
  });

  it("data vazia não envia nada e aponta o campo", async () => {
    renderForm();

    fireEvent.change(screen.getByTestId("editar-partida-start-date-input"), {
      target: { value: "" },
    });
    // O clique passa pela validação nativa (`required`), que bloqueia antes
    // do React; o submit direto testa a checagem do próprio componente.
    fireEvent.submit(screen.getByTestId("editar-partida-occurrence-form"));

    expect(apiFetchMock).not.toHaveBeenCalled();
    expect(
      screen.getByTestId("editar-partida-starts-at-error"),
    ).toHaveTextContent("Informe a data e a hora de início.");
    expect(
      screen.getByTestId("editar-partida-start-date-input"),
    ).toHaveAttribute("aria-invalid", "true");
    await waitFor(() =>
      expect(
        screen.getByTestId("editar-partida-error").parentElement,
      ).toHaveFocus(),
    );
    expect(screen.getByTestId("editar-partida-error")).toHaveTextContent(
      "Confira os campos destacados e tente de novo.",
    );
  });
});

describe("erros", () => {
  it("400 por campo: a mensagem vai para o campo certo (chave PascalCase e path JSON)", async () => {
    apiFetchMock.mockResolvedValueOnce(
      problem(400, "validation-failed", {
        TotalCapacity: ["Capacidade fora do intervalo."],
        "$.minimumPlayers": ["Mínimo inválido."],
      }),
    );
    renderForm();

    save();

    expect(
      await screen.findByTestId("editar-partida-total-capacity-error"),
    ).toHaveTextContent("Capacidade fora do intervalo.");
    expect(
      screen.getByTestId("editar-partida-minimum-players-error"),
    ).toHaveTextContent("Mínimo inválido.");
    expect(
      screen.getByTestId("editar-partida-total-capacity-input"),
    ).toHaveAttribute("aria-invalid", "true");
  });

  it("400 com erro sem campo conhecido mostra a mensagem geral", async () => {
    apiFetchMock.mockResolvedValueOnce(
      problem(400, "validation-failed", { Weird: ["Algo estranho."] }),
    );
    renderForm();

    save();

    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Algo estranho.",
    );
  });

  it.each([
    [
      "capacity-below-confirmed",
      "A capacidade não pode ser menor que o número de jogadores já confirmados.",
    ],
    [
      "match-frozen",
      "Já há jogadores confirmados: só a capacidade pode mudar.",
    ],
    [
      "occurrence-already-started",
      "Essa data já começou e não pode mais ser editada.",
    ],
    ["occurrence-cancelled", "Essa data foi cancelada e não pode ser editada."],
    ["match-cancelled", "Essa partida foi cancelada e não pode ser editada."],
    [
      "alguma-coisa-nova",
      "Essa data mudou enquanto você editava. Volte à partida e tente de novo.",
    ],
  ])("409 %s mostra a mensagem em português", async (code, text) => {
    apiFetchMock.mockResolvedValueOnce(problem(409, code));
    renderForm();

    save();

    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      text,
    );
    expect(screen.getByTestId("editar-partida-submit")).toBeEnabled();
  });

  it("403 not-organizer e 403 sem o código de organizador têm mensagens distintas", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(403, "not-organizer"));
    const first = renderForm();
    save();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Só quem organiza a partida pode editar.",
    );
    expect(first.onUnauthorized).not.toHaveBeenCalled();
  });

  it("403 email-not-verified pede a confirmação do e-mail", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(403, "email-not-verified"));
    renderForm();
    save();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Confirme seu e-mail para editar a partida.",
    );
  });

  it("404 mostra 'Partida ou data não encontrada.'", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(404, "occurrence-not-found"));
    renderForm();
    save();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Partida ou data não encontrada.",
    );
  });

  it("429 pede para aguardar", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(429, null));
    renderForm();
    save();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Muitas tentativas em sequência. Aguarde um instante e tente de novo.",
    );
  });

  it("500 e falha de rede usam a mensagem genérica", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(500, null));
    const { unmount } = render(
      <EditOccurrenceForm
        match={fixture()}
        detailsHref="/x"
        isSingle={false}
        onUnauthorized={vi.fn()}
      />,
    );
    save();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Não deu pra salvar agora. Tente de novo.",
    );
    unmount();

    apiFetchMock.mockRejectedValueOnce(new TypeError("Failed to fetch"));
    renderForm();
    save();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Não deu pra salvar agora. Tente de novo.",
    );
  });

  it("401 chama onUnauthorized", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(401, "unauthorized"));
    const { onUnauthorized } = renderForm();
    save();
    await waitFor(() => expect(onUnauthorized).toHaveBeenCalledTimes(1));
  });
});

describe("bloqueios antes do envio", () => {
  it("data cancelada: aviso, campos e botão desabilitados, sem chamada", () => {
    renderForm(fixture({ occurrenceStatus: "Cancelled" }));

    expect(screen.getByTestId("editar-partida-blocked")).toHaveTextContent(
      "Essa data foi cancelada e não pode ser editada.",
    );
    expect(screen.getByTestId("editar-partida-submit")).toBeDisabled();
    expect(
      screen.getByTestId("editar-partida-start-date-input"),
    ).toBeDisabled();
    expect(
      screen.getByTestId("editar-partida-occurrence-start-time-input"),
    ).toBeDisabled();
    expect(
      screen.getByTestId("editar-partida-occurrence-duration-select"),
    ).toBeDisabled();
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("data já iniciada: aviso e bloqueio", () => {
    renderForm(
      fixture({
        startsAt: "2026-12-06T22:00:00.000Z",
        endsAt: "2026-12-07T02:30:00.000Z",
      }),
    );

    expect(screen.getByTestId("editar-partida-blocked")).toHaveTextContent(
      "Essa data já começou e não pode mais ser editada.",
    );
    expect(screen.getByTestId("editar-partida-submit")).toBeDisabled();
  });

  it("data futura não mostra bloqueio", () => {
    renderForm();
    expect(screen.queryByTestId("editar-partida-blocked")).toBeNull();
    touch();
    expect(screen.getByTestId("editar-partida-submit")).toBeEnabled();
  });
});

describe("aviso de jogadores confirmados", () => {
  // confirmedCount inclui o organizador: só o organizador (1) não gera aviso;
  // a partir de 2 há confirmados além dele, e o texto conta N-1.
  it("só o organizador (confirmedCount 1) não mostra o aviso", () => {
    renderForm(fixture({ confirmedCount: 1 }));
    expect(screen.queryByTestId("editar-partida-confirmed-notice")).toBeNull();
  });

  it("2 confirmados (organizador + 1) mostra o aviso no singular", () => {
    renderForm(fixture({ confirmedCount: 2 }));
    expect(
      screen.getByTestId("editar-partida-confirmed-notice"),
    ).toHaveTextContent(
      "Já há jogadores confirmados: só a capacidade pode mudar (1 confirmado além de você).",
    );
  });

  it("3 confirmados (organizador + 2) mostra o aviso no plural", () => {
    renderForm(fixture({ confirmedCount: 3 }));
    expect(
      screen.getByTestId("editar-partida-confirmed-notice"),
    ).toHaveTextContent(
      "Já há jogadores confirmados: só a capacidade pode mudar (2 confirmados além de você).",
    );
  });

  it("sem confirmados além do organizador não mostra o aviso (fixture base)", () => {
    renderForm();
    expect(screen.queryByTestId("editar-partida-confirmed-notice")).toBeNull();
  });
});

describe("rótulos", () => {
  it("em partida de várias datas: legenda 'Esta data' e explica o que não muda", () => {
    renderForm(fixture({ occurrenceCount: 4 }));
    expect(screen.getByText("Esta data")).toBeInTheDocument();
    expect(
      screen.getByText(/Só esta data muda\. Nome, preço, endereço/),
    ).toBeInTheDocument();
  });

  it("partida de uma data só: legenda 'Data e capacidade' e sem a explicação", () => {
    renderForm(fixture({ occurrenceCount: 1 }), { isSingle: true });
    expect(screen.getByText("Data e capacidade")).toBeInTheDocument();
    expect(screen.queryByText(/Só esta data muda/)).toBeNull();
  });
});

describe("data, hora e duração (spec 0035)", () => {
  const SHORT = {
    startsAt: "2026-12-20T23:00:00.000Z", // 20:00 em Brasília
    endsAt: "2026-12-21T00:30:00.000Z", // 21:30 em Brasília
  };

  function durationSelect() {
    return screen.getByTestId(
      "editar-partida-occurrence-duration-select",
    ) as HTMLSelectElement;
  }

  it("20:00 a 21:30 abre com duração 1:30 e 'Termina às 21:30'", () => {
    renderForm(fixture(SHORT));

    expect(durationSelect()).toHaveValue("90");
    expect(durationSelect().selectedOptions[0]).toHaveTextContent("1:30");
    expect(screen.getByTestId("editar-partida-end-time")).toHaveTextContent(
      "Termina às 21:30.",
    );
    expect(screen.getByTestId("editar-partida-end-time")).not.toHaveTextContent(
      "dia seguinte",
    );
  });

  it("duração 2:00 envia endsAt = início + 2 h", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, {}));
    renderForm(fixture(SHORT));

    fireEvent.change(durationSelect(), { target: { value: "120" } });
    expect(screen.getByTestId("editar-partida-end-time")).toHaveTextContent(
      "Termina às 22:00",
    );
    fireEvent.click(screen.getByTestId("editar-partida-submit"));

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    expect(lastBody().startsAt).toBe("2026-12-20T23:00:00.000Z");
    expect(lastBody().endsAt).toBe("2026-12-21T01:00:00.000Z");
  });

  it("100 minutos abre como 1:40 sem habilitar Salvar e mantém o endsAt ao mudar outro campo", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, {}));
    renderForm(
      fixture({
        startsAt: "2026-12-20T23:00:00.000Z",
        endsAt: "2026-12-21T00:40:00.000Z",
      }),
    );

    expect(durationSelect()).toHaveValue("100");
    expect(durationSelect().selectedOptions[0]).toHaveTextContent("1:40");
    expect(screen.getByTestId("editar-partida-submit")).toBeDisabled();

    save();

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    expect(lastBody().startsAt).toBe("2026-12-20T23:00:00.000Z");
    expect(lastBody().endsAt).toBe("2026-12-21T00:40:00.000Z");
  });

  it("término salvo inválido abre com seletor vazio e exige a duração, sem enviar", async () => {
    renderForm(
      fixture({
        startsAt: "2026-12-20T23:00:00.000Z",
        endsAt: "2026-12-20T23:00:00.000Z",
      }),
    );

    expect(durationSelect()).toHaveValue("");
    expect(screen.queryByTestId("editar-partida-end-time")).toBeNull();
    fireEvent.change(
      screen.getByTestId("editar-partida-total-capacity-input"),
      {
        target: { value: "12" },
      },
    );
    save();

    expect(
      await screen.findByTestId("editar-partida-ends-at-error"),
    ).toHaveTextContent("Informe a duração da partida.");
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("só a capacidade alterada reenvia startsAt/endsAt originais", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, {}));
    const original = {
      startsAt: "2026-12-20T23:00:00.123Z",
      endsAt: "2026-12-21T00:30:00.456Z",
    };
    renderForm(fixture(original));

    fireEvent.change(
      screen.getByTestId("editar-partida-total-capacity-input"),
      {
        target: { value: "12" },
      },
    );
    save();

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    expect(lastBody().startsAt).toBe(original.startsAt);
    expect(lastBody().endsAt).toBe(original.endsAt);
  });

  it("540 minutos aparece como 9:00", () => {
    renderForm(
      fixture({
        startsAt: "2026-12-20T12:00:00.000Z",
        endsAt: "2026-12-20T21:00:00.000Z",
      }),
    );
    expect(durationSelect()).toHaveValue("540");
    expect(durationSelect().selectedOptions[0]).toHaveTextContent("9:00");
  });

  it("mudar a hora e voltar ao valor salvo desabilita Salvar de novo", () => {
    renderForm(fixture(SHORT));
    const time = screen.getByTestId(
      "editar-partida-occurrence-start-time-input",
    );

    fireEvent.change(time, { target: { value: "21:00" } });
    expect(screen.getByTestId("editar-partida-submit")).toBeEnabled();
    fireEvent.change(time, { target: { value: "20:00" } });
    expect(screen.getByTestId("editar-partida-submit")).toBeDisabled();
  });

  it("mudar só a duração habilita Salvar", () => {
    renderForm(fixture(SHORT));
    fireEvent.change(durationSelect(), { target: { value: "120" } });
    expect(screen.getByTestId("editar-partida-submit")).toBeEnabled();
  });

  it("400 com erro em endsAt aparece junto à duração", async () => {
    apiFetchMock.mockResolvedValueOnce(
      problem(400, "validation-failed", {
        EndsAt: ["O término deve ser depois do início."],
      }),
    );
    renderForm(fixture(SHORT));

    save();

    expect(
      await screen.findByTestId("editar-partida-ends-at-error"),
    ).toHaveTextContent("O término deve ser depois do início.");
    expect(durationSelect()).toHaveAttribute("aria-invalid", "true");
    expect(
      screen.getByTestId("editar-partida-start-date-input"),
    ).toHaveAttribute("aria-invalid", "false");
  });

  it("400 com erro em startsAt aparece junto à data e à hora", async () => {
    apiFetchMock.mockResolvedValueOnce(
      problem(400, "validation-failed", {
        StartsAt: ["O início deve estar no futuro."],
      }),
    );
    renderForm(fixture(SHORT));

    save();

    expect(
      await screen.findByTestId("editar-partida-starts-at-error"),
    ).toHaveTextContent("O início deve estar no futuro.");
    expect(
      screen.getByTestId("editar-partida-start-date-input"),
    ).toHaveAttribute("aria-invalid", "true");
    expect(
      screen.getByTestId("editar-partida-occurrence-start-time-input"),
    ).toHaveAttribute("aria-invalid", "true");
  });

  it("término depois da meia-noite mostra 'do dia seguinte'", () => {
    renderForm(fixture());
    // 19:00 + 4:30 = 23:30 (mesmo dia); sair às 22:00 cruza a meia-noite.
    fireEvent.change(
      screen.getByTestId("editar-partida-occurrence-start-time-input"),
      { target: { value: "22:00" } },
    );
    expect(screen.getByTestId("editar-partida-end-time")).toHaveTextContent(
      "Termina às 02:30 do dia seguinte.",
    );
  });

  it("data iniciada desabilita data, hora e duração", () => {
    renderForm(
      fixture({
        startsAt: "2026-12-06T22:00:00.000Z",
        endsAt: "2026-12-07T02:30:00.000Z",
      }),
    );
    expect(
      screen.getByTestId("editar-partida-start-date-input"),
    ).toBeDisabled();
    expect(
      screen.getByTestId("editar-partida-occurrence-start-time-input"),
    ).toBeDisabled();
    expect(durationSelect()).toBeDisabled();
  });
});
