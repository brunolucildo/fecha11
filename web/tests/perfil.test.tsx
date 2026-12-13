import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import PerfilPage from "@/app/perfil/page";

const ORIGINAL_LOCATION = window.location;

/**
 * Tester, Fatia 3 da `.plans/0005-user-profile-preferences-plan.md` (R1–R4).
 * Teste de componente da tela `/perfil`: seções "Dados pessoais"
 * (`GET`/`PUT /api/v1/me/profile`) e "Preferências esportivas"
 * (`GET`/`PUT /api/v1/me/preferences`), independentes entre si.
 *
 * `next/navigation` e `@/lib/auth-context` são mockados. O `fetch` global é
 * mockado com um roteador por `"<METHOD> <path>"`: `apiFetch` (de
 * `lib/session.ts`) chama `fetch` com caminho relativo, então o mock do
 * `fetch` cobre o caminho real da página.
 */

const EMAIL = "maria@example.com";
const USER_ID = "11111111-2222-3333-4444-555555555555";

const PHONE_ORIGINAL = "11999998888";
const STREET_ORIGINAL = "Rua das Flores, 100";
const ZIP_ORIGINAL = "01000000";
const PHONE_MASKED = "(11) 99999-8888";
const BIRTH_ORIGINAL = "1990-05-10";

const PROFILE_PATH = "/api/v1/me/profile";
const PREFERENCES_PATH = "/api/v1/me/preferences";

