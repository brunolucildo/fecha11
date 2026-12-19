/**
 * Tipos, mensagens e auxiliares compartilhados pelas telas do perfil
 * (`/perfil`, `/perfil/dados`, …), que leem/gravam `/api/v1/me/profile`.
 */

export type ProfileData = {
  id: string;
  fullName: string;
  displayName: string;
  photoUrl: string | null;
  birthDate: string | null;
  phone: string | null;
  addressStreet: string | null;
  addressCity: string | null;
  addressState: string | null;
  addressZipCode: string | null;
};

export type FetchState<T> =
  { kind: "loading" } | { kind: "error" } | { kind: "loaded"; data: T };

export type FormSubmitState =
  | { kind: "idle" }
  | { kind: "loading" }
  | { kind: "success" }
  | { kind: "validation-error"; messages: string[] }
  | { kind: "network-error" };

type ValidationProblemDetails = {
  errors?: Record<string, string[]>;
};

export const NETWORK_ERROR_MESSAGE =
  "Não foi possível falar com o servidor agora. Verifique sua conexão ou tente novamente em instantes.";
export const LOAD_ERROR_MESSAGE =
  "Não foi possível carregar essas informações agora. Tente recarregar a página.";
export const GENERIC_VALIDATION_MESSAGE =
  "Não foi possível salvar. Confira os dados informados.";

export async function extractValidationMessages(
  response: Response,
): Promise<string[]> {
  const problem = (await response
    .json()
    .catch(() => null)) as ValidationProblemDetails | null;
  return Object.values(problem?.errors ?? {}).flat();
}
