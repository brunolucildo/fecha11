import { describe, expect, it, vi, beforeEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import { MatchDetailsCover } from "@/components/match-details-cover";

/**
 * Spec 0015, Fatia 5: capa dos detalhes — foto do Google só depois do
 * `place-image`, com atribuição; fallback enquanto carrega e em qualquer falha.
 */

const { apiFetchMock } = vi.hoisted(() => ({ apiFetchMock: vi.fn() }));

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetchMock(...args),
}));

const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const FALLBACK = "/brand/match-cover-fallback.svg";

function renderCover(source: string | undefined, url = FALLBACK) {
  render(
    <MatchDetailsCover
      matchId={MATCH_ID}
      coverImageUrl={url}
      coverImageSource={source}
    />,
  );
}

describe("MatchDetailsCover", () => {
  beforeEach(() => {
    apiFetchMock.mockReset();
  });

  it("não chama place-image quando a capa não é do Google", () => {
    renderCover("Upload", "https://cdn.example.com/m/x.jpg");

    expect(apiFetchMock).not.toHaveBeenCalled();
    expect(screen.getByTestId("match-details-cover")).toHaveAttribute(
      "src",
      "https://cdn.example.com/m/x.jpg",
    );
    expect(
      screen.queryByTestId("match-details-cover-attribution"),
    ).not.toBeInTheDocument();
  });

  it("mostra o fallback enquanto carrega e troca pela foto do Google com atribuição", async () => {
    let resolve!: (response: Response) => void;
    apiFetchMock.mockReturnValueOnce(
      new Promise<Response>((r) => {
        resolve = r;
      }),
    );
    renderCover("GooglePlace");

    expect(screen.getByTestId("match-details-cover")).toHaveAttribute(
      "src",
      expect.stringContaining("match-cover-fallback.svg"),
    );

    resolve(
      new Response(
        JSON.stringify({
          photoUri: "https://lh3.googleusercontent.com/p/abc",
          attributions: [{ displayName: "Maria Souza", uri: null }],
        }),
        { status: 200 },
      ),
    );

    await waitFor(() =>
      expect(screen.getByTestId("match-details-cover")).toHaveAttribute(
        "src",
        "https://lh3.googleusercontent.com/p/abc",
      ),
    );
    expect(
      screen.getByTestId("match-details-cover-attribution"),
    ).toHaveTextContent("Foto: Maria Souza · Google");
    expect(apiFetchMock.mock.calls[0][0]).toBe(
      `/api/v1/matches/${MATCH_ID}/place-image`,
    );
  });

  it.each([
    ["404", () => new Response(null, { status: 404 })],
    ["503", () => new Response(null, { status: 503 })],
    ["429", () => new Response(null, { status: 429 })],
  ])(
    "mantém o fallback, sem erro visível, quando place-image responde %s",
    async (_label, make) => {
      apiFetchMock.mockResolvedValueOnce(make());
      renderCover("GooglePlace");

      await waitFor(() => expect(apiFetchMock).toHaveBeenCalled());
      expect(screen.getByTestId("match-details-cover")).toHaveAttribute(
        "src",
        expect.stringContaining("match-cover-fallback.svg"),
      );
      expect(screen.queryByRole("alert")).not.toBeInTheDocument();
      expect(
        screen.queryByTestId("match-details-cover-attribution"),
      ).not.toBeInTheDocument();
    },
  );

  it("mantém o fallback quando a rede falha", async () => {
    apiFetchMock.mockRejectedValueOnce(new TypeError("fetch failed"));
    renderCover("GooglePlace");

    await waitFor(() => expect(apiFetchMock).toHaveBeenCalled());
    expect(screen.getByTestId("match-details-cover")).toHaveAttribute(
      "src",
      expect.stringContaining("match-cover-fallback.svg"),
    );
  });
});
