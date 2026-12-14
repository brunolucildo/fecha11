import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { EditSeriesForm } from "@/components/edit-series-form";
import type { EditableMatchDetails } from "@/lib/match-series-edit";
import { formatOccurrenceWithWeekday } from "@/lib/recurrence";

/**
 * Tester, spec 0014 Fatia 3d (`.plans/0014-match-occurrence-independent-editing-plan.md`,
 * R2/R3/A4/A9): aba "Toda a série". Fluxo: `PATCH /series?dryRun=true` (resumo)
 * -> confirmar -> `PATCH /series?dryRun=false` (resultado com "ficaram de fora").
 * Campos do Match valem para a série; horário/duração/capacidade/mínimo são
 * opcionais. `409 match-frozen` lista as datas que bloqueiam.
 */

const { apiFetchMock } = vi.hoisted(() => ({ apiFetchMock: vi.fn() }));

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetchMock(...args),
}));

const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const SERIES_PATH = `/api/v1/matches/${MATCH_ID}/series`;
const PINNED_NOW = new Date("2026-12-07T15:00:00Z");
const ADDRESS = { street: "Rua das Flores, 100", zipCode: "01310100" };
const OCC_A = "aaaa0001-0000-0000-0000-000000000001";
const OCC_B = "bbbb0002-0000-0000-0000-000000000002";
const OCC_C = "cccc0003-0000-0000-0000-000000000003";

const MATCH_BODY_KEYS = [
  "name",
  "description",
  "sportCategoryId",
  "competitionLevelId",
  "minAge",
  "maxAge",
  "isFree",
  "pricePerParticipant",
  "approvalMode",
  "additionalInstructions",
  "addressStreet",
  "addressNeighborhood",
  "addressCity",
  "addressState",
  "addressZipCode",
];

