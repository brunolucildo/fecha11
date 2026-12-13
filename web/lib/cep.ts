/**
 * CEP: máscara "01310-100" e consulta de endereço (ViaCEP, API pública do
 * navegador, sem chave). Só o CEP (8 dígitos) vai para o serviço; nenhum outro
 * dado do usuário. O back recebe sempre só dígitos (`cepDigits`).
 */

export type CepAddress = {
  street: string;
  neighborhood: string;
  city: string;
  state: string;
};

export type CepLookupResult =
  | { kind: "found"; address: CepAddress }
  | { kind: "not-found" }
  | { kind: "error" };

export function cepDigits(value: string): string {
  return value.replace(/\D/g, "");
}

export function formatCep(value: string): string {
  const digits = cepDigits(value).slice(0, 8);
  return digits.length <= 5
    ? digits
    : `${digits.slice(0, 5)}-${digits.slice(5)}`;
}

type ViaCepResponse = {
  erro?: boolean | string;
  logradouro?: string;
  bairro?: string;
  localidade?: string;
  uf?: string;
};

export async function lookupCep(
  cep: string,
  signal?: AbortSignal,
): Promise<CepLookupResult> {
  const digits = cepDigits(cep);
  if (digits.length !== 8) {
    return { kind: "not-found" };
  }

  try {
    const response = await fetch(`https://viacep.com.br/ws/${digits}/json/`, {
      signal,
      headers: { Accept: "application/json" },
    });
    if (!response.ok) {
      // 400 do ViaCEP = formato inválido: tratado como CEP não encontrado.
      return response.status === 400
        ? { kind: "not-found" }
        : { kind: "error" };
    }
    const data = (await response.json()) as ViaCepResponse;
    if (data.erro === true || data.erro === "true") {
      return { kind: "not-found" };
    }
    return {
      kind: "found",
      address: {
        street: data.logradouro?.trim() ?? "",
        neighborhood: data.bairro?.trim() ?? "",
        city: data.localidade?.trim() ?? "",
        state: data.uf?.trim().toUpperCase() ?? "",
      },
    };
  } catch {
    return { kind: "error" };
  }
}
