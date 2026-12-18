import { describe, expect, it, vi, beforeEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { CoverImagePicker } from "@/components/cover-image-picker";
import type { CoverState } from "@/lib/match-cover";

/**
 * Spec 0015, Fatia 5: seletor de capa — validação local, upload, erros com
 * retry, foto do local com atribuição + confirmação e remoção.
 */

const { apiFetchMock } = vi.hoisted(() => ({ apiFetchMock: vi.fn() }));

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetchMock(...args),
}));

const MATCH_ID = "0f1e2d3c-aaaa-4bbb-8ccc-123456789abc";
const FALLBACK: CoverState = {
  coverImageUrl: "/brand/match-cover-fallback.svg",
  coverImageSource: "None",
};
const UPLOADED: CoverState = {
  coverImageUrl: "https://cdn.example.com/matches/abc/x.jpg",
  coverImageSource: "Upload",
};

function json(status: number, body?: unknown, type?: string) {
  return new Response(
    body === undefined && type === undefined
      ? null
      : JSON.stringify(
          type
            ? {
                type: `https://fecha11.app/errors/${type}`,
                ...(body as object),
              }
            : body,
        ),
    { status, headers: { "Content-Type": "application/json" } },
  );
}

function file(name: string, type: string, bytes = 10) {
  return new File([new Uint8Array(bytes)], name, { type });
}

function renderPicker(cover: CoverState = FALLBACK) {
  const onChange = vi.fn();
  render(
    <CoverImagePicker
      matchId={MATCH_ID}
      cover={cover}
      onChange={onChange}
      testIdPrefix="capa"
    />,
  );
  return onChange;
}

function pick(f: File) {
  fireEvent.change(screen.getByTestId("capa-file-input"), {
    target: { files: [f] },
  });
}