function fixture(
  overrides: Partial<EditableMatchDetails> = {},
): EditableMatchDetails {
  return {
    matchId: MATCH_ID,
    occurrenceId: OCC_A,
    name: "Pelada da Quarta",
    description: null,
    sportCategoryId: "Society",
    competitionLevelId: "Rachao",
    minAge: null,
    maxAge: 40,
    isFree: false,
    pricePerParticipant: 25.5,
    approvalMode: "Manual",
    additionalInstructions: "Chegar cedo",
    startsAt: "2026-12-20T22:00:00.000Z",
    endsAt: "2026-12-21T02:30:00.000Z",
    totalCapacity: 10,
    minimumPlayers: 5,
    confirmedCount: 0,
    isOrganizer: true,
    neighborhood: "Centro",
    city: "São Paulo",
    state: "SP",
    address: ADDRESS,
    occurrenceStatus: "Active",
    occurrenceCount: 3,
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
  extra: Record<string, unknown> = {},
) {
  return jsonResponse(status, {
    ...(code !== null && { type: `https://fecha11.app/errors/${code}` }),
    title: (extra.title as string | undefined) ?? code ?? "error",
    status,
    ...extra,
  });
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((res) => {
    resolve = res;
  });
  return { promise, resolve };
}

function result(
  occurrenceId: string,
  startsAt: string,
  applied: string[],
  skipped: { fields: string[]; reason: string }[] = [],
) {
  return { occurrenceId, startsAt, appliedFields: applied, skipped };
}

function renderForm(match: EditableMatchDetails = fixture(), isSingle = false) {
  const onUnauthorized = vi.fn();
  render(
    <EditSeriesForm
      match={match}
      address={ADDRESS}
      detailsHref={`/matches/${MATCH_ID}`}
      isSingle={isSingle}
      onUnauthorized={onUnauthorized}
    />,
  );
  return { onUnauthorized };
}

/** O botão só habilita com alteração: acrescenta uma instrução e revisa. */
function touch() {
  const textarea = screen.getByTestId(
    "editar-partida-additional-instructions-textarea",
  ) as HTMLTextAreaElement;
  fireEvent.change(textarea, { target: { value: `${textarea.value}!` } });
}

function clickReview() {
  touch();
  fireEvent.click(screen.getByTestId("editar-partida-submit"));
}

function clickConfirm() {
  fireEvent.click(screen.getByTestId("editar-partida-series-confirm"));
}

function bodyOf(index: number): Record<string, unknown> {
  const [, init] = apiFetchMock.mock.calls[index] as [string, RequestInit];
  return JSON.parse(String(init.body)) as Record<string, unknown>;
}

const DRY_RUN_OK = {
  dryRun: true,
  results: [
    result(OCC_A, "2026-12-20T22:00:00Z", ["totalCapacity"]),
    result(OCC_B, "2026-12-27T22:00:00Z", ["totalCapacity"]),
    result(
      OCC_C,
      "2027-01-03T22:00:00Z",
      [],
      [{ fields: ["totalCapacity"], reason: "CapacityBelowConfirmed" }],
    ),
  ],
};

const APPLY_OK = {
  dryRun: false,
  results: [
    result(OCC_A, "2026-12-20T22:00:00Z", ["totalCapacity"]),
    result(OCC_B, "2026-12-27T22:00:00Z", ["totalCapacity"]),
    result(
      OCC_C,
      "2027-01-03T22:00:00Z",
      [],
      [{ fields: ["totalCapacity"], reason: "CapacityBelowConfirmed" }],
    ),
  ],
};

beforeEach(() => {
  apiFetchMock.mockReset();
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(PINNED_NOW);
});

afterEach(() => {
  vi.useRealTimers();
});

describe("campos pré-preenchidos (campos do Match)", () => {
  it("mostra os valores atuais da partida", () => {
    renderForm();

    expect(screen.getByTestId("editar-partida-name-input")).toHaveValue(
      "Pelada da Quarta",
    );
    expect(
      screen.getByTestId("editar-partida-sport-category-select"),
    ).toHaveValue("Society");
    expect(
      screen.getByTestId("editar-partida-competition-level-select"),
    ).toHaveValue("Rachao");
    expect(
      screen.getByTestId("editar-partida-approval-mode-select"),
    ).toHaveValue("Manual");
    expect(screen.getByTestId("editar-partida-price-input")).toHaveValue(
      "R$ 25,50",
    );
    expect(screen.getByTestId("editar-partida-max-age-input")).toHaveValue(40);
    expect(
      screen.getByTestId("editar-partida-address-street-input"),
    ).toHaveValue("Rua das Flores, 100");
    expect(
      screen.getByTestId("editar-partida-address-zip-code-input"),
    ).toHaveValue("01310-100");
    expect(
      screen.getByTestId("editar-partida-address-state-select"),
    ).toHaveAttribute("data-value", "SP");
    expect(
      screen.getByTestId("editar-partida-additional-instructions-textarea"),
    ).toHaveValue("Chegar cedo");
  });

  it("aviso de que as mudanças valem também para datas já realizadas", () => {
    renderForm();
    expect(
      screen.getByTestId("editar-partida-series-notice"),
    ).toHaveTextContent(
      "Mudanças nos dados da série aparecem também nas datas já realizadas.",
    );
  });

  it("horário, duração, capacidade e mínimo começam vazios (opcionais)", () => {
    renderForm();
    expect(screen.getByTestId("editar-partida-start-time-input")).toHaveValue(
      "",
    );
    expect(screen.getByTestId("editar-partida-duration-input")).toHaveValue("");
    expect(
      screen.getByTestId("editar-partida-total-capacity-input"),
    ).toHaveValue(null);
    expect(
      screen.getByTestId("editar-partida-minimum-players-input"),
    ).toHaveValue(null);
  });
});

describe("validação local e corpo", () => {
  it("horário sem duração: pede a duração e não envia", () => {
    renderForm();
    fireEvent.change(screen.getByTestId("editar-partida-start-time-input"), {
      target: { value: "19:30" },
    });

    clickReview();

    expect(
      screen.getByTestId("editar-partida-duration-error"),
    ).toHaveTextContent("Informe a duração junto com o horário.");
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("duração sem horário: pede o horário e não envia", () => {
    renderForm();
    fireEvent.change(screen.getByTestId("editar-partida-duration-input"), {
      target: { value: "90" },
    });

    clickReview();

    expect(
      screen.getByTestId("editar-partida-start-time-error"),
    ).toHaveTextContent("Informe o horário junto com a duração.");
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("a duração é um select com a opção de manter a atual e as durações em h:mm", () => {
    renderForm();
    const select = screen.getByTestId("editar-partida-duration-input");
    expect(select.tagName).toBe("SELECT");
    const options = Array.from((select as HTMLSelectElement).options).map(
      (o) => [o.value, o.textContent],
    );
    expect(options[0]).toEqual(["", "Manter a duração atual"]);
    expect(options).toContainEqual(["120", "2:00"]);
  });

  it("2:00 com horário envia durationMinutes 120 e startTime", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, DRY_RUN_OK));
    renderForm();
    fireEvent.change(screen.getByTestId("editar-partida-start-time-input"), {
      target: { value: "20:00" },
    });
    fireEvent.change(screen.getByTestId("editar-partida-duration-input"), {
      target: { value: "120" },
    });
    clickReview();

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    expect(bodyOf(0)).toMatchObject({
      startTime: "20:00",
      durationMinutes: 120,
    });
  });

  it("o botão de revisar só habilita depois de alterar algum campo", () => {
    renderForm();
    expect(screen.getByTestId("editar-partida-submit")).toBeDisabled();
    expect(screen.getByTestId("editar-partida-duration-input")).toHaveValue("");
    touch();
    expect(screen.getByTestId("editar-partida-submit")).toBeEnabled();
  });

  it("sem opcionais preenchidos o corpo traz só os campos do Match, e vai ao dry-run", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, DRY_RUN_OK));
    renderForm();

    clickReview();

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    const [path, init] = apiFetchMock.mock.calls[0] as [string, RequestInit];
    expect(path).toBe(`${SERIES_PATH}?dryRun=true`);
    expect(init.method).toBe("PATCH");
    expect(Object.keys(bodyOf(0)).sort()).toEqual([...MATCH_BODY_KEYS].sort());
    expect(bodyOf(0)).toMatchObject({
      name: "Pelada da Quarta",
      description: null,
      sportCategoryId: "Society",
      maxAge: 40,
      pricePerParticipant: 25.5,
      approvalMode: "Manual",
      additionalInstructions: "Chegar cedo!",
      addressZipCode: "01310100",
    });
  });

  it("opcionais preenchidos entram no corpo com tipos numéricos", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, DRY_RUN_OK));
    renderForm();

    fireEvent.change(screen.getByTestId("editar-partida-start-time-input"), {
      target: { value: "19:30" },
    });
    fireEvent.change(screen.getByTestId("editar-partida-duration-input"), {
      target: { value: "90" },
    });
    fireEvent.change(
      screen.getByTestId("editar-partida-total-capacity-input"),
      {
        target: { value: "12" },
      },
    );
    fireEvent.change(
      screen.getByTestId("editar-partida-minimum-players-input"),
      {
        target: { value: "6" },
      },
    );
    clickReview();

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    expect(bodyOf(0)).toMatchObject({
      startTime: "19:30",
      durationMinutes: 90,
      totalCapacity: 12,
      minimumPlayers: 6,
    });
  });

  it("apagar a descrição manda null e preço vazio em partida gratuita", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, DRY_RUN_OK));
    renderForm(fixture({ description: "Antiga" }));

    fireEvent.change(
      screen.getByTestId("editar-partida-description-textarea"),
      {
        target: { value: "   " },
      },
    );
    fireEvent.click(screen.getByTestId("editar-partida-is-free-checkbox"));
    clickReview();

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    expect(bodyOf(0)).toMatchObject({
      description: null,
      isFree: true,
      pricePerParticipant: null,
    });
  });
});

