import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import PerfilPage from "@/app/perfil/page";

const ORIGINAL_LOCATION = window.location;

/**
 * Tester, Fatia 3 da `.plans/0005-user-profile-preferences-plan.md` (R1–R4),
 * ajustado pela Fatia 1 da `.plans/0037-profile-menu-sections-plan.md`.
 * Teste de componente da tela `/perfil`: cabeçalho (nome, e-mail, ID),
 * "Preferências esportivas" (`GET`/`PUT /api/v1/me/preferences`), atalhos,
 * "Sair" e o atalho provisório `perfil-dados-link` para `/perfil/dados`.
 *
 * Os testes de "Dados pessoais" saíram daqui para `tests/perfil-dados.test.tsx`
 * (a seção agora vive em `/perfil/dados`). Mudanças nesta suíte pela fatia 1:
 * - "ao montar": deixou de checar os campos de dados; agora confere que `/perfil`
 *   faz só o GET de perfil do cabeçalho (1 chamada) e o GET de preferências,
 *   e que os campos de dados não aparecem mais.
 * - "GET de perfil falhando" e "erro de rede no GET de perfil": a asserção de
 *   `perfil-dados-error` foi para `perfil-dados.test.tsx`; aqui fica que as
 *   preferências continuam carregando e que `/perfil` não mostra erro de dados.
 * - "GET de preferências falhando": a asserção de que a seção de dados segue
 *   montada foi removida (dados não estão mais em `/perfil`); fica o erro de
 *   preferências e a ausência dos campos de dados.
 * - Novos: atalho `perfil-dados-link` com href `/perfil/dados`.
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

function bodyOf(key: string, index = 0) {
  const call = callsTo(key)[index];
  return JSON.parse(String(call?.[1]?.body));
}

async function renderLoaded() {
  render(<PerfilPage />);
  await screen.findByTestId("perfil-display-name");
  await screen.findByTestId("perfil-preferencias-form");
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

  it("ao montar, faz 1 GET de perfil (cabeçalho) e 1 GET de preferências, e exibe cabeçalho e preferências", async () => {
    await renderLoaded();

    expect(callsTo(`GET ${PROFILE_PATH}`)).toHaveLength(1);
    expect(callsTo(`GET ${PREFERENCES_PATH}`)).toHaveLength(1);

    expect(screen.getByTestId("perfil-display-name")).toHaveTextContent(
      "Maria S.",
    );
    expect(screen.getByTestId("perfil-email")).toHaveTextContent(EMAIL);

    expect(screen.getByTestId("preferencias-sport-futsal")).toBeChecked();
    expect(screen.getByTestId("preferencias-sport-society")).not.toBeChecked();
    expect(screen.getByTestId("preferencias-level-rachao")).toBeChecked();
    expect(
      screen.getByTestId("preferencias-level-recreativo"),
    ).not.toBeChecked();
    expect(screen.getByTestId("preferencias-weekday-monday")).toBeChecked();
    expect(
      screen.getByTestId("preferencias-weekday-tuesday"),
    ).not.toBeChecked();
    expect(screen.getByTestId("preferencias-time-noite")).toBeChecked();
    expect(screen.getByTestId("preferencias-time-manha")).not.toBeChecked();
    expect(
      screen.getByTestId("perfil-preferencias-max-distance-input"),
    ).toHaveValue(10);
    expect(screen.getByTestId("perfil-preferencias-min-age-input")).toHaveValue(
      null,
    );
  });

  it("não renderiza mais os campos de Dados pessoais em /perfil", async () => {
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
  });

  it("atalho provisório perfil-dados-link leva a /perfil/dados", async () => {
    await renderLoaded();

    expect(screen.getByTestId("perfil-dados-link")).toHaveAttribute(
      "href",
      "/perfil/dados",
    );
  });

  it("GET de perfil falhando (500) não impede as preferências e /perfil não mostra erro de dados", async () => {
    handlers[`GET ${PROFILE_PATH}`] = () => jsonResponse({}, 500);

    render(<PerfilPage />);

    expect(
      await screen.findByTestId("perfil-preferencias-form"),
    ).toBeInTheDocument();
    expect(screen.getByTestId("preferencias-sport-futsal")).toBeChecked();
    expect(
      screen.queryByTestId("perfil-preferencias-error"),
    ).not.toBeInTheDocument();
    expect(screen.queryByTestId("perfil-dados-error")).not.toBeInTheDocument();
  });

  it("erro de rede no GET de perfil não impede as preferências de carregar", async () => {
    handlers[`GET ${PROFILE_PATH}`] = () => {
      throw new TypeError("Failed to fetch");
    };

    render(<PerfilPage />);

    expect(
      await screen.findByTestId("perfil-preferencias-form"),
    ).toBeInTheDocument();
    expect(screen.queryByTestId("perfil-dados-error")).not.toBeInTheDocument();
  });

  it("GET de preferências falhando mostra perfil-preferencias-error e não renderiza o formulário de preferências", async () => {
    handlers[`GET ${PREFERENCES_PATH}`] = () => jsonResponse({}, 500);

    render(<PerfilPage />);

    expect(
      await screen.findByTestId("perfil-preferencias-error"),
    ).toBeInTheDocument();
    expect(
      screen.queryByTestId("perfil-preferencias-form"),
    ).not.toBeInTheDocument();
    expect(screen.queryByTestId("perfil-dados-form")).not.toBeInTheDocument();
  });

  it("desmarcar categoria esportiva e salvar envia PUT de preferências sem ela", async () => {
    await renderLoaded();

    fireEvent.click(screen.getByTestId("preferencias-sport-futsal"));
    expect(screen.getByTestId("preferencias-sport-futsal")).not.toBeChecked();

    fireEvent.click(screen.getByTestId("perfil-preferencias-save"));

    expect(
      await screen.findByTestId("perfil-preferencias-status"),
    ).toHaveTextContent("Preferências salvas com sucesso!");

    const puts = callsTo(`PUT ${PREFERENCES_PATH}`);
    expect(puts).toHaveLength(1);
    expect(bodyOf(`PUT ${PREFERENCES_PATH}`)).toEqual({
      preferredSportCategories: [],
      preferredCompetitionLevels: ["Rachao"],
      minPreferredAge: null,
      maxPreferredAge: null,
      maxDistanceKm: 10,
      availableWeekdays: ["Monday"],
      preferredTimesOfDay: ["Noite"],
    });
  });

  it("marcar categoria esportiva e salvar envia PUT de preferências com o valor incluído", async () => {
    await renderLoaded();

    fireEvent.click(screen.getByTestId("preferencias-sport-society"));
    fireEvent.click(screen.getByTestId("perfil-preferencias-save"));

    await screen.findByTestId("perfil-preferencias-status");
    expect(bodyOf(`PUT ${PREFERENCES_PATH}`).preferredSportCategories).toEqual([
      "Futsal",
      "Society",
    ]);
  });

  it("400 em preferências (faixa etária invertida) mostra perfil-preferencias-error e mantém os valores", async () => {
    handlers[`PUT ${PREFERENCES_PATH}`] = () =>
      jsonResponse(
        {
          errors: {
            MinPreferredAge: ["Idade mínima não pode ser maior que a máxima."],
          },
        },
        400,
      );

    await renderLoaded();

    fireEvent.change(screen.getByTestId("perfil-preferencias-min-age-input"), {
      target: { value: "40" },
    });
    fireEvent.change(screen.getByTestId("perfil-preferencias-max-age-input"), {
      target: { value: "20" },
    });
    fireEvent.click(screen.getByTestId("perfil-preferencias-save"));

    expect(
      await screen.findByTestId("perfil-preferencias-error"),
    ).toHaveTextContent("Idade mínima não pode ser maior que a máxima.");
    expect(screen.getByTestId("perfil-preferencias-min-age-input")).toHaveValue(
      40,
    );
    expect(screen.getByTestId("preferencias-sport-futsal")).toBeChecked();
  });
});
