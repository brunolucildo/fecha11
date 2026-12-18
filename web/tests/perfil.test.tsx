import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import PerfilPage from "@/app/perfil/page";

const ORIGINAL_LOCATION = window.location;

/**
 * Tester, Fatia 3 da `.plans/0005-user-profile-preferences-plan.md` (R1–R4),
 * ajustado pelas Fatias 1 e 2 da `.plans/0037-profile-menu-sections-plan.md`.
 * Teste de componente da tela `/perfil` (agora curta): cabeçalho (nome,
 * e-mail, ID), atalhos provisórios para `/perfil/dados` e
 * `/perfil/preferencias`, e "Sair".
 *
 * Saídas desta suíte, cada uma com destino:
 * - "Dados pessoais" (fatia 1) → `tests/perfil-dados.test.tsx`.
 * - "Preferências esportivas" (fatia 2): os testes de leitura com erro,
 *   marcar/desmarcar categoria, salvar e 400 → `tests/perfil-preferencias.test.tsx`
 *   (a seção agora vive em `/perfil/preferencias`).
 *
 * Mudanças que ficam aqui:
 * - "Sair" e "desabilitado durante o logout": o `renderLoaded` esperava o
 *   formulário de preferências, que não existe mais em `/perfil`; agora espera
 *   só o cabeçalho (`perfil-display-name`), que é o que o logout usa.
 * - "ao montar": `/perfil` faz 1 GET de perfil (cabeçalho) e NENHUM GET de
 *   preferências; não renderiza dados nem preferências.
 * - Atalhos provisórios `perfil-dados-link` e `perfil-preferencias-link`.
 * - "GET de perfil falhando (500)" e "erro de rede": o cabeçalho cai no
 *   fallback, e `/perfil` não mostra erro de dados nem de preferências (não há
 *   formulário aqui, então não há erro de formulário para mostrar).
 *
 * `next/navigation` e `@/lib/auth-context` são mockados. O `fetch` global é
 * mockado com um roteador por `"<METHOD> <path>"`: `apiFetch` (de
 * `lib/session.ts`) chama `fetch` com caminho relativo, então o mock do
 * `fetch` cobre o caminho real da página.
 */

const EMAIL = "maria@example.com";
const USER_ID = "11111111-2222-3333-4444-555555555555";

const PROFILE_PATH = "/api/v1/me/profile";
const PREFERENCES_PATH = "/api/v1/me/preferences";
const PHOTO_URL = "https://cdn.example.com/avatars/abc123.jpg";

const PROFILE_DATA = {
  id: USER_ID,
  fullName: "Maria Souza",
  displayName: "Maria S.",
  photoUrl: null,
  birthDate: "1990-05-10",
  phone: "11999998888",
  addressStreet: "Rua das Flores, 100",
  addressCity: "São Paulo",
  addressState: "SP",
  addressZipCode: "01000000",
};

const PREFERENCES_DATA = {
  id: USER_ID,
  preferredSportCategories: ["Futsal"],
  preferredCompetitionLevels: ["Rachao"],
  minPreferredAge: null,
  maxPreferredAge: null,
  maxDistanceKm: 10,
  availableWeekdays: ["Monday"],
  preferredTimesOfDay: ["Noite"],
};

const replaceMock = vi.fn();
const pushMock = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: pushMock }),
  useSearchParams: () => new URLSearchParams(),
}));

const logoutMock = vi.fn();

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => ({
    status: "authenticated",
    user: { id: USER_ID, email: EMAIL },
    logout: logoutMock,
  }),
}));

type Handler = (init?: RequestInit) => Response | Promise<Response>;

const handlers: Record<string, Handler> = {};

