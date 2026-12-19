import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import PerfilFotoPage from "@/app/perfil/foto/page";

/**
 * Tester, Fatia 3 da `.plans/0037-profile-menu-sections-plan.md`: "Foto de
 * perfil" em `/perfil/foto` (`ProfileSubpage` + `useMeProfile` +
 * `ProfilePhotoSection hideTitle labelledBy`). Casos:
 *
 * - h1 "Foto de perfil" e link Voltar para `/perfil`;
 * - leitura OK mostra a seção sem `<h2>` duplicado e com o nome acessível
 *   apontando (`aria-labelledby`) para o id do `<h1>` existente;
 * - GET do perfil falhando (500 e rede) → `perfil-foto-load-error` (role alert),
 *   sem a seção de foto;
 * - `perfil-foto-error` continua sendo o erro de envio;
 * - anônimo: não renderiza filhos, não faz fetch e redireciona para
 *   `/login?redirect=/perfil/foto`;
 * - envio com sucesso atualiza a foto exibida (onChange → setProfile).
 *
 * `next/navigation`, `@/lib/auth-context` e `@/lib/session` (`apiFetch`, usado
 * pelo hook de leitura e pelo envio/remoção) são mockados.
 */

const { apiFetchMock, replaceMock, authState } = vi.hoisted(() => ({
  apiFetchMock: vi.fn(),
  replaceMock: vi.fn(),
  authState: {
    status: "authenticated" as "loading" | "authenticated" | "anonymous",
  },
}));

vi.mock("@/lib/session", () => ({
  apiFetch: (...args: unknown[]) => apiFetchMock(...args),
}));

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: vi.fn() }),
  useSearchParams: () => new URLSearchParams(),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => ({
    status: authState.status,
    user:
      authState.status === "authenticated"
        ? { id: "u-1", email: "maria@example.com" }
        : null,
    logout: vi.fn(),
  }),
}));

const PROFILE_PATH = "/api/v1/me/profile";
const PHOTO_PATH = "/api/v1/me/profile/photo";
const PHOTO = "https://cdn.example.com/avatars/abc123.jpg";
const NEW_PHOTO = "https://cdn.example.com/avatars/def456.jpg";
const TITLE_ID = "perfil-subpage-title";

const PROFILE_DATA = {
  id: "u-1",
  fullName: "Maria Souza",
  displayName: "Maria S.",
  photoUrl: null as string | null,
  birthDate: null,
  phone: null,
  addressStreet: null,
  addressCity: null,
  addressState: null,
  addressZipCode: null,
};

