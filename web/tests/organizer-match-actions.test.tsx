import { describe, expect, it, vi, beforeEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import type { ComponentProps } from "react";
import { OrganizerMatchActions } from "@/components/organizer-match-actions";

/**
 * Tester, spec 0014 Fatia 3b (`.plans/0014-match-occurrence-independent-editing-plan.md`,
 * UI §7.4 e A10): barra de ações do organizador (cancelar data ou série com
 * confirmação e resumo por `dryRun`). Nível de componente; o fetch passa pelo
 * `apiFetch` mockado, que devolve as respostas da fila de cada teste.
 */

const { apiFetchMock } = vi.hoisted(() => ({ apiFetchMock: vi.fn() }));

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetchMock(...args),
}));

const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const OCC_1 = "aaaaaaaa-0000-0000-0000-000000000001";
const OCC_2 = "aaaaaaaa-0000-0000-0000-000000000002";
const BASE = `/api/v1/matches/${MATCH_ID}`;

function jsonResponse(status: number, body: unknown) {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function problem(status: number, code: string) {
  return jsonResponse(status, {
    type: `https://fecha11.app/errors/${code}`,
    title: code,
    status,
  });
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

type Props = Partial<ComponentProps<typeof OrganizerMatchActions>>;

function renderActions(props: Props = {}) {
  const handlers = {
    onCancelled: vi.fn(),
    onUnauthorized: vi.fn(),
    onStale: vi.fn(),
  };
  render(
    <OrganizerMatchActions
      matchId={MATCH_ID}
      occurrenceId={OCC_1}
      occurrenceCount={4}
      isPast={false}
      {...handlers}
      {...props}
    />,
  );
  return handlers;
}

function openCancel() {
  fireEvent.click(screen.getByTestId("organizer-cancel-button"));
}

function callsTo(path: string) {
  return apiFetchMock.mock.calls.filter(([url]) => url === path) as unknown[][];
}

beforeEach(() => {
  apiFetchMock.mockReset();
});

describe("barra de ações do organizador", () => {
  it("mostra 'Editar' e 'Cancelar' com link para a tela de edição da data", () => {
    renderActions();

    expect(screen.getByTestId("organizer-actions")).toBeInTheDocument();
    const edit = screen.getByTestId("organizer-edit-link");
    expect(edit).toHaveTextContent("Editar");
    expect(edit).toHaveAttribute(
      "href",
      `/matches/${MATCH_ID}/editar?occurrenceId=${OCC_1}`,
    );
    expect(screen.getByTestId("organizer-cancel-button")).toBeInTheDocument();
  });

  it("partida de uma data só: 'Cancelar partida' sem escolha e usa a rota de ocorrência", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(200, { matchStatus: "Cancelled" }),
    );
    const handlers = renderActions({ occurrenceCount: 1 });

    openCancel();

    expect(screen.queryByTestId("organizer-cancel-scope-series")).toBeNull();
    expect(
      screen.queryByTestId("organizer-cancel-scope-occurrence"),
    ).toBeNull();
    expect(screen.getByText("Cancelar esta partida?")).toBeInTheDocument();
    const confirm = screen.getByTestId("organizer-cancel-confirm");
    expect(confirm).toHaveTextContent("Cancelar partida");

    fireEvent.click(confirm);

    await waitFor(() =>
      expect(handlers.onCancelled).toHaveBeenCalledWith("Cancelled"),
    );
    expect(apiFetchMock).toHaveBeenCalledTimes(1);
    expect(apiFetchMock.mock.calls[0]).toEqual([
      `${BASE}/occurrences/${OCC_1}/cancel`,
      { method: "POST" },
    ]);
    expect(
      apiFetchMock.mock.calls.some(([url]) => String(url).includes("/series")),
    ).toBe(false);
  });

  it("partida com várias datas: escolha 'Só esta data' (padrão) ou 'Toda a série'", () => {
    renderActions();

    openCancel();

    expect(
      screen.getByTestId("organizer-cancel-scope-occurrence"),
    ).toBeChecked();
    expect(
      screen.getByTestId("organizer-cancel-scope-series"),
    ).not.toBeChecked();
    expect(
      screen.getByText("As outras datas da série continuam valendo."),
    ).toBeInTheDocument();
    expect(screen.getByTestId("organizer-cancel-confirm")).toHaveTextContent(
      "Cancelar esta data",
    );
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("'Só esta data' cancela só a ocorrência atual (rota de ocorrência) e devolve matchStatus", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(200, { matchStatus: "Active" }),
    );
    const handlers = renderActions();

    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-confirm"));

    await waitFor(() =>
      expect(handlers.onCancelled).toHaveBeenCalledWith("Active"),
    );
    expect(apiFetchMock.mock.calls[0]).toEqual([
      `${BASE}/occurrences/${OCC_1}/cancel`,
      { method: "POST" },
    ]);
  });

  it("'Toda a série' consulta o dry-run e mostra o resumo antes de confirmar", async () => {
    apiFetchMock
      .mockResolvedValueOnce(jsonResponse(200, { cancelled: [{}, {}, {}] }))
      .mockResolvedValueOnce(jsonResponse(200, { matchStatus: "Cancelled" }));
    const handlers = renderActions();

    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-scope-series"));

    expect(callsTo(`${BASE}/series/cancel?dryRun=true`)).toHaveLength(1);
    expect(apiFetchMock.mock.calls[0]).toEqual([
      `${BASE}/series/cancel?dryRun=true`,
      { method: "POST" },
    ]);

    const summary = await screen.findByTestId("organizer-cancel-summary");
    expect(summary).toHaveTextContent(
      "3 datas futuras serão canceladas; datas já realizadas não mudam.",
    );
    expect(screen.getByTestId("organizer-cancel-confirm")).toHaveTextContent(
      "Cancelar a série",
    );
    expect(screen.getByTestId("organizer-cancel-confirm")).toBeEnabled();

    fireEvent.click(screen.getByTestId("organizer-cancel-confirm"));

    await waitFor(() =>
      expect(handlers.onCancelled).toHaveBeenCalledWith("Cancelled"),
    );
    expect(apiFetchMock.mock.calls[1]).toEqual([
      `${BASE}/series/cancel?dryRun=false`,
      { method: "POST" },
    ]);
    expect(apiFetchMock).toHaveBeenCalledTimes(2);
  });

  it("resumo do dry-run no singular e com zero datas (botão desabilitado)", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, { cancelled: [{}] }));
    const { unmount } = render(
      <OrganizerMatchActions
        matchId={MATCH_ID}
        occurrenceId={OCC_1}
        occurrenceCount={4}
        isPast={false}
        onCancelled={vi.fn()}
        onUnauthorized={vi.fn()}
        onStale={vi.fn()}
      />,
    );
    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-scope-series"));
    expect(
      await screen.findByTestId("organizer-cancel-summary"),
    ).toHaveTextContent(
      "1 data futura será cancelada; datas já realizadas não mudam.",
    );
    unmount();

    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, { cancelled: [] }));
    renderActions();
    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-scope-series"));
    expect(
      await screen.findByTestId("organizer-cancel-summary"),
    ).toHaveTextContent(
      "Nenhuma data futura para cancelar; datas já realizadas não mudam.",
    );
    expect(screen.getByTestId("organizer-cancel-confirm")).toBeDisabled();
  });

  it("botão 'Cancelar a série' fica desabilitado enquanto o resumo carrega", async () => {
    // Hipótese para o flake (não reproduzida isoladamente): o `Response` real
    // tem corpo em stream, cuja leitura é assíncrona fora de microtasks, e o
    // `findByTestId` tem timeout padrão de 1s; sob carga da suíte completa
    // (38 ambientes jsdom em paralelo) isso podia estourar. Aqui a resposta é
    // um objeto com `ok`/`status`/`json()` resolvido em microtasks, e a espera
    // usa `waitFor` explícito.
    const pending = deferred<Response>();
    apiFetchMock.mockReturnValueOnce(pending.promise);
    renderActions();

    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-scope-series"));

    expect(screen.getByTestId("organizer-cancel-summary")).toHaveTextContent(
      "Contando as datas…",
    );
    expect(screen.getByTestId("organizer-cancel-confirm")).toBeDisabled();

    pending.resolve({
      ok: true,
      status: 200,
      json: async () => ({ cancelled: [{}, {}] }),
    } as unknown as Response);
    await waitFor(() =>
      expect(screen.getByTestId("organizer-cancel-summary")).toHaveTextContent(
        "2 datas futuras serão canceladas",
      ),
    );
    expect(screen.getByTestId("organizer-cancel-confirm")).toBeEnabled();
  });

  it("data já iniciada: abre direto em 'Toda a série' e não oferece 'Só esta data'", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, { cancelled: [{}] }));
    renderActions({ isPast: true });

    expect(screen.queryByTestId("organizer-cancel-button")).toBeInTheDocument();
    openCancel();

    expect(
      screen.queryByTestId("organizer-cancel-scope-occurrence"),
    ).toBeNull();
    expect(screen.getByTestId("organizer-cancel-scope-series")).toBeChecked();
    expect(apiFetchMock).toHaveBeenCalledWith(
      `${BASE}/series/cancel?dryRun=true`,
      { method: "POST" },
    );
    expect(
      await screen.findByTestId("organizer-cancel-summary"),
    ).toHaveTextContent("1 data futura será cancelada");
  });

  it("data já iniciada em partida de uma data só: não há botão de cancelar", () => {
    renderActions({ occurrenceCount: 1, isPast: true });

    expect(screen.getByTestId("organizer-edit-link")).toBeInTheDocument();
    expect(screen.queryByTestId("organizer-cancel-button")).toBeNull();
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("voltar fecha o fluxo sem chamar a API e devolve o foco ao botão 'Cancelar'", async () => {
    apiFetchMock.mockResolvedValueOnce(jsonResponse(200, { cancelled: [{}] }));
    renderActions();

    openCancel();
    expect(
      screen.getByRole("group", { name: "O que você quer cancelar?" }),
    ).toHaveFocus();

    fireEvent.click(screen.getByTestId("organizer-cancel-back"));

    expect(screen.queryByTestId("organizer-cancel-confirm")).toBeNull();
    expect(screen.getByTestId("organizer-cancel-button")).toHaveFocus();
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("trocar para 'Só esta data' limpa o resumo e confirma pela rota de ocorrência", async () => {
    apiFetchMock
      .mockResolvedValueOnce(jsonResponse(200, { cancelled: [{}, {}] }))
      .mockResolvedValueOnce(jsonResponse(200, { matchStatus: "Active" }));
    const handlers = renderActions();

    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-scope-series"));
    await screen.findByTestId("organizer-cancel-summary");

    fireEvent.click(screen.getByTestId("organizer-cancel-scope-occurrence"));
    expect(screen.queryByTestId("organizer-cancel-summary")).toBeNull();
    expect(screen.getByTestId("organizer-cancel-confirm")).toBeEnabled();

    fireEvent.click(screen.getByTestId("organizer-cancel-confirm"));

    await waitFor(() =>
      expect(handlers.onCancelled).toHaveBeenCalledWith("Active"),
    );
    expect(apiFetchMock.mock.calls[1]).toEqual([
      `${BASE}/occurrences/${OCC_1}/cancel`,
      { method: "POST" },
    ]);
  });

  it("confirmação não é enviada a outra ocorrência: a rota leva o occurrenceId da tela", async () => {
    apiFetchMock.mockResolvedValueOnce(
      jsonResponse(200, { matchStatus: "Active" }),
    );
    renderActions({ occurrenceId: OCC_2 });

    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-confirm"));

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalledTimes(1));
    expect(apiFetchMock.mock.calls[0][0]).toBe(
      `${BASE}/occurrences/${OCC_2}/cancel`,
    );
  });
});

describe("erros do cancelamento", () => {
  async function failWith(response: Response) {
    apiFetchMock.mockResolvedValueOnce(response);
    const handlers = renderActions();
    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-confirm"));
    return handlers;
  }

  it("401 chama onUnauthorized (login com a data preservada)", async () => {
    const handlers = await failWith(problem(401, "unauthorized"));
    await waitFor(() =>
      expect(handlers.onUnauthorized).toHaveBeenCalledTimes(1),
    );
    expect(handlers.onStale).not.toHaveBeenCalled();
  });

  it("403 not-organizer: mensagem de quem não organiza", async () => {
    const handlers = await failWith(problem(403, "not-organizer"));
    expect(
      await screen.findByTestId("organizer-cancel-error"),
    ).toHaveTextContent("Só quem organiza a partida pode cancelar.");
    expect(handlers.onStale).not.toHaveBeenCalled();
  });

  it("403 email-not-verified: pede confirmação de e-mail", async () => {
    await failWith(problem(403, "email-not-verified"));
    expect(
      await screen.findByTestId("organizer-cancel-error"),
    ).toHaveTextContent("Confirme seu e-mail para gerenciar a partida.");
  });

  it("404 mostra mensagem e pede atualização da tela", async () => {
    const handlers = await failWith(problem(404, "match-not-found"));
    expect(
      await screen.findByTestId("organizer-cancel-error"),
    ).toHaveTextContent("Partida não encontrada. Atualizamos a tela.");
    expect(handlers.onStale).toHaveBeenCalledTimes(1);
  });

  it("409 mostra mensagem de partida que mudou e pede atualização da tela", async () => {
    const handlers = await failWith(problem(409, "occurrence-cancelled"));
    expect(
      await screen.findByTestId("organizer-cancel-error"),
    ).toHaveTextContent(
      "Essa partida mudou enquanto você decidia. Atualizamos a tela; confira e tente de novo.",
    );
    expect(handlers.onStale).toHaveBeenCalledTimes(1);
  });

  it("erro genérico (500) e falha de rede usam a mensagem padrão", async () => {
    await failWith(problem(500, "internal"));
    expect(
      await screen.findByTestId("organizer-cancel-error"),
    ).toHaveTextContent("Não deu pra cancelar agora. Tente de novo.");
  });

  it("falha de rede (fetch rejeitado) usa a mensagem padrão", async () => {
    apiFetchMock.mockRejectedValueOnce(new TypeError("Failed to fetch"));
    renderActions();
    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-confirm"));
    expect(
      await screen.findByTestId("organizer-cancel-error"),
    ).toHaveTextContent("Não deu pra cancelar agora. Tente de novo.");
    expect(screen.getByTestId("organizer-cancel-confirm")).toBeEnabled();
  });

  it("erro no dry-run exibe alerta e não libera a confirmação", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(500, "internal"));
    renderActions();
    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-scope-series"));

    // Dev corrigiu: HTTP de erro no dry-run (que não seja 403/404/409) usa a
    // mensagem de "calcular as datas", igual à falha de rede.
    const alert = await screen.findByTestId("organizer-cancel-error");
    expect(alert).toHaveAttribute("role", "alert");
    expect(alert).toHaveTextContent(
      "Não deu pra calcular quantas datas serão canceladas. Tente de novo.",
    );
    expect(screen.getByTestId("organizer-cancel-confirm")).toBeDisabled();
  });

  it("dry-run 403 not-organizer mostra a mensagem de cancelamento e não pede atualização", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(403, "not-organizer"));
    const handlers = renderActions();
    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-scope-series"));

    expect(
      await screen.findByTestId("organizer-cancel-error"),
    ).toHaveTextContent("Só quem organiza a partida pode cancelar.");
    expect(handlers.onStale).not.toHaveBeenCalled();
    expect(screen.getByTestId("organizer-cancel-confirm")).toBeDisabled();
  });

  it("dry-run 409 mostra a mensagem de partida que mudou e pede atualização", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(409, "occurrence-cancelled"));
    const handlers = renderActions();
    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-scope-series"));

    await waitFor(() => expect(handlers.onStale).toHaveBeenCalledTimes(1));
    expect(screen.getByTestId("organizer-cancel-error")).toHaveTextContent(
      "Essa partida mudou enquanto você decidia. Atualizamos a tela; confira e tente de novo.",
    );
    expect(screen.getByTestId("organizer-cancel-confirm")).toBeDisabled();
  });

  it("dry-run com HTTP 500 mostra 'Não deu pra calcular quantas datas...' (não a de cancelar)", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(500, "internal"));
    const handlers = renderActions();
    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-scope-series"));

    const alert = await screen.findByTestId("organizer-cancel-error");
    expect(alert).toHaveTextContent(
      "Não deu pra calcular quantas datas serão canceladas. Tente de novo.",
    );
    expect(alert).not.toHaveTextContent("Não deu pra cancelar agora");
    expect(handlers.onStale).not.toHaveBeenCalled();
  });

  it("dry-run com falha de rede mostra 'Não deu pra calcular quantas datas...'", async () => {
    apiFetchMock.mockRejectedValueOnce(new TypeError("Failed to fetch"));
    renderActions();
    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-scope-series"));

    expect(
      await screen.findByTestId("organizer-cancel-error"),
    ).toHaveTextContent(
      "Não deu pra calcular quantas datas serão canceladas. Tente de novo.",
    );
    expect(screen.getByTestId("organizer-cancel-confirm")).toBeDisabled();
  });

  it("erro no dry-run 404 pede atualização da tela", async () => {
    apiFetchMock.mockResolvedValueOnce(problem(404, "match-not-found"));
    const handlers = renderActions();
    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-scope-series"));

    await waitFor(() => expect(handlers.onStale).toHaveBeenCalledTimes(1));
    expect(screen.getByTestId("organizer-cancel-error")).toHaveTextContent(
      "Partida não encontrada. Atualizamos a tela.",
    );
  });
});