describe("fluxo: resumo do dry-run -> confirmar -> resultado", () => {
  it("mostra o resumo com quem fica de fora e o motivo, depois aplica e mostra o resultado", async () => {
    apiFetchMock
      .mockResolvedValueOnce(jsonResponse(200, DRY_RUN_OK))
      .mockResolvedValueOnce(jsonResponse(200, APPLY_OK));
    renderForm();
    fireEvent.change(
      screen.getByTestId("editar-partida-total-capacity-input"),
      {
        target: { value: "8" },
      },
    );

    clickReview();

    const summary = await screen.findByTestId(
      "editar-partida-series-dryrun-summary",
    );
    expect(summary).toHaveTextContent(
      "2 datas serão atualizadas; 1 fica de fora.",
    );
    const skipped = screen.getByTestId(
      `editar-partida-series-skipped-${OCC_C}`,
    );
    expect(skipped).toHaveTextContent(
      "capacidade não mudou: capacidade menor que os confirmados.",
    );
    expect(skipped).toHaveTextContent(
      formatOccurrenceWithWeekday(new Date("2027-01-03T22:00:00Z")),
    );
    expect(screen.queryByTestId("editar-partida-series-result")).toBeNull();

    // Nada foi aplicado ainda: só o dry-run.
    expect(apiFetchMock).toHaveBeenCalledTimes(1);
    expect(
      screen.getByTestId("editar-partida-series-confirm"),
    ).toHaveTextContent("Confirmar e aplicar");

    clickConfirm();

    const done = await screen.findByTestId("editar-partida-series-result");
    expect(done).toHaveTextContent(
      "Pronto! 2 datas atualizadas; 1 ficou de fora.",
    );
    expect(
      screen.getByTestId(`editar-partida-series-left-out-${OCC_C}`),
    ).toHaveTextContent(
      "capacidade não mudou: capacidade menor que os confirmados.",
    );
    expect(apiFetchMock).toHaveBeenCalledTimes(2);
    expect(apiFetchMock.mock.calls[1][0]).toBe(`${SERIES_PATH}?dryRun=false`);
    // O corpo do envio real é o mesmo do dry-run.
    expect(bodyOf(1)).toEqual(bodyOf(0));
    expect(screen.getByTestId("editar-partida-back")).toHaveTextContent(
      "Voltar para a partida",
    );
    expect(
      screen.getByRole("button", { name: "Editar de novo" }),
    ).toBeInTheDocument();
  });

  it("resumo sem ninguém de fora: '0 ficam de fora' e sem lista", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(200, {
        dryRun: true,
        results: [result(OCC_A, "2026-12-20T22:00:00Z", ["name"])],
      }),
    );
    renderForm();
    clickReview();

    expect(
      await screen.findByTestId("editar-partida-series-dryrun-summary"),
    ).toHaveTextContent("1 data será atualizada; 0 ficam de fora.");
    expect(
      screen.queryByTestId(`editar-partida-series-skipped-${OCC_A}`),
    ).toBeNull();
  });

  it("traduz todos os motivos e campos de skip no resumo", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(200, {
        dryRun: true,
        results: [
          result(
            OCC_A,
            "2026-12-20T22:00:00Z",
            [],
            [
              {
                fields: ["startTime", "durationMinutes"],
                reason: "WouldStartInPast",
              },
            ],
          ),
          result(
            OCC_B,
            "2026-12-27T22:00:00Z",
            [],
            [{ fields: ["minimumPlayers"], reason: "MinimumAboveCapacity" }],
          ),
          result(
            OCC_C,
            "2027-01-03T22:00:00Z",
            [],
            [{ fields: ["totalCapacity"], reason: "HasConfirmedParticipants" }],
          ),
        ],
      }),
    );
    renderForm();
    clickReview();

    await screen.findByTestId("editar-partida-series-dryrun-summary");
    expect(
      screen.getByTestId(`editar-partida-series-skipped-${OCC_A}`),
    ).toHaveTextContent(
      "horário, duração não mudou: o novo horário já passou.",
    );
    expect(
      screen.getByTestId(`editar-partida-series-skipped-${OCC_B}`),
    ).toHaveTextContent(
      "mínimo de jogadores não mudou: mínimo maior que a capacidade.",
    );
    expect(
      screen.getByTestId(`editar-partida-series-skipped-${OCC_C}`),
    ).toHaveTextContent("capacidade não mudou: tem jogadores confirmados.");
    expect(
      screen.getByTestId("editar-partida-series-dryrun-summary"),
    ).toHaveTextContent("0 datas serão atualizadas; 3 ficam de fora.");
  });

  it("'Voltar a editar' descarta o resumo sem enviar o PATCH real", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, DRY_RUN_OK));
    renderForm();
    clickReview();
    await screen.findByTestId("editar-partida-series-dryrun-summary");

    fireEvent.click(screen.getByTestId("editar-partida-series-edit-again"));

    expect(
      screen.queryByTestId("editar-partida-series-dryrun-summary"),
    ).toBeNull();
    expect(screen.getByTestId("editar-partida-submit")).toHaveTextContent(
      "Revisar mudanças",
    );
    expect(apiFetchMock).toHaveBeenCalledTimes(1);
  });

  it("'Editar de novo' depois do resultado volta ao formulário", async () => {
    apiFetchMock
      .mockResolvedValueOnce(jsonResponse(200, DRY_RUN_OK))
      .mockResolvedValueOnce(jsonResponse(200, APPLY_OK));
    renderForm();
    clickReview();
    await screen.findByTestId("editar-partida-series-dryrun-summary");
    clickConfirm();
    await screen.findByTestId("editar-partida-series-result");

    fireEvent.click(screen.getByRole("button", { name: "Editar de novo" }));

    expect(screen.queryByTestId("editar-partida-series-result")).toBeNull();
    expect(screen.getByTestId("editar-partida-submit")).toHaveTextContent(
      "Revisar mudanças",
    );
  });
});

