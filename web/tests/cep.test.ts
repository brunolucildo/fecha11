import { afterEach, describe, expect, it, vi } from "vitest";
import { cepDigits, formatCep, lookupCep } from "@/lib/cep";

afterEach(() => vi.unstubAllGlobals());

function stubFetch(response: Partial<Response> | Error) {
  const fetchMock = vi.fn(async () => {
    if (response instanceof Error) throw response;
    return response as Response;
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

describe("máscara de CEP", () => {
  it.each([
    ["", ""],
    ["0131", "0131"],
    ["01310", "01310"],
    ["013101", "01310-1"],
    ["01310100", "01310-100"],
    ["01310-100", "01310-100"],
    ["013101009999", "01310-100"],
  ])("formata %s como %s", (input, expected) => {
    expect(formatCep(input)).toBe(expected);
  });

  it("extrai só os dígitos", () => {
    expect(cepDigits("01310-100")).toBe("01310100");
  });
});

describe("lookupCep", () => {
  it("devolve rua, cidade e UF e consulta só o CEP (dígitos)", async () => {
    const fetchMock = stubFetch({
      ok: true,
      status: 200,
      json: async () => ({
        logradouro: "Avenida Paulista",
        bairro: "Bela Vista",
        localidade: "São Paulo",
        uf: "sp",
      }),
    });
    const result = await lookupCep("01310-100");
    expect(result).toEqual({
      kind: "found",
      address: {
        street: "Avenida Paulista",
        neighborhood: "Bela Vista",
        city: "São Paulo",
        state: "SP",
      },
    });
    expect(fetchMock.mock.calls[0]).toEqual([
      "https://viacep.com.br/ws/01310100/json/",
      expect.any(Object),
    ]);
  });

  it("CEP inexistente (erro: true) e 400 viram not-found", async () => {
    stubFetch({ ok: true, status: 200, json: async () => ({ erro: true }) });
    expect(await lookupCep("99999999")).toEqual({ kind: "not-found" });
    stubFetch({ ok: false, status: 400 });
    expect(await lookupCep("99999999")).toEqual({ kind: "not-found" });
  });

  it("falha de rede ou 5xx viram error; CEP incompleto nem consulta", async () => {
    stubFetch(new Error("offline"));
    expect(await lookupCep("01310100")).toEqual({ kind: "error" });
    stubFetch({ ok: false, status: 503 });
    expect(await lookupCep("01310100")).toEqual({ kind: "error" });
    const fetchMock = stubFetch({ ok: true, status: 200 });
    expect(await lookupCep("0131")).toEqual({ kind: "not-found" });
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
