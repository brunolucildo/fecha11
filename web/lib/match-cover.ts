import { readErrorCode } from "@/lib/api-error";
import { apiFetch } from "@/lib/session";

/**
 * Capa da partida (spec 0015): upload próprio, foto do local (Google Places)
 * e remoção. Tudo por caminho relativo (rewrite `/api/v1/matches/:path*`).
 * Sem barra de progresso: `apiFetch` usa `fetch`, que não reporta progresso de
 * upload; o botão mostra "Enviando…".
 */

export const MAX_COVER_BYTES = 5 * 1024 * 1024;
export const ACCEPTED_COVER_TYPES = ["image/jpeg", "image/png", "image/webp"];

export type CoverImageSource = "None" | "Upload" | "GooglePlace";

export type CoverState = {
  coverImageUrl: string;
  coverImageSource: CoverImageSource;
};

export type PlaceAttribution = { displayName: string; uri: string | null };

export type PlaceSuggestion = {
  photoUri: string;
  attributions: PlaceAttribution[];
  selectionToken: string;
};

export type CoverResult<T> =
  { ok: true; value: T } | { ok: false; code: string; message: string };

const MESSAGES: Record<string, string> = {
  "unsupported-image-type": "Use uma imagem JPEG, PNG ou WebP (não animada).",
  "invalid-image":
    "Esse arquivo não parece ser uma imagem válida. Escolha outra foto.",
  "image-too-large": "A imagem pode ter no máximo 5 MB.",
  "match-cancelled": "Partida cancelada não pode mudar de capa.",
  "match-ended": "A partida já terminou; a capa não pode mais ser alterada.",
  "cover-conflict": "A capa foi alterada em outro lugar. Tente de novo.",
  "image-storage-unavailable":
    "Não foi possível salvar a imagem agora. Tente novamente em instantes.",
  "place-image-not-found":
    "Não encontramos uma foto para o local desta partida.",
  "place-lookup-unavailable":
    "Não foi possível buscar a foto do local agora. Tente novamente em instantes.",
  "invalid-selection": "A sugestão expirou. Busque a imagem do local de novo.",
  "place-image-already-used":
    "A foto do local só pode ser usada uma vez por partida. Envie uma imagem própria ou use a capa padrão.",
  "not-organizer": "Só quem organiza a partida pode mudar a capa.",
  "match-not-found": "Partida não encontrada.",
};

const NETWORK_MESSAGE =
  "Não foi possível falar com o servidor agora. Verifique sua conexão e tente de novo.";
const RATE_LIMITED_MESSAGE =
  "Muitas tentativas em sequência. Aguarde um instante e tente novamente.";
const GENERIC_MESSAGE = "Não foi possível concluir agora. Tente novamente.";

/** Validação local antes de gastar banda: tipo e tamanho (o back valida de novo pelo conteúdo). */
export function validateCoverFile(file: File): string | null {
  if (!ACCEPTED_COVER_TYPES.includes(file.type)) {
    return MESSAGES["unsupported-image-type"];
  }
  if (file.size > MAX_COVER_BYTES) {
    return MESSAGES["image-too-large"];
  }
  if (file.size === 0) {
    return MESSAGES["invalid-image"];
  }
  return null;
}

async function failure(response: Response): Promise<{
  ok: false;
  code: string;
  message: string;
}> {
  if (response.status === 429) {
    return { ok: false, code: "rate-limited", message: RATE_LIMITED_MESSAGE };
  }
  if (response.status === 413) {
    return {
      ok: false,
      code: "image-too-large",
      message: MESSAGES["image-too-large"],
    };
  }
  const code = await readErrorCode(response);
  return {
    ok: false,
    code: code ?? `http-${response.status}`,
    message: (code && MESSAGES[code]) || GENERIC_MESSAGE,
  };
}

function networkFailure(): { ok: false; code: string; message: string } {
  return { ok: false, code: "network", message: NETWORK_MESSAGE };
}

function matchPath(matchId: string, suffix: string): string {
  return `/api/v1/matches/${encodeURIComponent(matchId)}/${suffix}`;
}

export async function uploadCover(
  matchId: string,
  file: File,
): Promise<CoverResult<CoverState>> {
  const form = new FormData();
  form.append("file", file);
  try {
    const response = await apiFetch(matchPath(matchId, "image"), {
      method: "POST",
      body: form,
    });
    if (!response.ok) {
      return await failure(response);
    }
    return { ok: true, value: (await response.json()) as CoverState };
  } catch {
    return networkFailure();
  }
}

export async function removeCover(matchId: string): Promise<CoverResult<null>> {
  try {
    const response = await apiFetch(matchPath(matchId, "image"), {
      method: "DELETE",
    });
    if (!response.ok) {
      return await failure(response);
    }
    return { ok: true, value: null };
  } catch {
    return networkFailure();
  }
}

export async function lookupPlaceImage(
  matchId: string,
): Promise<CoverResult<PlaceSuggestion>> {
  try {
    const response = await apiFetch(matchPath(matchId, "image/place-lookup"), {
      method: "POST",
    });
    if (!response.ok) {
      return await failure(response);
    }
    return { ok: true, value: (await response.json()) as PlaceSuggestion };
  } catch {
    return networkFailure();
  }
}

export async function selectPlaceImage(
  matchId: string,
  selectionToken: string,
): Promise<CoverResult<CoverState>> {
  try {
    const response = await apiFetch(matchPath(matchId, "image/place"), {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ selectionToken }),
    });
    if (!response.ok) {
      return await failure(response);
    }
    return { ok: true, value: (await response.json()) as CoverState };
  } catch {
    return networkFailure();
  }
}

export type PlaceImage = { photoUri: string; attributions: PlaceAttribution[] };

/** Foto do Google dos detalhes; qualquer falha vira `null` (o fallback da marca fica visível, sem erro). */
export async function fetchPlaceImage(
  matchId: string,
  signal?: AbortSignal,
): Promise<PlaceImage | null> {
  try {
    const response = await apiFetch(matchPath(matchId, "place-image"), {
      signal,
    });
    if (!response.ok) {
      return null;
    }
    return (await response.json()) as PlaceImage;
  } catch {
    return null;
  }
}