const PROFILE_DATA = {
  id: USER_ID,
  fullName: "Maria Souza",
  displayName: "Maria S.",
  photoUrl: null,
  birthDate: BIRTH_ORIGINAL,
  phone: PHONE_ORIGINAL,
  addressStreet: STREET_ORIGINAL,
  addressCity: "São Paulo",
  addressState: "SP",
  addressZipCode: ZIP_ORIGINAL,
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
    handlers[`PUT ${PROFILE_PATH}`] = (init) => {
      const sent = JSON.parse(String(init?.body));
      return jsonResponse({
        ...PROFILE_DATA,
        ...sent,
        addressState: sent.addressState,
      });
    };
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

  it("ao montar, dispara GET de perfil e de preferências e exibe os dados carregados", async () => {
    await renderLoaded();

    expect(callsTo(`GET ${PROFILE_PATH}`)).toHaveLength(1);
    expect(callsTo(`GET ${PREFERENCES_PATH}`)).toHaveLength(1);

    expect(screen.getByTestId("perfil-display-name")).toHaveTextContent(
      "Maria S.",
    );
    expect(screen.getByTestId("perfil-email")).toHaveTextContent(EMAIL);

    expect(screen.getByTestId("perfil-dados-phone-input")).toHaveValue(
      PHONE_MASKED,
    );
    expect(screen.getByTestId("perfil-dados-street-input")).toHaveValue(
      STREET_ORIGINAL,
    );
    expect(screen.getByTestId("perfil-dados-state-input")).toHaveValue("SP");
    expect(screen.getByTestId("perfil-dados-birthdate-input")).toHaveValue(
      BIRTH_ORIGINAL,
    );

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

  it("GET de perfil falhando (500) mostra perfil-dados-error e não trava a seção de preferências", async () => {
    handlers[`GET ${PROFILE_PATH}`] = () => jsonResponse({}, 500);

    render(<PerfilPage />);

    expect(await screen.findByTestId("perfil-dados-error")).toBeInTheDocument();
    expect(screen.queryByTestId("perfil-dados-form")).not.toBeInTheDocument();

    expect(
      await screen.findByTestId("perfil-preferencias-form"),
    ).toBeInTheDocument();
    expect(screen.getByTestId("preferencias-sport-futsal")).toBeChecked();
    expect(
      screen.queryByTestId("perfil-preferencias-error"),
    ).not.toBeInTheDocument();
  });

  it("erro de rede no GET de perfil mostra perfil-dados-error e preferências carregam normalmente", async () => {
    handlers[`GET ${PROFILE_PATH}`] = () => {
      throw new TypeError("Failed to fetch");
    };

    render(<PerfilPage />);

    expect(await screen.findByTestId("perfil-dados-error")).toBeInTheDocument();
    expect(
      await screen.findByTestId("perfil-preferencias-form"),
    ).toBeInTheDocument();
  });

  it("GET de preferências falhando mostra perfil-preferencias-error e não trava a seção de dados pessoais", async () => {
    handlers[`GET ${PREFERENCES_PATH}`] = () => jsonResponse({}, 500);

    render(<PerfilPage />);

    expect(
      await screen.findByTestId("perfil-preferencias-error"),
    ).toBeInTheDocument();
    expect(
      screen.queryByTestId("perfil-preferencias-form"),
    ).not.toBeInTheDocument();

    expect(await screen.findByTestId("perfil-dados-form")).toBeInTheDocument();
    expect(screen.getByTestId("perfil-dados-phone-input")).toHaveValue(
      PHONE_MASKED,
    );
    expect(screen.queryByTestId("perfil-dados-error")).not.toBeInTheDocument();
  });

  it("salvar dados pessoais envia PUT com as chaves certas (vazio vira null, UF em maiúsculas) e mostra sucesso", async () => {
    await renderLoaded();

    fireEvent.change(screen.getByTestId("perfil-dados-phone-input"), {
      target: { value: "11977776666" },
    });
    fireEvent.change(screen.getByTestId("perfil-dados-street-input"), {
      target: { value: "" },
    });
    fireEvent.change(screen.getByTestId("perfil-dados-state-input"), {
      target: { value: "rj" },
    });
    fireEvent.click(screen.getByTestId("perfil-dados-save"));

    expect(await screen.findByTestId("perfil-dados-status")).toHaveTextContent(
      "Dados pessoais salvos com sucesso!",
    );

    const puts = callsTo(`PUT ${PROFILE_PATH}`);
    expect(puts).toHaveLength(1);
    expect(puts[0][1]?.method).toBe("PUT");
    expect(new Headers(puts[0][1]?.headers).get("Content-Type")).toBe(
      "application/json",
    );
    expect(bodyOf(`PUT ${PROFILE_PATH}`)).toEqual({
      birthDate: BIRTH_ORIGINAL,
      phone: "11977776666",
      addressStreet: null,
      addressCity: "São Paulo",
      addressState: "RJ",
      addressZipCode: ZIP_ORIGINAL,
    });
  });

  it("campo de data de nascimento vazio é enviado como null no PUT", async () => {
    await renderLoaded();

    fireEvent.change(screen.getByTestId("perfil-dados-birthdate-input"), {
      target: { value: "" },
    });
    fireEvent.click(screen.getByTestId("perfil-dados-save"));

    await screen.findByTestId("perfil-dados-status");
    expect(bodyOf(`PUT ${PROFILE_PATH}`).birthDate).toBeNull();
  });

  it("400 com errors.Phone mostra a mensagem em perfil-dados-error e mantém o formulário com os valores digitados", async () => {
    handlers[`PUT ${PROFILE_PATH}`] = () =>
      jsonResponse(
        {
          type: "https://tools.ietf.org/html/rfc9110#section-15.5.1",
          title: "Um ou mais erros de validação ocorreram.",
          errors: { Phone: ["Telefone deve ter 10 ou 11 dígitos."] },
        },
        400,
      );

    await renderLoaded();

    fireEvent.change(screen.getByTestId("perfil-dados-phone-input"), {
      target: { value: "123" },
    });
    fireEvent.click(screen.getByTestId("perfil-dados-save"));

    const error = await screen.findByTestId("perfil-dados-error");
    expect(error).toHaveTextContent("Telefone deve ter 10 ou 11 dígitos.");

    expect(screen.getByTestId("perfil-dados-form")).toBeInTheDocument();
    expect(screen.getByTestId("perfil-dados-phone-input")).toHaveValue(
      "(12) 3",
    );
    expect(screen.queryByTestId("perfil-dados-status")).not.toBeInTheDocument();
  });

  it("erro de rede no PUT de dados pessoais mantém os valores digitados", async () => {
    handlers[`PUT ${PROFILE_PATH}`] = () => {
      throw new TypeError("Failed to fetch");
    };

    await renderLoaded();

    fireEvent.change(screen.getByTestId("perfil-dados-city-input"), {
      target: { value: "Campinas" },
    });
    fireEvent.click(screen.getByTestId("perfil-dados-save"));

    expect(await screen.findByTestId("perfil-dados-error")).toBeInTheDocument();
    expect(screen.getByTestId("perfil-dados-city-input")).toHaveValue(
      "Campinas",
    );
  });

  it("Cancelar em dados pessoais restaura o valor carregado sem disparar novo GET", async () => {
    await renderLoaded();

    const getsBefore = fetchCalls().length;

    fireEvent.change(screen.getByTestId("perfil-dados-phone-input"), {
      target: { value: "999" },
    });
    fireEvent.click(screen.getByTestId("perfil-dados-cancel"));

    expect(screen.getByTestId("perfil-dados-phone-input")).toHaveValue(
      PHONE_MASKED,
    );
    expect(fetchCalls().length).toBe(getsBefore);
    expect(callsTo(`GET ${PROFILE_PATH}`)).toHaveLength(1);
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

  it("não escreve PII (telefone, endereço, data) em nenhum console durante carregamento, salvamento e erro", async () => {
    const METHODS = ["log", "info", "warn", "error", "debug"] as const;
    const spies = METHODS.map((method) =>
      vi.spyOn(console, method).mockImplementation(() => {}),
    );

    // Caminho com sucesso, depois um caminho de erro com o mesmo dado.
    await renderLoaded();
    fireEvent.change(screen.getByTestId("perfil-dados-phone-input"), {
      target: { value: "11955554444" },
    });
    fireEvent.click(screen.getByTestId("perfil-dados-save"));
    await screen.findByTestId("perfil-dados-status");

    handlers[`PUT ${PROFILE_PATH}`] = () =>
      jsonResponse({ errors: { AddressZipCode: ["CEP inválido."] } }, 400);
    fireEvent.change(screen.getByTestId("perfil-dados-zipcode-input"), {
      target: { value: "999" },
    });
    fireEvent.click(screen.getByTestId("perfil-dados-save"));
    await screen.findByTestId("perfil-dados-error");

    const pii = [
      "11955554444",
      "11999998888",
      STREET_ORIGINAL,
      BIRTH_ORIGINAL,
      "999",
    ];
    const logged = spies.flatMap((spy) =>
      spy.mock.calls.map((args) => args.map((arg) => String(arg)).join(" ")),
    );

    for (const value of pii) {
      for (const line of logged) {
        expect(line).not.toContain(value);
      }
    }
  });
});