function json(status: number, body?: unknown) {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function file(type: string, bytes = 10) {
  return new File([new Uint8Array(bytes)], "foto.jpg", { type });
}

function pick(f: File) {
  fireEvent.change(screen.getByTestId("perfil-foto-input"), {
    target: { files: [f] },
  });
}

/** Roteia `apiFetch` por `"<METHOD> <path>"`; caminho não mapeado falha o teste. */
function routeApi(
  handlers: Record<string, () => Response | Promise<Response>>,
) {
  apiFetchMock.mockImplementation(async (path: string, init?: RequestInit) => {
    const key = `${init?.method ?? "GET"} ${path}`;
    const handler = handlers[key];
    if (!handler) {
      throw new Error(`Chamada inesperada no teste: ${key}`);
    }
    return handler();
  });
}

async function renderLoaded(photoUrl: string | null = null) {
  routeApi({
    [`GET ${PROFILE_PATH}`]: () => json(200, { ...PROFILE_DATA, photoUrl }),
  });
  render(<PerfilFotoPage />);
  await screen.findByTestId("perfil-foto-section");
}

describe("PerfilFotoPage (/perfil/foto)", () => {
  beforeEach(() => {
    apiFetchMock.mockReset();
    replaceMock.mockReset();
    authState.status = "authenticated";
  });

  it("mostra h1 'Foto de perfil' e Voltar para /perfil", async () => {
    await renderLoaded();

    expect(
      screen.getByRole("heading", { level: 1, name: "Foto de perfil" }),
    ).toHaveAttribute("id", TITLE_ID);
    expect(screen.getByTestId("perfil-voltar-link")).toHaveAttribute(
      "href",
      "/perfil",
    );
  });

  it("leitura OK: seção sem <h2> duplicado e nome acessível apontando para o h1", async () => {
    await renderLoaded();

    expect(document.querySelector("h2")).toBeNull();
    const section = screen.getByTestId("perfil-foto-section");
    expect(section).toHaveAttribute("aria-labelledby", TITLE_ID);
    // O id referenciado existe uma única vez e é o h1 da tela (sem id órfão).
    const target = document.getElementById(TITLE_ID);
    expect(target).not.toBeNull();
    expect(target?.tagName).toBe("H1");
    expect(document.querySelectorAll(`[id="${TITLE_ID}"]`)).toHaveLength(1);
    expect(section).toHaveAccessibleName("Foto de perfil");
    expect(screen.queryByTestId("perfil-foto-load-error")).toBeNull();
  });

  it("GET do perfil com 500 mostra perfil-foto-load-error (alert) e não mostra a seção", async () => {
    routeApi({ [`GET ${PROFILE_PATH}`]: () => json(500, {}) });

    render(<PerfilFotoPage />);

    const alert = await screen.findByTestId("perfil-foto-load-error");
    expect(alert).toHaveAttribute("role", "alert");
    expect(screen.queryByTestId("perfil-foto-section")).toBeNull();
    expect(screen.queryByTestId("perfil-foto-input")).toBeNull();
    expect(
      screen.getByRole("heading", { level: 1, name: "Foto de perfil" }),
    ).toBeInTheDocument();
  });

  it("erro de rede no GET do perfil mostra perfil-foto-load-error e não mostra a seção", async () => {
    routeApi({
      [`GET ${PROFILE_PATH}`]: () => {
        throw new TypeError("Failed to fetch");
      },
    });

    render(<PerfilFotoPage />);

    const alert = await screen.findByTestId("perfil-foto-load-error");
    expect(alert).toHaveAttribute("role", "alert");
    expect(screen.queryByTestId("perfil-foto-section")).toBeNull();
  });

  it("perfil-foto-error é o testid do erro de envio (arquivo inválido, sem chamar a API de envio)", async () => {
    await renderLoaded();

    pick(file("image/gif"));

    expect(screen.getByTestId("perfil-foto-error")).toHaveTextContent(
      "Use uma foto JPEG, PNG ou WebP, até 5 MB.",
    );
    expect(screen.queryByTestId("perfil-foto-load-error")).toBeNull();
    expect(
      apiFetchMock.mock.calls.filter(([p]) => p === PHOTO_PATH),
    ).toHaveLength(0);
  });

  it("perfil-foto-error também cobre falha de rede no envio", async () => {
    await renderLoaded();
    routeApi({
      [`GET ${PROFILE_PATH}`]: () => json(200, PROFILE_DATA),
      [`PUT ${PHOTO_PATH}`]: () => {
        throw new TypeError("Failed to fetch");
      },
    });

    pick(file("image/jpeg"));

    expect(await screen.findByTestId("perfil-foto-error")).toBeInTheDocument();
    expect(screen.queryByTestId("perfil-foto-load-error")).toBeNull();
    expect(screen.getByTestId("perfil-foto-section")).toBeInTheDocument();
  });

  it("anônimo: não renderiza a tela, não faz fetch e redireciona para /login?redirect=/perfil/foto", () => {
    authState.status = "anonymous";

    render(<PerfilFotoPage />);

    expect(replaceMock).toHaveBeenCalledWith("/login?redirect=/perfil/foto");
    expect(screen.queryByTestId("perfil-foto-section")).toBeNull();
    expect(screen.queryByTestId("perfil-foto-load-error")).toBeNull();
    expect(screen.queryByTestId("perfil-voltar-link")).toBeNull();
    expect(apiFetchMock).not.toHaveBeenCalled();
  });

  it("envio com sucesso atualiza a foto exibida na seção (onChange → perfil)", async () => {
    await renderLoaded(null);
    routeApi({
      [`PUT ${PHOTO_PATH}`]: () => json(200, { photoUrl: NEW_PHOTO }),
    });

    expect(screen.getByTestId("perfil-foto-avatar")).toHaveTextContent("MS");

    pick(file("image/jpeg"));

    await waitFor(() =>
      expect(screen.getByTestId("perfil-foto-avatar")).toHaveAttribute(
        "src",
        NEW_PHOTO,
      ),
    );
    expect(screen.getByTestId("perfil-foto-status")).toHaveTextContent(
      "Foto atualizada.",
    );
    expect(screen.getByTestId("perfil-foto-trocar")).toHaveTextContent(
      "Trocar foto",
    );
  });

  it("com foto lida no GET, mostra a imagem e 'Trocar foto'", async () => {
    await renderLoaded(PHOTO);

    expect(screen.getByTestId("perfil-foto-avatar")).toHaveAttribute(
      "src",
      PHOTO,
    );
    expect(screen.getByTestId("perfil-foto-trocar")).toHaveTextContent(
      "Trocar foto",
    );
  });
});
