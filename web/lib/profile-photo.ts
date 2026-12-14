import { readErrorCode } from "@/lib/api-error";
import { apiFetch } from "@/lib/session";

/**
 * Foto de perfil (spec 0034, ADR 0037): `PUT`/`DELETE /api/v1/me/profile/photo`.
 * Só a própria foto (sem id no contrato). A foto é dado pessoal: nada aqui vai
 * para `console`, e a URL devolvida só é usada para exibir.
 */

export const MAX_PHOTO_BYTES = 5 * 1024 * 1024;
export const ACCEPTED_PHOTO_TYPES = ["image/jpeg", "image/png", "image/webp"];

export type PhotoResult<T> =
  { ok: true; value: T } | { ok: false; code: string; message: string };

export const PHOTO_INVALID_MESSAGE =
  "Use uma foto JPEG, PNG ou WebP, até 5 MB.";
const RATE_LIMITED_MESSAGE =
  "Muitas tentativas. Aguarde um instante e tente de novo.";
const UNAVAILABLE_MESSAGE = "Não foi possível salvar agora. Tente de novo.";
const CONFLICT_MESSAGE =
  "Outra alteração aconteceu ao mesmo tempo. Tente de novo.";
const NETWORK_MESSAGE =
  "Não foi possível falar com o servidor agora. Verifique sua conexão e tente de novo.";

/**
 * Validação local antes de gastar banda (o back valida de novo pelo conteúdo).
 * `file.type` vazio (alguns navegadores/SO) não é recusado aqui: só um tipo
 * informado e fora da lista; o back decide pelos bytes.
 */
export function validatePhotoFile(file: File): string | null {
  if (
    (file.type !== "" && !ACCEPTED_PHOTO_TYPES.includes(file.type)) ||
    file.size > MAX_PHOTO_BYTES ||
    file.size === 0
  ) {
    return PHOTO_INVALID_MESSAGE;
  }
  return null;
}

async function failure(
  response: Response,
): Promise<{ ok: false; code: string; message: string }> {
  if (response.status === 429) {
    return { ok: false, code: "rate-limited", message: RATE_LIMITED_MESSAGE };
  }
  if (response.status === 413) {
    return {
      ok: false,
      code: "image-too-large",
      message: PHOTO_INVALID_MESSAGE,
    };
  }
  const code = (await readErrorCode(response)) ?? `http-${response.status}`;
  if (code === "unsupported-image-type" || code === "invalid-image") {
    return { ok: false, code, message: PHOTO_INVALID_MESSAGE };
  }
  if (code === "image-too-large") {
    return { ok: false, code, message: PHOTO_INVALID_MESSAGE };
  }
  if (code === "photo-conflict") {
    return { ok: false, code, message: CONFLICT_MESSAGE };
  }
  return { ok: false, code, message: UNAVAILABLE_MESSAGE };
}

export async function uploadProfilePhoto(
  file: File,
): Promise<PhotoResult<{ photoUrl: string | null }>> {
  const form = new FormData();
  form.append("file", file);
  try {
    const response = await apiFetch("/api/v1/me/profile/photo", {
      method: "PUT",
      body: form,
    });
    if (!response.ok) {
      return await failure(response);
    }
    const body = (await response.json()) as { photoUrl?: string | null };
    return { ok: true, value: { photoUrl: body.photoUrl ?? null } };
  } catch {
    return { ok: false, code: "network", message: NETWORK_MESSAGE };
  }
}

export async function removeProfilePhoto(): Promise<PhotoResult<null>> {
  try {
    const response = await apiFetch("/api/v1/me/profile/photo", {
      method: "DELETE",
    });
    if (!response.ok) {
      return await failure(response);
    }
    return { ok: true, value: null };
  } catch {
    return { ok: false, code: "network", message: NETWORK_MESSAGE };
  }
}
