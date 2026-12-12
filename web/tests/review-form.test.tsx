import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { ReviewForm } from "@/components/review-form";

const apiFetch = vi.fn();
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetch(...args),
}));

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

const future = new Date(Date.now() + 5 * 86400000).toISOString();
const mine = {
  rating: 4,
  comment: "boa",
  createdAt: "2026-01-01T00:00:00Z",
  canEditUntil: future,
  canEdit: true,
};

describe("ReviewForm (spec 0021)", () => {
  beforeEach(() => apiFetch.mockReset());

  it("não mostra nada quando o usuário não pode avaliar", async () => {
    apiFetch.mockResolvedValueOnce(
      json(200, {
        canReview: false,
        reason: "review-not-participant",
        review: null,
      }),
    );
    const { container } = render(
      <ReviewForm matchId="m" occurrenceId="o" onUnauthorized={vi.fn()} />,
    );
    await waitFor(() => expect(apiFetch).toHaveBeenCalled());
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(
      container.querySelector("[data-testid='review-section']"),
    ).toBeNull();
  });

  it("envia a nota com o comentário e passa para o resumo editável", async () => {
    apiFetch
      .mockResolvedValueOnce(
        json(200, { canReview: true, reason: null, review: null }),
      )
      .mockResolvedValueOnce(
        json(201, {
          rating: 5,
          comment: "show",
          createdAt: "2026-01-01T00:00:00Z",
          canEditUntil: future,
        }),
      );
    render(
      <ReviewForm matchId="m" occurrenceId="o" onUnauthorized={vi.fn()} />,
    );

    const submit = await screen.findByTestId("review-submit");
    expect((submit as HTMLButtonElement).disabled).toBe(true);
    fireEvent.click(screen.getByTestId("review-star-5"));
    fireEvent.change(screen.getByTestId("review-comment"), {
      target: { value: "show" },
    });
    expect(screen.getByTestId("review-counter").textContent).toBe("4/500");
    fireEvent.click(submit);

    expect((await screen.findByTestId("review-feedback")).textContent).toBe(
      "Avaliação enviada. Obrigado!",
    );
    expect(screen.getByTestId("review-summary").textContent).toContain(
      "5 de 5",
    );
    expect(screen.getByTestId("review-edit")).toBeTruthy();
    expect(screen.getByTestId("review-section").textContent).not.toContain(
      "anônim",
    );
  });

  it("as estrelas navegam pelo teclado com as setas", async () => {
    apiFetch.mockResolvedValueOnce(
      json(200, { canReview: true, reason: null, review: null }),
    );
    render(
      <ReviewForm matchId="m" occurrenceId="o" onUnauthorized={vi.fn()} />,
    );
    const first = await screen.findByTestId("review-star-1");
    expect(screen.getByRole("radiogroup")).toBeTruthy();
    first.focus();
    fireEvent.keyDown(first, { key: "ArrowRight" });
    fireEvent.keyDown(first, { key: "ArrowRight" });
    expect(
      screen.getByTestId("review-star-1").getAttribute("aria-checked"),
    ).toBe("false");
    expect(
      screen.getByTestId("review-star-2").getAttribute("aria-checked"),
    ).toBe("true");
    fireEvent.keyDown(first, { key: "ArrowRight" });
    expect(
      screen.getByTestId("review-star-3").getAttribute("aria-checked"),
    ).toBe("true");
    fireEvent.keyDown(first, { key: "ArrowLeft" });
    expect(
      screen.getByTestId("review-star-2").getAttribute("aria-checked"),
    ).toBe("true");
  });

  it("mostra a mensagem de erro do servidor e mantém o formulário", async () => {
    apiFetch
      .mockResolvedValueOnce(
        json(200, { canReview: true, reason: null, review: null }),
      )
      .mockResolvedValueOnce(
        json(409, {
          type: "https://fecha11.app/errors/review-occurrence-cancelled",
        }),
      );
    render(
      <ReviewForm matchId="m" occurrenceId="o" onUnauthorized={vi.fn()} />,
    );
    fireEvent.click(await screen.findByTestId("review-star-3"));
    fireEvent.click(screen.getByTestId("review-submit"));
    expect((await screen.findByRole("alert")).textContent).toBe(
      "Esta data foi cancelada e não pode ser avaliada.",
    );
    expect(screen.getByTestId("review-submit")).toBeTruthy();
  });

  it("dentro da janela permite editar; fora dela fica só leitura", async () => {
    apiFetch.mockResolvedValueOnce(
      json(200, { canReview: true, reason: null, review: mine }),
    );
    const first = render(
      <ReviewForm matchId="m" occurrenceId="o" onUnauthorized={vi.fn()} />,
    );
    fireEvent.click(await screen.findByTestId("review-edit"));
    expect(
      (screen.getByTestId("review-comment") as HTMLTextAreaElement).value,
    ).toBe("boa");
    expect(
      screen.getByTestId("review-star-4").getAttribute("aria-checked"),
    ).toBe("true");
    first.unmount();

    apiFetch.mockResolvedValueOnce(
      json(200, {
        canReview: false,
        reason: "review-edit-window-closed",
        review: { ...mine, canEdit: false },
      }),
    );
    render(
      <ReviewForm matchId="m" occurrenceId="o" onUnauthorized={vi.fn()} />,
    );
    expect(await screen.findByTestId("review-closed")).toBeTruthy();
    expect(screen.queryByTestId("review-edit")).toBeNull();
    expect(screen.queryByTestId("review-submit")).toBeNull();
  });

  it("401 na consulta chama o redirecionamento de login", async () => {
    apiFetch.mockResolvedValueOnce(new Response(null, { status: 401 }));
    const onUnauthorized = vi.fn();
    render(
      <ReviewForm
        matchId="m"
        occurrenceId="o"
        onUnauthorized={onUnauthorized}
      />,
    );
    await waitFor(() => expect(onUnauthorized).toHaveBeenCalledTimes(1));
  });
});
