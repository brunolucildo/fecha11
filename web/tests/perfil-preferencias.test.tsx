import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import PerfilPreferenciasPage from "@/app/perfil/preferencias/page";

/**
 * Tester, Fatia 2 da `.plans/0037-profile-menu-sections-plan.md`: "Preferências
 * esportivas" agora vive em `/perfil/preferencias` (`PreferencesForm` dentro de
 * `ProfileSubpage`). Os casos de preferências saíram de `tests/perfil.test.tsx`
 * (`/perfil`) para cá, com as mesmas fixtures e asserções:
 *
 * - "GET de preferências falhando": agora em `/perfil/preferencias` mostra
 *   `perfil-preferencias-error` e não monta `perfil-preferencias-form`.
 * - "desmarcar" e "marcar" categoria + salvar, e "400 em preferências": só
 *   mudam a tela renderizada (`/perfil/preferencias`), não o payload nem os
 *   testids.
 *
 * Cobertura extra da fatia 2: h1 "Preferências esportivas" e link Voltar para
 * `/perfil`; `/perfil/preferencias` não lê o perfil de dados (`GET
 * /api/v1/me/profile`); "Salvar" só habilita com alteração; depois de salvar,
 * "Cancelar" volta ao valor salvo mais recente sem novo GET; anônimo não
 * renderiza o formulário e vai para `/login?redirect=/perfil/preferencias`.
 *
 * `next/navigation` e `@/lib/auth-context` são mockados; o estado de auth vem
 * de um objeto mutável (`vi.hoisted`) para o caso anônimo. O `fetch` global é
 * mockado com um roteador por `"<METHOD> <path>"`, como em `perfil.test.tsx`.
 */

const { replaceMock, authState } = vi.hoisted(() => ({
  replaceMock: vi.fn(),
  authState: {
    status: "authenticated" as "loading" | "authenticated" | "anonymous",
  },
}));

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

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: replaceMock, push: vi.fn() }),
  useSearchParams: () => new URLSearchParams(),
}));

vi.mock("@/lib/auth-context", () => ({
  useAuth: () => ({
    status: authState.status,
    user:
      authState.status === "authenticated"
        ? { id: USER_ID, email: EMAIL }
        : null,
    logout: vi.fn(),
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
  render(<PerfilPreferenciasPage />);
  await screen.findByTestId("perfil-preferencias-form");
}

describe("PerfilPreferenciasPage (/perfil/preferencias)", () => {
  beforeEach(() => {
    replaceMock.mockReset();
    authState.status = "authenticated";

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
  });

  it("mostra h1 'Preferências esportivas' e Voltar para /perfil", async () => {
    await renderLoaded();

    expect(
      screen.getByRole("heading", {
        level: 1,
        name: "Preferências esportivas",
      }),
    ).toBeInTheDocument();
    expect(screen.getByTestId("perfil-voltar-link")).toHaveAttribute(
      "href",
      "/perfil",
    );
  });

  it("ao montar, faz só 1 GET de preferências e nenhum GET de perfil de dados", async () => {
    await renderLoaded();

    expect(callsTo(`GET ${PREFERENCES_PATH}`)).toHaveLength(1);
    expect(callsTo(`GET ${PROFILE_PATH}`)).toHaveLength(0);
  });

  it("exibe as preferências salvas nos checkboxes e campos numéricos", async () => {
    await renderLoaded();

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

  it("GET de preferências falhando mostra perfil-preferencias-error e não renderiza o formulário", async () => {
    handlers[`GET ${PREFERENCES_PATH}`] = () => jsonResponse({}, 500);

    render(<PerfilPreferenciasPage />);

    expect(
      await screen.findByTestId("perfil-preferencias-error"),
    ).toBeInTheDocument();
    expect(
      screen.queryByTestId("perfil-preferencias-form"),
    ).not.toBeInTheDocument();
    expect(screen.queryByTestId("perfil-dados-form")).not.toBeInTheDocument();
  });

  it("'Salvar' fica desabilitado sem alteração e habilita ao mudar um campo", async () => {
    await renderLoaded();

    expect(screen.getByTestId("perfil-preferencias-save")).toBeDisabled();

    fireEvent.click(screen.getByTestId("preferencias-sport-society"));

    expect(screen.getByTestId("perfil-preferencias-save")).toBeEnabled();
  });

  it("desmarcar categoria esportiva e salvar envia PUT de preferências sem ela", async () => {
    await renderLoaded();

    fireEvent.click(screen.getByTestId("preferencias-sport-futsal"));
    expect(screen.getByTestId("preferencias-sport-futsal")).not.toBeChecked();

    fireEvent.click(screen.getByTestId("perfil-preferencias-save"));

    expect(
      await screen.findByTestId("perfil-preferencias-status"),
    ).toHaveTextContent("Preferências salvas com sucesso!");

    expect(callsTo(`PUT ${PREFERENCES_PATH}`)).toHaveLength(1);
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

  it("após salvar, Cancelar volta ao valor salvo mais recente sem novo GET", async () => {
    await renderLoaded();

    // 1ª alteração salva: sai Futsal, entra Society.
    fireEvent.click(screen.getByTestId("preferencias-sport-futsal"));
    fireEvent.click(screen.getByTestId("preferencias-sport-society"));
    fireEvent.click(screen.getByTestId("perfil-preferencias-save"));
    await screen.findByTestId("perfil-preferencias-status");

    // Nova alteração não salva: marca Campo.
    fireEvent.click(screen.getByTestId("preferencias-sport-campo"));
    expect(screen.getByTestId("preferencias-sport-campo")).toBeChecked();

    fireEvent.click(screen.getByTestId("perfil-preferencias-cancel"));

    // Volta ao salvo (Society, sem Futsal), não ao GET inicial (Futsal).
    expect(screen.getByTestId("preferencias-sport-society")).toBeChecked();
    expect(screen.getByTestId("preferencias-sport-futsal")).not.toBeChecked();
    expect(screen.getByTestId("preferencias-sport-campo")).not.toBeChecked();
    expect(screen.getByTestId("perfil-preferencias-save")).toBeDisabled();
    expect(callsTo(`GET ${PREFERENCES_PATH}`)).toHaveLength(1);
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

describe("PerfilPreferenciasPage — sem sessão", () => {
  beforeEach(() => {
    replaceMock.mockReset();
    authState.status = "anonymous";

    vi.stubGlobal(
      "fetch",
      vi.fn(async () => jsonResponse({}, 200)),
    );
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    authState.status = "authenticated";
  });

  it("anônimo não renderiza o formulário, não faz GET e redireciona para o login com redirect da rota", async () => {
    render(<PerfilPreferenciasPage />);

    await waitFor(() =>
      expect(replaceMock).toHaveBeenCalledWith(
        "/login?redirect=/perfil/preferencias",
      ),
    );
    expect(
      screen.queryByTestId("perfil-preferencias-form"),
    ).not.toBeInTheDocument();
    expect(vi.mocked(fetch)).not.toHaveBeenCalled();
  });
});
