import { cacheLife } from "next/cache";
import {
  isValidOccurrenceId,
  isValidShareCode,
  normalizeShareCode,
} from "@/lib/share";

/**
 * Busca no servidor da pelada pública por link curto (spec 0038, R3, R5, R13).
 * Sem `cookies()`: a chamada é anônima, igual para todos, e por isso cacheável
 * por código + data (`'use cache'`, janela curta). Só 200 e 404 são guardados;
 * 429, 5xx e falha de rede lançam dentro do cache (que não guarda o que lança)
 * e viram `rate-limited`/`error` aqui.
 */

const DEFAULT_API_ORIGIN = "http://localhost:5047";
const SHARED_TIMEOUT_MS = 5000;

export type SharedMatch = {
  matchId: string;
  occurrenceId: string;
  name: string;
  sportCategoryId: string;
  competitionLevelId: string;
  startsAt: string;
  endsAt: string;
  isFree: boolean;
  pricePerParticipant: number | null;
  totalCapacity: number;
  availableSlots: number;
  coverImageUrl: string;
  organizerRating: { average: number; count: number } | null;
  neighborhood: string | null;
  city: string | null;
  state: string | null;
  occurrenceStatus: "Active" | "Cancelled";
  nextOccurrenceId: string | null;
};

export type SharedMatchResult =
  | { status: "ok"; match: SharedMatch }
  | { status: "not-found" }
  | { status: "rate-limited" }
  | { status: "error" };

const RATE_LIMITED_ERROR = "shared-429";

async function fetchSharedCached(
  code: string,
  occurrenceId: string | null,
): Promise<SharedMatch | null> {
  "use cache";
  cacheLife("minutes");

  const apiOrigin = process.env.API_ORIGIN ?? DEFAULT_API_ORIGIN;
  const query =
    occurrenceId === null
      ? ""
      : `?occurrenceId=${encodeURIComponent(occurrenceId)}`;
  const response = await fetch(
    `${apiOrigin}/api/v1/matches/share/${encodeURIComponent(code)}${query}`,
    { signal: AbortSignal.timeout(SHARED_TIMEOUT_MS) },
  );

  if (response.status === 404) {
    return null;
  }
  if (response.status === 429) {
    throw new Error(RATE_LIMITED_ERROR);
  }
  if (!response.ok) {
    throw new Error(`shared-${response.status}`);
  }
  return (await response.json()) as SharedMatch;
}

/**
 * Nunca lança. Código ou `occurrenceId` mal formado responde `not-found` sem
 * chamar a API.
 */
export async function fetchSharedMatch(
  code: string,
  occurrenceId?: string | null,
): Promise<SharedMatchResult> {
  const normalized = normalizeShareCode(code);
  if (!isValidShareCode(normalized)) {
    return { status: "not-found" };
  }
  const occurrence = occurrenceId ? occurrenceId : null;
  if (occurrence !== null && !isValidOccurrenceId(occurrence)) {
    return { status: "not-found" };
  }

  try {
    const match = await fetchSharedCached(normalized, occurrence);
    return match === null ? { status: "not-found" } : { status: "ok", match };
  } catch (error) {
    if (error instanceof Error && error.message === RATE_LIMITED_ERROR) {
      return { status: "rate-limited" };
    }
    return { status: "error" };
  }
}