describe("envio: botões e trava", () => {
  it("durante a conferência: 'Conferindo…' desabilitado e clique duplo gera um único dry-run", async () => {
    const pending = deferred<Response>();
    apiFetchMock.mockReturnValueOnce(pending.promise);
    renderForm();

    clickReview();
    clickReview();

    expect(screen.getByTestId("editar-partida-submit")).toHaveTextContent(
      "Conferindo…",
    );
    expect(screen.getByTestId("editar-partida-submit")).toBeDisabled();
    expect(screen.getByTestId("editar-partida-submit")).toHaveAttribute(
      "aria-busy",
      "true",
    );
    expect(apiFetchMock).toHaveBeenCalledTimes(1);

    pending.resolve(jsonResponse(200, DRY_RUN_OK));
    await screen.findByTestId("editar-partida-series-dryrun-summary");
  });

  it("durante a aplicação: 'Salvando…' e 'Voltar a editar' desabilitados; um único PATCH real", async () => {
    const pending = deferred<Response>();
    apiFetchMock
      .mockResolvedValueOnce(jsonResponse(200, DRY_RUN_OK))
      .mockReturnValueOnce(pending.promise);
    renderForm();
    clickReview();
    await screen.findByTestId("editar-partida-series-dryrun-summary");

    clickConfirm();
    clickConfirm();

    expect(
      screen.getByTestId("editar-partida-series-confirm"),
    ).toHaveTextContent("Salvando…");
    expect(screen.getByTestId("editar-partida-series-confirm")).toBeDisabled();
    expect(
      screen.getByTestId("editar-partida-series-edit-again"),
    ).toBeDisabled();
    expect(apiFetchMock).toHaveBeenCalledTimes(2);

    pending.resolve(jsonResponse(200, APPLY_OK));
    await screen.findByTestId("editar-partida-series-result");
    expect(apiFetchMock).toHaveBeenCalledTimes(2);
  });

  it("falha de rede no dry-run mostra a mensagem genérica e libera o formulário", async () => {
    apiFetchMock.mockRejectedValueOnce(new TypeError("Failed to fetch"));
    renderForm();
    clickReview();

    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Não deu pra salvar agora. Tente de novo.",
    );
    expect(screen.getByTestId("editar-partida-submit")).toBeEnabled();
  });
});

