import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { ProfilePhotoSection } from "@/components/profile-photo-section";

/** Spec 0034, R9: seção "Foto de perfil" de /perfil. */

const { apiFetchMock } = vi.hoisted(() => ({ apiFetchMock: vi.fn() }));
vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetchMock(...args),
}));

const PHOTO = "https://cdn.example.com/avatars/abc123.jpg";
const NEW_PHOTO = "https://cdn.example.com/avatars/def456.jpg";

function json(status: number, body?: unknown, code?: string) {
  return new Response(
    body === undefined && code === undefined
      ? null
      : JSON.stringify(
          code
            ? {
                type: `https://fecha11.app/errors/${code}`,
                ...(body as object),
              }
            : body,
        ),
    { status, headers: { "Content-Type": "application/json" } },
  );
}

function file(type: string, bytes = 10) {
  return new File([new Uint8Array(bytes)], "foto.jpg", { type });
}

function setup(photoUrl: string | null = null) {
  const onChange = vi.fn();
  render(
    <ProfilePhotoSection
      name="Maria Souza"
      photoUrl={photoUrl}
      onChange={onChange}
    />,
  );
  return onChange;
}

function pick(f: File) {
  fireEvent.change(screen.getByTestId("perfil-foto-input"), {
    target: { files: [f] },
  });
}