describe("CoverImagePicker", () => {
  beforeEach(() => {
    apiFetchMock.mockReset();
  });

  it("recusa localmente tipo inválido e arquivo acima de 5 MB sem chamar a API", async () => {
    renderPicker();

    pick(file("a.gif", "image/gif"));
    expect(await screen.findByTestId("capa-error")).toHaveTextContent(
      "JPEG, PNG ou WebP",
    );

    pick(file("grande.jpg", "image/jpeg", 5 * 1024 * 1024 + 1));
    await waitFor(() =>
      expect(screen.getByTestId("capa-error")).toHaveTextContent("5 MB"),
    );
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("envia o arquivo em multipart e avisa a nova capa", async () => {
    apiFetchMock.mockResolvedValueOnce(json(200, UPLOADED));
    const onChange = renderPicker();

    pick(file("foto.jpg", "image/jpeg"));

    await waitFor(() => expect(onChange).toHaveBeenCalledWith(UPLOADED));
    const [path, options] = apiFetchMock.mock.calls[0] as [string, RequestInit];
    expect(path).toBe(`/api/v1/matches/${MATCH_ID}/image`);
    expect(options.method).toBe("POST");
    expect(options.body).toBeInstanceOf(FormData);
    expect((options.body as FormData).get("file")).toBeInstanceOf(File);
    expect(screen.queryByTestId("capa-error")).not.toBeInTheDocument();
  });

  it.each([
    [400, "unsupported-image-type", "JPEG, PNG ou WebP"],
    [400, "invalid-image", "não parece ser uma imagem válida"],
    [409, "match-ended", "já terminou"],
    [409, "cover-conflict", "alterada em outro lugar"],
    [503, "image-storage-unavailable", "Não foi possível salvar"],
  ])(
    "traduz %s %s para uma mensagem em português",
    async (status, code, text) => {
      apiFetchMock.mockResolvedValueOnce(json(status, {}, code));
      const onChange = renderPicker();

      pick(file("foto.jpg", "image/jpeg"));

      expect(await screen.findByTestId("capa-error")).toHaveTextContent(text);
      expect(onChange).not.toHaveBeenCalled();
    },
  );

  it("mapeia 413 e 429 sem corpo e permite tentar de novo com o mesmo arquivo", async () => {
    apiFetchMock
      .mockResolvedValueOnce(json(413))
      .mockResolvedValueOnce(json(429))
      .mockResolvedValueOnce(json(200, UPLOADED));
    const onChange = renderPicker();

    pick(file("foto.jpg", "image/jpeg"));
    expect(await screen.findByTestId("capa-error")).toHaveTextContent("5 MB");

    fireEvent.click(screen.getByTestId("capa-retry"));
    await waitFor(() =>
      expect(screen.getByTestId("capa-error")).toHaveTextContent(
        "Muitas tentativas",
      ),
    );

    fireEvent.click(screen.getByTestId("capa-retry"));
    await waitFor(() => expect(onChange).toHaveBeenCalledWith(UPLOADED));
    expect(apiFetchMock).toHaveBeenCalledTimes(3);
    expect(screen.queryByTestId("capa-error")).not.toBeInTheDocument();
  });

  it("mostra erro de rede sem perder a capa atual", async () => {
    apiFetchMock.mockRejectedValueOnce(new TypeError("fetch failed"));
    const onChange = renderPicker(UPLOADED);

    pick(file("foto.png", "image/png"));

    expect(await screen.findByTestId("capa-error")).toHaveTextContent(
      "falar com o servidor",
    );
    expect(onChange).not.toHaveBeenCalled();
    expect(screen.getByTestId("capa-preview")).toHaveAttribute(
      "src",
      UPLOADED.coverImageUrl,
    );
  });

  it("sugere a foto do local com atribuição e só grava ao confirmar", async () => {
    apiFetchMock
      .mockResolvedValueOnce(
        json(200, {
          photoUri: "https://lh3.googleusercontent.com/p/abc",
          attributions: [
            { displayName: "Maria Souza", uri: "https://maps.google.com/c/1" },
          ],
          selectionToken: "TOKEN-123",
        }),
      )
      .mockResolvedValueOnce(
        json(200, {
          coverImageUrl: "/brand/match-cover-fallback.svg",
          coverImageSource: "GooglePlace",
        }),
      );
    const onChange = renderPicker();

    fireEvent.click(screen.getByTestId("capa-place-button"));

    expect(await screen.findByTestId("capa-suggestion-photo")).toHaveAttribute(
      "src",
      "https://lh3.googleusercontent.com/p/abc",
    );
    const attribution = screen.getByTestId("capa-suggestion-attribution");
    expect(attribution).toHaveTextContent("Foto: Maria Souza · Google");
    expect(screen.getByRole("link", { name: "Maria Souza" })).toHaveAttribute(
      "href",
      "https://maps.google.com/c/1",
    );
    expect(onChange).not.toHaveBeenCalled(); // nada gravado antes de confirmar
    expect(apiFetchMock).toHaveBeenCalledTimes(1);

    fireEvent.click(screen.getByTestId("capa-suggestion-confirm"));

    await waitFor(() =>
      expect(onChange).toHaveBeenCalledWith({
        coverImageUrl: "/brand/match-cover-fallback.svg",
        coverImageSource: "GooglePlace",
      }),
    );
    const [path, options] = apiFetchMock.mock.calls[1] as [string, RequestInit];
    expect(path).toBe(`/api/v1/matches/${MATCH_ID}/image/place`);
    expect(options.method).toBe("PUT");
    expect(JSON.parse(options.body as string)).toEqual({
      selectionToken: "TOKEN-123",
    });
    expect(screen.queryByTestId("capa-suggestion")).not.toBeInTheDocument();
  });

  it("depois de confirmar a foto do local o botão some e não volta (uma vez por partida)", async () => {
    apiFetchMock
      .mockResolvedValueOnce(
        json(200, {
          photoUri: "https://lh3.googleusercontent.com/p/abc",
          attributions: [],
          selectionToken: "TOKEN-123",
        }),
      )
      .mockResolvedValueOnce(
        json(200, {
          coverImageUrl: "/brand/match-cover-fallback.svg",
          coverImageSource: "GooglePlace",
        }),
      );
    renderPicker();

    fireEvent.click(screen.getByTestId("capa-place-button"));
    fireEvent.click(await screen.findByTestId("capa-suggestion-confirm"));

    await waitFor(() =>
      expect(screen.queryByTestId("capa-place-button")).not.toBeInTheDocument(),
    );
    expect(screen.getByTestId("capa-place-used-note")).toHaveTextContent(
      "já foi usada nesta partida",
    );
    expect(screen.getByTestId("capa-upload-button")).toBeInTheDocument();
  });

  it("não mostra o botão da foto do local quando a partida já a usou", () => {
    render(
      <CoverImagePicker
        matchId={MATCH_ID}
        cover={UPLOADED}
        onChange={vi.fn()}
        testIdPrefix="capa"
        placeImageUsed
      />,
    );

    expect(screen.queryByTestId("capa-place-button")).not.toBeInTheDocument();
    expect(screen.getByTestId("capa-place-used-note")).toBeInTheDocument();
    expect(screen.getByTestId("capa-upload-button")).toBeInTheDocument();
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("se o back recusar por já ter sido usada, mostra o motivo e esconde o botão", async () => {
    apiFetchMock.mockResolvedValueOnce(
      json(
        409,
        { title: "Foto do local já usada nesta partida" },
        "place-image-already-used",
      ),
    );
    renderPicker();

    fireEvent.click(screen.getByTestId("capa-place-button"));

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "só pode ser usada uma vez por partida",
    );
    expect(screen.queryByTestId("capa-place-button")).not.toBeInTheDocument();
  });

  it("falha na busca do local não gasta o direito: o botão continua e dá para tentar de novo", async () => {
    apiFetchMock.mockResolvedValueOnce(
      json(503, { title: "Indisponível" }, "place-lookup-unavailable"),
    );
    renderPicker();

    fireEvent.click(screen.getByTestId("capa-place-button"));

    expect(await screen.findByRole("alert")).toBeInTheDocument();
    expect(screen.getByTestId("capa-place-button")).toBeEnabled();
    expect(
      screen.queryByTestId("capa-place-used-note"),
    ).not.toBeInTheDocument();
  });

  it("cancelar a sugestão não grava nada", async () => {
    apiFetchMock.mockResolvedValueOnce(
      json(200, {
        photoUri: "https://lh3.googleusercontent.com/p/abc",
        attributions: [],
        selectionToken: "T",
      }),
    );
    const onChange = renderPicker();

    fireEvent.click(screen.getByTestId("capa-place-button"));
    await screen.findByTestId("capa-suggestion");
    fireEvent.click(screen.getByTestId("capa-suggestion-cancel"));

    expect(screen.queryByTestId("capa-suggestion")).not.toBeInTheDocument();
    expect(onChange).not.toHaveBeenCalled();
    expect(apiFetchMock).toHaveBeenCalledTimes(1);
  });

  it.each([
    [404, "place-image-not-found", "Não encontramos uma foto"],
    [503, "place-lookup-unavailable", "buscar a foto do local"],
  ])(
    "erro %s %s na busca do local vira mensagem clara",
    async (status, code, text) => {
      apiFetchMock.mockResolvedValueOnce(json(status, {}, code));
      renderPicker();

      fireEvent.click(screen.getByTestId("capa-place-button"));

      expect(await screen.findByTestId("capa-error")).toHaveTextContent(text);
      expect(screen.queryByTestId("capa-suggestion")).not.toBeInTheDocument();
    },
  );

  it("remove a capa e volta ao fallback; sem capa o botão não aparece", async () => {
    apiFetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }));
    const onChange = renderPicker(UPLOADED);

    fireEvent.click(screen.getByTestId("capa-remove-button"));

    await waitFor(() => expect(onChange).toHaveBeenCalledWith(FALLBACK));
    const [path, options] = apiFetchMock.mock.calls[0] as [string, RequestInit];
    expect(path).toBe(`/api/v1/matches/${MATCH_ID}/image`);
    expect(options.method).toBe("DELETE");
  });

  it("não mostra 'Remover capa' quando já está no fallback", () => {
    renderPicker(FALLBACK);

    expect(screen.queryByTestId("capa-remove-button")).not.toBeInTheDocument();
  });

  it("explica que a foto do Google aparece nos detalhes", () => {
    renderPicker({
      coverImageUrl: "/brand/match-cover-fallback.svg",
      coverImageSource: "GooglePlace",
    });

    expect(screen.getByTestId("capa-google-note")).toHaveTextContent(
      "tela de detalhes",
    );
  });
});
