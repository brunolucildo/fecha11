import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { fireEvent, render, screen } from "@testing-library/react";
import PerfilDadosPage from "@/app/perfil/dados/page";

const ORIGINAL_LOCATION = window.location;

/**
 * Tester, Fatia 1 da `.plans/0037-profile-menu-sections-plan.md`: "Dados
 * pessoais" agora vive em `/perfil/dados` (`PersonalDataForm` dentro de
 * `ProfileSubpage`). Este arquivo recebe os testes de dados pessoais que
 * estavam em `tests/perfil.test.tsx` (`/perfil`), com as mesmas asserções:
 *
 * - "ao montar" (dados): antes lia os dois GETs em `/perfil`; agora a tela
 *   de dados faz só `GET /api/v1/me/profile` (sem preferências).
 * - "GET de perfil falhando (500)" e "erro de rede no GET": viraram "erro de
 *   leitura sem formulário" (`perfil-dados-error` visível, `perfil-dados-form`
 *   ausente). A parte "preferências carregam" foi para `perfil.test.tsx`.
 * - "GET de preferências falhando": a independência entre seções não existe
 *   mais em uma mesma tela; aqui fica o inverso: `/perfil/dados` não lê
 *   preferências.
 * - PUT com chaves certas, data vazia → null, 400 com `errors.Phone`, erro
 *   de rede no PUT, "Cancelar" sem novo GET e "sem PII no console": idênticos
 *   aos de `/perfil`, só renderizados pela página `/perfil/dados`.
 * Novos (cobertura extra da fatia 1): h1 "Dados pessoais" e link Voltar;
 * "Salvar" só habilita com alteração;
 * sucesso mantém a tela e atualiza o valor salvo, e "Cancelar" depois volta
 * ao valor salvo mais recente sem novo GET.
 *
 * `next/navigation` e `@/lib/auth-context` são mockados. O `fetch` global é
 * mockado com um roteador por `"<METHOD> <path>"`, como em `perfil.test.tsx`.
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
  render(<PerfilDadosPage />);
  await screen.findByTestId("perfil-dados-form");
}

describe("PerfilDadosPage (/perfil/dados)", () => {
  beforeEach(() => {
    replaceMock.mockReset();
    pushMock.mockReset();
    logoutMock.mockReset();

    for (const key of Object.keys(handlers)) {
      delete handlers[key];
    }
    handlers[`GET ${PROFILE_PATH}`] = () => jsonResponse(PROFILE_DATA);
    handlers[`PUT ${PROFILE_PATH}`] = (init) => {
      const sent = JSON.parse(String(init?.body));
      return jsonResponse({
        ...PROFILE_DATA,
        ...sent,
        addressState: sent.addressState,
      });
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

  it("ao montar, faz um GET de perfil (sem preferências) e exibe os dados carregados", async () => {
    await renderLoaded();

    expect(callsTo(`GET ${PROFILE_PATH}`)).toHaveLength(1);
    expect(callsTo(`GET ${PREFERENCES_PATH}`)).toHaveLength(0);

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
  });

  it("mostra o título Dados pessoais como h1 e o link Voltar para /perfil", async () => {
    await renderLoaded();

    expect(
      screen.getByRole("heading", { level: 1, name: "Dados pessoais" }),
    ).toBeInTheDocument();
    expect(screen.getByTestId("perfil-voltar-link")).toHaveAttribute(
      "href",
      "/perfil",
    );
  });

  it("GET de perfil falhando (500) mostra perfil-dados-error e não renderiza o formulário", async () => {
    handlers[`GET ${PROFILE_PATH}`] = () => jsonResponse({}, 500);

    render(<PerfilDadosPage />);

    expect(await screen.findByTestId("perfil-dados-error")).toBeInTheDocument();
    expect(screen.queryByTestId("perfil-dados-form")).not.toBeInTheDocument();
  });

  it("erro de rede no GET de perfil mostra perfil-dados-error e não renderiza o formulário", async () => {
    handlers[`GET ${PROFILE_PATH}`] = () => {
      throw new TypeError("Failed to fetch");
    };

    render(<PerfilDadosPage />);

    expect(await screen.findByTestId("perfil-dados-error")).toBeInTheDocument();
    expect(screen.queryByTestId("perfil-dados-form")).not.toBeInTheDocument();
  });

  it("/perfil/dados não lê preferências, então uma falha delas não aparece aqui", async () => {
    handlers[`GET ${PREFERENCES_PATH}`] = () => jsonResponse({}, 500);

    await renderLoaded();

    expect(callsTo(`GET ${PREFERENCES_PATH}`)).toHaveLength(0);
    expect(
      screen.queryByTestId("perfil-preferencias-error"),
    ).not.toBeInTheDocument();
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

  it("'Salvar' fica desabilitado sem alteração e habilita ao alterar um campo", async () => {
    await renderLoaded();

    expect(screen.getByTestId("perfil-dados-save")).toBeDisabled();

    fireEvent.change(screen.getByTestId("perfil-dados-city-input"), {
      target: { value: "Campinas" },
    });
    expect(screen.getByTestId("perfil-dados-save")).toBeEnabled();

    fireEvent.change(screen.getByTestId("perfil-dados-city-input"), {
      target: { value: "São Paulo" },
    });
    expect(screen.getByTestId("perfil-dados-save")).toBeDisabled();
  });

  it("após salvar com sucesso a tela continua em /perfil/dados e Cancelar volta ao valor salvo mais recente, sem novo GET", async () => {
    await renderLoaded();

    fireEvent.change(screen.getByTestId("perfil-dados-phone-input"), {
      target: { value: "11977776666" },
    });
    fireEvent.click(screen.getByTestId("perfil-dados-save"));
    expect(
      await screen.findByTestId("perfil-dados-status"),
    ).toBeInTheDocument();

    // Sem navegação: a tela permanece montada com o valor salvo.
    expect(replaceMock).not.toHaveBeenCalled();
    expect(pushMock).not.toHaveBeenCalled();
    expect(screen.getByTestId("perfil-dados-form")).toBeInTheDocument();
    expect(screen.getByTestId("perfil-dados-phone-input")).toHaveValue(
      "(11) 97777-6666",
    );
    // Salvar de novo sem alterar fica desabilitado (o valor salvo é a referência).
    expect(screen.getByTestId("perfil-dados-save")).toBeDisabled();

    const getsBefore = fetchCalls().length;

    fireEvent.change(screen.getByTestId("perfil-dados-phone-input"), {
      target: { value: "11900001111" },
    });
    fireEvent.click(screen.getByTestId("perfil-dados-cancel"));

    expect(screen.getByTestId("perfil-dados-phone-input")).toHaveValue(
      "(11) 97777-6666",
    );
    expect(fetchCalls().length).toBe(getsBefore);
    expect(callsTo(`GET ${PROFILE_PATH}`)).toHaveLength(1);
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