describe("ProfilePhotoSection", () => {
  beforeEach(() => apiFetchMock.mockReset());

  it("mostra o aviso de exposição, iniciais e 'Adicionar foto' antes do primeiro envio", () => {
    setup();
    expect(screen.getByTestId("perfil-foto-aviso")).toHaveTextContent(
      "Sua foto aparece para quem vê a escalação das partidas e para organizadores. Você pode removê-la quando quiser.",
    );
    expect(screen.getByTestId("perfil-foto-avatar")).toHaveTextContent("MS");
    expect(screen.getByTestId("perfil-foto-trocar")).toHaveTextContent(
      "Adicionar foto",
    );
    expect(screen.queryByTestId("perfil-foto-remover")).not.toBeInTheDocument();
  });

  it("input aceita só JPEG/PNG/WebP, tem nome acessível e o botão o aciona", () => {
    setup();
    const input = screen.getByTestId("perfil-foto-input");
    expect(input).toHaveAttribute("accept", "image/jpeg,image/png,image/webp");
    expect(input).toHaveAttribute("aria-label", "Escolher foto de perfil");
    const click = vi.spyOn(input as HTMLInputElement, "click");
    fireEvent.click(screen.getByTestId("perfil-foto-trocar"));
    expect(click).toHaveBeenCalled();
  });

  it("com foto mostra a imagem, 'Trocar foto' e 'Remover foto'", () => {
    setup(PHOTO);
    expect(screen.getByTestId("perfil-foto-avatar")).toHaveAttribute(
      "src",
      PHOTO,
    );
    expect(screen.getByTestId("perfil-foto-trocar")).toHaveTextContent(
      "Trocar foto",
    );
    expect(screen.getByTestId("perfil-foto-remover")).toBeInTheDocument();
  });

  it.each([
    ["tipo inválido", file("image/gif")],
    ["acima de 5 MB", file("image/jpeg", 5 * 1024 * 1024 + 1)],
    ["vazio", file("image/jpeg", 0)],
  ])("arquivo %s: erro local sem chamar a API", (_n, f) => {
    setup();
    pick(f);
    expect(screen.getByTestId("perfil-foto-error")).toHaveTextContent(
      "Use uma foto JPEG, PNG ou WebP, até 5 MB.",
    );
    expect(screen.getByRole("alert")).toBeInTheDocument();
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("envia, mostra 'Enviando…' com o botão desabilitado e confirma o sucesso", async () => {
    let resolve!: (r: Response) => void;
    apiFetchMock.mockReturnValueOnce(
      new Promise<Response>((r) => {
        resolve = r;
      }),
    );
    const onChange = setup(PHOTO);
    pick(file("image/jpeg"));

    expect(screen.getByTestId("perfil-foto-trocar")).toHaveTextContent(
      "Enviando…",
    );
    expect(screen.getByTestId("perfil-foto-trocar")).toBeDisabled();
    expect(screen.getByTestId("perfil-foto-remover")).toBeDisabled();
    expect(screen.getByTestId("perfil-foto-avatar")).toHaveAttribute(
      "src",
      PHOTO,
    );
    expect(onChange).not.toHaveBeenCalled();

    resolve(json(200, { photoUrl: NEW_PHOTO }));
    await waitFor(() =>
      expect(screen.getByTestId("perfil-foto-status")).toHaveTextContent(
        "Foto atualizada.",
      ),
    );
    expect(onChange).toHaveBeenCalledWith(NEW_PHOTO);
    const [path, init] = apiFetchMock.mock.calls[0];
    expect(path).toBe("/api/v1/me/profile/photo");
    expect(init.method).toBe("PUT");
    expect(init.body).toBeInstanceOf(FormData);
    expect(screen.getByTestId("perfil-foto-status")).toHaveAttribute(
      "role",
      "status",
    );
  });

  it.each([
    [
      "400 unsupported-image-type",
      json(400, {}, "unsupported-image-type"),
      "Use uma foto JPEG, PNG ou WebP, até 5 MB.",
    ],
    [
      "400 invalid-image",
      json(400, {}, "invalid-image"),
      "Use uma foto JPEG, PNG ou WebP, até 5 MB.",
    ],
    [
      "413",
      json(413, {}, "image-too-large"),
      "Use uma foto JPEG, PNG ou WebP, até 5 MB.",
    ],
    [
      "429",
      json(429, {}),
      "Muitas tentativas. Aguarde um instante e tente de novo.",
    ],
    [
      "503",
      json(503, {}, "image-storage-unavailable"),
      "Não foi possível salvar agora. Tente de novo.",
    ],
    [
      "409",
      json(409, {}, "photo-conflict"),
      "Outra alteração aconteceu ao mesmo tempo. Tente de novo.",
    ],
  ])(
    "erro %s mostra a mensagem e mantém a foto",
    async (_n, response, text) => {
      apiFetchMock.mockResolvedValueOnce(response);
      const onChange = setup(PHOTO);
      pick(file("image/jpeg"));
      await waitFor(() =>
        expect(screen.getByTestId("perfil-foto-error")).toHaveTextContent(text),
      );
      expect(onChange).not.toHaveBeenCalled();
      expect(screen.getByTestId("perfil-foto-trocar")).not.toBeDisabled();
      expect(screen.getByTestId("perfil-foto-avatar")).toHaveAttribute(
        "src",
        PHOTO,
      );
    },
  );

  it("falha de rede mostra erro e não troca a foto", async () => {
    apiFetchMock.mockRejectedValueOnce(new TypeError("down"));
    const onChange = setup();
    pick(file("image/png"));
    await waitFor(() =>
      expect(screen.getByTestId("perfil-foto-error")).toHaveTextContent(
        "Não foi possível falar com o servidor",
      ),
    );
    expect(onChange).not.toHaveBeenCalled();
  });

  it("remove a foto e avisa", async () => {
    apiFetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }));
    const onChange = setup(PHOTO);
    fireEvent.click(screen.getByTestId("perfil-foto-remover"));
    await waitFor(() =>
      expect(screen.getByTestId("perfil-foto-status")).toHaveTextContent(
        "Foto removida.",
      ),
    );
    expect(onChange).toHaveBeenCalledWith(null);
    expect(apiFetchMock.mock.calls[0][1].method).toBe("DELETE");
  });

  it("erro ao remover mostra a mensagem", async () => {
    apiFetchMock.mockResolvedValueOnce(
      json(503, {}, "image-storage-unavailable"),
    );
    const onChange = setup(PHOTO);
    fireEvent.click(screen.getByTestId("perfil-foto-remover"));
    await waitFor(() =>
      expect(screen.getByTestId("perfil-foto-error")).toHaveTextContent(
        "Não foi possível salvar agora.",
      ),
    );
    expect(onChange).not.toHaveBeenCalled();
  });

  it("devolve o foco ao botão de trocar depois de enviar", async () => {
    apiFetchMock.mockResolvedValueOnce(json(200, { photoUrl: NEW_PHOTO }));
    setup(PHOTO);
    pick(file("image/jpeg"));
    await waitFor(() =>
      expect(screen.getByTestId("perfil-foto-status")).toBeInTheDocument(),
    );
    expect(document.activeElement).toBe(
      screen.getByTestId("perfil-foto-trocar"),
    );
  });

  it("devolve o foco ao botão de trocar depois de remover", async () => {
    apiFetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }));
    const { rerender } = render(
      <ProfilePhotoSection
        name="Maria Souza"
        photoUrl={PHOTO}
        onChange={vi.fn()}
      />,
    );
    const remove = screen.getByTestId("perfil-foto-remover");
    remove.focus();
    fireEvent.click(remove);
    await waitFor(() =>
      expect(screen.getByTestId("perfil-foto-status")).toHaveTextContent(
        "Foto removida.",
      ),
    );
    rerender(
      <ProfilePhotoSection
        name="Maria Souza"
        photoUrl={null}
        onChange={vi.fn()}
      />,
    );
    expect(screen.queryByTestId("perfil-foto-remover")).toBeNull();
    expect(document.activeElement).toBe(
      screen.getByTestId("perfil-foto-trocar"),
    );
  });

  it("não recusa no cliente um arquivo sem tipo informado (o back valida pelos bytes)", async () => {
    apiFetchMock.mockResolvedValueOnce(json(200, { photoUrl: NEW_PHOTO }));
    const onChange = setup();
    pick(file(""));
    await waitFor(() => expect(onChange).toHaveBeenCalledWith(NEW_PHOTO));
    expect(apiFetchMock).toHaveBeenCalledTimes(1);
  });

  describe("hideTitle / labelledBy (spec 0037, fatia 3)", () => {
    it("com hideTitle não renderiza o <h2> e aponta aria-labelledby para o id informado", () => {
      render(
        <>
          <h1 id="titulo-da-tela">Foto de perfil</h1>
          <ProfilePhotoSection
            name="Maria Souza"
            photoUrl={null}
            onChange={vi.fn()}
            hideTitle
            labelledBy="titulo-da-tela"
          />
        </>,
      );
      expect(document.querySelector("h2")).toBeNull();
      const section = screen.getByTestId("perfil-foto-section");
      expect(section).toHaveAttribute("aria-labelledby", "titulo-da-tela");
      expect(section).toHaveAccessibleName("Foto de perfil");
    });

    it("sem hideTitle mantém o <h2> e aria-labelledby=perfil-foto-title", () => {
      setup();
      const heading = screen.getByRole("heading", {
        level: 2,
        name: "Foto de perfil",
      });
      expect(heading).toHaveAttribute("id", "perfil-foto-title");
      expect(screen.getByTestId("perfil-foto-section")).toHaveAttribute(
        "aria-labelledby",
        "perfil-foto-title",
      );
    });

    it("com hideTitle o restante da seção continua igual (aviso, avatar e botões)", () => {
      render(
        <ProfilePhotoSection
          name="Maria Souza"
          photoUrl={PHOTO}
          onChange={vi.fn()}
          hideTitle
          labelledBy="titulo-da-tela"
        />,
      );
      expect(screen.getByTestId("perfil-foto-aviso")).toBeInTheDocument();
      expect(screen.getByTestId("perfil-foto-avatar")).toHaveAttribute(
        "src",
        PHOTO,
      );
      expect(screen.getByTestId("perfil-foto-trocar")).toHaveTextContent(
        "Trocar foto",
      );
      expect(screen.getByTestId("perfil-foto-remover")).toBeInTheDocument();
    });
  });
});