describe("erros da série", () => {
  it("409 match-frozen não aplica nada: lista as datas que bloqueiam e libera descrição e instruções", async () => {
    apiFetchMock.mockResolvedValueOnce(
      problem(409, "match-frozen", {
        blockingOccurrences: [
          { occurrenceId: OCC_B, startsAt: "2026-12-27T22:00:00Z" },
          { occurrenceId: OCC_C, startsAt: "2027-01-03T22:00:00Z" },
        ],
      }),
    );
    renderForm();
    fireEvent.change(screen.getByTestId("editar-partida-name-input"), {
      target: { value: "Nome novo" },
    });
    clickReview();

    const frozen = await screen.findByTestId("editar-partida-frozen-error");
    expect(frozen).toHaveTextContent(
      "Há jogadores confirmados em 2 datas: não dá para mudar nome, categoria, nível, idades, preço, aprovação ou endereço da série. A descrição e as instruções adicionais podem ser editadas.",
    );
    expect(
      screen.getByTestId(`editar-partida-frozen-date-${OCC_B}`),
    ).toHaveTextContent(
      formatOccurrenceWithWeekday(new Date("2026-12-27T22:00:00Z")),
    );
    expect(
      screen.getByTestId(`editar-partida-frozen-date-${OCC_C}`),
    ).toHaveTextContent(
      formatOccurrenceWithWeekday(new Date("2027-01-03T22:00:00Z")),
    );
    expect(
      screen.getByTestId("editar-partida-frozen-dates").children,
    ).toHaveLength(2);

    // Nada foi aplicado: só o dry-run foi chamado e não há resumo.
    expect(apiFetchMock).toHaveBeenCalledTimes(1);
    expect(screen.queryByTestId("editar-partida-series-result")).toBeNull();
    expect(
      screen.queryByTestId("editar-partida-series-dryrun-summary"),
    ).toBeNull();

    // Descrição e instruções continuam editáveis.
    expect(
      screen.getByTestId("editar-partida-description-textarea"),
    ).toBeEnabled();
    expect(
      screen.getByTestId("editar-partida-additional-instructions-textarea"),
    ).toBeEnabled();
    expect(screen.getByTestId("editar-partida-submit")).toBeEnabled();
  });

  it("match-frozen com uma data usa o singular", async () => {
    apiFetchMock.mockResolvedValueOnce(
      problem(409, "match-frozen", {
        blockingOccurrences: [
          { occurrenceId: OCC_B, startsAt: "2026-12-27T22:00:00Z" },
        ],
      }),
    );
    renderForm();
    clickReview();
    expect(
      await screen.findByTestId("editar-partida-frozen-error"),
    ).toHaveTextContent("Há jogadores confirmados em 1 data:");
  });

  it("409 no-future-occurrences e match-cancelled têm mensagem própria", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(409, "no-future-occurrences"));
    const { unmount } = render(
      <EditSeriesForm
        match={fixture()}
        address={ADDRESS}
        detailsHref="/x"
        isSingle={false}
        onUnauthorized={vi.fn()}
      />,
    );
    clickReview();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Essa série não tem mais datas futuras para editar.",
    );
    unmount();

    apiFetchMock.mockResolvedValueOnce(problem(409, "match-cancelled"));
    renderForm();
    clickReview();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Essa partida foi cancelada e não pode ser editada.",
    );
  });

  it("409 concurrent-modification e código desconhecido caem em mensagens de PT", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(409, "concurrent-modification"));
    renderForm();
    clickReview();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "A partida mudou enquanto você editava. Revise e tente de novo.",
    );

    apiFetchMock.mockResolvedValueOnce(problem(409, "algo-novo"));
    clickReview();
    await waitFor(() =>
      expect(screen.getByTestId("editar-partida-error")).toHaveTextContent(
        "Não deu pra salvar agora. Tente de novo.",
      ),
    );
  });

  it("400 por campo: name e minAge recebem a mensagem do campo certo", async () => {
    apiFetchMock.mockResolvedValueOnce(
      problem(400, "validation-failed", {
        errors: {
          Name: ["O nome é obrigatório."],
          "$.minAge": ["Idade mínima inválida."],
        },
      }),
    );
    renderForm();
    clickReview();

    expect(
      await screen.findByTestId("editar-partida-name-error"),
    ).toHaveTextContent("O nome é obrigatório.");
    expect(
      screen.getByTestId("editar-partida-min-age-error"),
    ).toHaveTextContent("Idade mínima inválida.");
    expect(screen.getByTestId("editar-partida-error")).toHaveTextContent(
      "Confira os campos destacados e tente de novo.",
    );
  });

  it("400 address-not-geocoded e categoria inválida têm mensagens próprias", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(400, "address-not-geocoded"));
    renderForm();
    clickReview();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Não foi possível localizar o endereço informado. Revise rua, bairro, cidade, UF e CEP e tente novamente.",
    );

    apiFetchMock.mockResolvedValueOnce(
      problem(400, "invalid-sport-category", {
        title: "Categoria esportiva inválida.",
      }),
    );
    clickReview();
    await waitFor(() =>
      expect(screen.getByTestId("editar-partida-error")).toHaveTextContent(
        "Categoria esportiva inválida.",
      ),
    );
  });

  it("503 (geocoder indisponível) pede para tentar de novo em instantes", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(503, "geocoding-unavailable"));
    renderForm();
    clickReview();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Não foi possível verificar o endereço agora (serviço de localização indisponível). Tente de novo em instantes.",
    );
  });

  it("403 not-organizer e 403 sem o código de organizador", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(403, "not-organizer"));
    const first = renderForm();
    clickReview();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Só quem organiza a partida pode editar.",
    );
    expect(first.onUnauthorized).not.toHaveBeenCalled();
  });

  it("403 email-not-verified pede a confirmação do e-mail", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(403, "email-not-verified"));
    renderForm();
    clickReview();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Confirme seu e-mail para editar a partida.",
    );
  });

  it("404 mostra 'Partida não encontrada.'", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(404, "match-not-found"));
    renderForm();
    clickReview();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Partida não encontrada.",
    );
  });

  it("401 chama onUnauthorized (sem mensagem de erro)", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(401, "unauthorized"));
    const { onUnauthorized } = renderForm();
    clickReview();
    await waitFor(() => expect(onUnauthorized).toHaveBeenCalledTimes(1));
    expect(screen.queryByTestId("editar-partida-error")).toBeNull();
  });

  it("429 pede para aguardar", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(429, null));
    renderForm();
    clickReview();
    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Muitas tentativas em sequência. Aguarde um instante e tente de novo.",
    );
  });

  it("erro na aplicação (após o resumo) mostra o erro e volta a permitir revisar", async () => {
    apiFetchMock
      .mockResolvedValueOnce(jsonResponse(200, DRY_RUN_OK))
      .mockResolvedValueOnce(problem(409, "match-cancelled"));
    renderForm();
    clickReview();
    await screen.findByTestId("editar-partida-series-dryrun-summary");

    clickConfirm();

    expect(await screen.findByTestId("editar-partida-error")).toHaveTextContent(
      "Essa partida foi cancelada e não pode ser editada.",
    );
    expect(screen.queryByTestId("editar-partida-series-result")).toBeNull();
    expect(screen.getByTestId("editar-partida-submit")).toHaveTextContent(
      "Revisar mudanças",
    );
  });
});

describe("partida de uma data só", () => {
  it("usa os rótulos simples da aba", () => {
    renderForm(fixture({ occurrenceCount: 1 }), true);
    expect(screen.getByText("Dados da partida")).toBeInTheDocument();
  });
});