describe("envio, clique duplo e foco", () => {
  it("durante o envio: botões e escolhas desabilitados, rótulo 'Cancelando…' e um único POST", async () => {
    const pending = deferred<Response>();
    apiFetchMock.mockReturnValueOnce(pending.promise);
    renderActions();

    openCancel();
    const confirm = screen.getByTestId("organizer-cancel-confirm");
    fireEvent.click(confirm);
    fireEvent.click(confirm);

    expect(screen.getByTestId("organizer-cancel-confirm")).toHaveTextContent(
      "Cancelando…",
    );
    expect(screen.getByTestId("organizer-cancel-confirm")).toBeDisabled();
    expect(screen.getByTestId("organizer-cancel-confirm")).toHaveAttribute(
      "aria-busy",
      "true",
    );
    expect(screen.getByTestId("organizer-cancel-back")).toBeDisabled();
    expect(
      screen.getByTestId("organizer-cancel-scope-occurrence"),
    ).toBeDisabled();
    expect(screen.getByTestId("organizer-cancel-scope-series")).toBeDisabled();

    pending.resolve(jsonResponse(200, { matchStatus: "Active" }));
    await waitFor(() =>
      expect(screen.queryByTestId("organizer-cancel-confirm")).toBeNull(),
    );
    expect(apiFetchMock).toHaveBeenCalledTimes(1);
  });

  it("após falha o botão volta a ficar habilitado e a confirmação pode ser refeita", async () => {
    apiFetchMock
      .mockResolvedValueOnce(problem(500, "internal"))
      .mockResolvedValueOnce(jsonResponse(200, { matchStatus: "Active" }));
    const handlers = renderActions();

    openCancel();
    fireEvent.click(screen.getByTestId("organizer-cancel-confirm"));
    await screen.findByTestId("organizer-cancel-error");
    expect(screen.getByTestId("organizer-cancel-confirm")).toBeEnabled();

    fireEvent.click(screen.getByTestId("organizer-cancel-confirm"));
    await waitFor(() =>
      expect(handlers.onCancelled).toHaveBeenCalledWith("Active"),
    );
    expect(apiFetchMock).toHaveBeenCalledTimes(2);
  });

  it("ao abrir o fluxo o painel recebe o foco (aria-labelledby no título)", () => {
    renderActions();
    openCancel();

    const group = screen.getByRole("group", {
      name: "O que você quer cancelar?",
    });
    expect(group).toHaveFocus();
  });

  it("o título muda conforme o escopo: com várias datas pergunta o que cancelar", () => {
    renderActions();
    openCancel();
    expect(
      screen.getByRole("group", { name: "O que você quer cancelar?" }),
    ).toBeInTheDocument();
  });
});