function jsonResponse(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function fetchCalls() {
  return vi.mocked(fetch).mock.calls;
}

function callsTo(key: string) {
  return fetchCalls().filter(([url, init]) => {
    return `${init?.method ?? "GET"} ${String(url)}` === key;
  });
}

/** Espera o cabeçalho carregado (único conteúdo lido em `/perfil`). */
async function renderLoaded() {
  render(<PerfilPage />);
  await screen.findByTestId("perfil-display-name");
}

describe("PerfilPage (/perfil)", () => {
  beforeEach(() => {
    replaceMock.mockReset();
    pushMock.mockReset();
    logoutMock.mockReset();

    for (const key of Object.keys(handlers)) {
      delete handlers[key];
    }
    handlers[`GET ${PROFILE_PATH}`] = () => jsonResponse(PROFILE_DATA);
    handlers[`GET ${PREFERENCES_PATH}`] = () => jsonResponse(PREFERENCES_DATA);
    handlers[`PUT ${PREFERENCES_PATH}`] = (init) => {
      const sent = JSON.parse(String(init?.body));
      return jsonResponse({ id: USER_ID, ...sent });
    };

    vi.stubGlobal(
      "fetch",
      vi.fn(async (url: string | URL | Request, init?: RequestInit) => {
        const key = `${init?.method ?? "GET"} ${String(url)}`;
        const handler = handlers[key];
        if (!handler) {
          throw new Error(`Chamada inesperada no teste: ${key}`);
        }
        return handler(init);
      }),
    );
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    Object.defineProperty(window, "location", {
      configurable: true,
      value: ORIGINAL_LOCATION,
    });
  });

  it("Sair chama logout e leva a / por recarga completa, sem router.push para /login", async () => {
    const assignMock = vi.fn();
    Object.defineProperty(window, "location", {
      configurable: true,
      value: {
        ...ORIGINAL_LOCATION,
        origin: "http://localhost:3000",
        href: "http://localhost:3000/perfil",
        assign: assignMock,
      },
    });
    await renderLoaded();

    fireEvent.click(screen.getByTestId("logout-button"));

    await waitFor(() => expect(logoutMock).toHaveBeenCalledTimes(1));
    await waitFor(() => expect(assignMock).toHaveBeenCalledTimes(1));
    expect((assignMock.mock.calls[0][0] as URL).href).toBe(
      "http://localhost:3000/",
    );
    expect(pushMock).not.toHaveBeenCalled();
  });

  it("logout-button fica desabilitado enquanto o logout roda; segundo clique não chama logout de novo", async () => {
    logoutMock.mockImplementation(() => new Promise<void>(() => {}));
    await renderLoaded();

    fireEvent.click(screen.getByTestId("logout-button"));

    await waitFor(() =>
      expect(screen.getByTestId("logout-button")).toBeDisabled(),
    );
    fireEvent.click(screen.getByTestId("logout-button"));

    expect(logoutMock).toHaveBeenCalledTimes(1);
  });

  it("ao montar, faz 1 GET de perfil (cabeçalho) e nenhum GET de preferências; exibe o cabeçalho", async () => {
    await renderLoaded();

    expect(callsTo(`GET ${PROFILE_PATH}`)).toHaveLength(1);
    expect(callsTo(`GET ${PREFERENCES_PATH}`)).toHaveLength(0);

    expect(screen.getByTestId("perfil-display-name")).toHaveTextContent(
      "Maria S.",
    );
    expect(screen.getByTestId("perfil-email")).toHaveTextContent(EMAIL);
  });

  it("não renderiza campos de Dados pessoais nem de Preferências esportivas em /perfil", async () => {
    await renderLoaded();

    expect(screen.queryByTestId("perfil-dados-form")).not.toBeInTheDocument();
    expect(
      screen.queryByTestId("perfil-dados-phone-input"),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByTestId("perfil-dados-street-input"),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByTestId("perfil-dados-birthdate-input"),
    ).not.toBeInTheDocument();
    expect(screen.queryByTestId("perfil-dados-save")).not.toBeInTheDocument();
    expect(
      screen.queryByTestId("perfil-preferencias-form"),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByTestId("preferencias-sport-futsal"),
    ).not.toBeInTheDocument();
  });

  it("atalhos provisórios: perfil-dados-link leva a /perfil/dados e perfil-preferencias-link leva a /perfil/preferencias", async () => {
    await renderLoaded();

    expect(screen.getByTestId("perfil-dados-link")).toHaveAttribute(
      "href",
      "/perfil/dados",
    );
    expect(screen.getByTestId("perfil-preferencias-link")).toHaveAttribute(
      "href",
      "/perfil/preferencias",
    );
  });

  it("não renderiza a seção de foto em /perfil (sem perfil-foto-input nem perfil-foto-section)", async () => {
    await renderLoaded();

    expect(screen.queryByTestId("perfil-foto-input")).not.toBeInTheDocument();
    expect(screen.queryByTestId("perfil-foto-section")).not.toBeInTheDocument();
    expect(screen.queryByTestId("perfil-foto-trocar")).not.toBeInTheDocument();
  });

  it("atalho provisório perfil-foto-link leva a /perfil/foto", async () => {
    await renderLoaded();

    expect(screen.getByTestId("perfil-foto-link")).toHaveAttribute(
      "href",
      "/perfil/foto",
    );
  });

  it("cabeçalho mostra o avatar com a photoUrl lida (imagem, não iniciais)", async () => {
    handlers[`GET ${PROFILE_PATH}`] = () =>
      jsonResponse({ ...PROFILE_DATA, photoUrl: PHOTO_URL });

    await renderLoaded();

    expect(screen.getByTestId("perfil-header-avatar")).toHaveAttribute(
      "src",
      PHOTO_URL,
    );
  });

  it("R9 ida e volta: ao remontar /perfil faz novo GET de perfil e exibe a foto nova", async () => {
    let reads = 0;
    handlers[`GET ${PROFILE_PATH}`] = () => {
      reads += 1;
      return jsonResponse({
        ...PROFILE_DATA,
        photoUrl: reads === 1 ? null : PHOTO_URL,
      });
    };

    const first = render(<PerfilPage />);
    await screen.findByTestId("perfil-display-name");
    expect(
      screen.queryByTestId("perfil-header-avatar"),
    ).not.toBeInTheDocument();
    first.unmount();

    render(<PerfilPage />);
    await screen.findByTestId("perfil-display-name");

    expect(callsTo(`GET ${PROFILE_PATH}`)).toHaveLength(2);
    expect(screen.getByTestId("perfil-header-avatar")).toHaveAttribute(
      "src",
      PHOTO_URL,
    );
  });

  it("GET de perfil falhando (500) não mostra erro de dados nem de preferências e não lê preferências", async () => {
    handlers[`GET ${PROFILE_PATH}`] = () => jsonResponse({}, 500);

    render(<PerfilPage />);

    await waitFor(() => expect(callsTo(`GET ${PROFILE_PATH}`)).toHaveLength(1));
    expect(
      await screen.findByRole("heading", { level: 1, name: "Perfil" }),
    ).toBeInTheDocument();
    expect(screen.queryByTestId("perfil-display-name")).not.toBeInTheDocument();
    expect(screen.queryByTestId("perfil-dados-error")).not.toBeInTheDocument();
    expect(
      screen.queryByTestId("perfil-preferencias-error"),
    ).not.toBeInTheDocument();
    expect(callsTo(`GET ${PREFERENCES_PATH}`)).toHaveLength(0);
  });

  it("erro de rede no GET de perfil não mostra erro de dados nem de preferências", async () => {
    handlers[`GET ${PROFILE_PATH}`] = () => {
      throw new TypeError("Failed to fetch");
    };

    render(<PerfilPage />);

    await waitFor(() => expect(callsTo(`GET ${PROFILE_PATH}`)).toHaveLength(1));
    expect(
      await screen.findByRole("heading", { level: 1, name: "Perfil" }),
    ).toBeInTheDocument();
    expect(screen.queryByTestId("perfil-dados-error")).not.toBeInTheDocument();
    expect(
      screen.queryByTestId("perfil-preferencias-error"),
    ).not.toBeInTheDocument();
    expect(callsTo(`GET ${PREFERENCES_PATH}`)).toHaveLength(0);
  });
});
