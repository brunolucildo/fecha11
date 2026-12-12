import { apiFetch } from "@/lib/session";

/**
 * Emblemas do usuário (spec 0023, ADR 0027). `GET /api/v1/me/badges` devolve o
 * catálogo inteiro, na ordem do servidor, com `unlocked`/`unlockedAt`; a própria
 * chamada concede os emblemas merecidos (por isso só o próprio usuário e sem cache).
 */

export type Badge = {
  id: string;
  name: string;
  description: string;
  icon: string;
  unlocked: boolean;
  unlockedAt: string | null;
};

export type FetchBadgesResult =
  | { kind: "ok"; badges: Badge[] }
  | { kind: "unauthorized" }
  | { kind: "error" };

export async function fetchMyBadges(): Promise<FetchBadgesResult> {
  try {
    const response = await apiFetch("/api/v1/me/badges");
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (!response.ok) {
      return { kind: "error" };
    }
    const body = (await response.json()) as { items?: Badge[] };
    return { kind: "ok", badges: body.items ?? [] };
  } catch {
    return { kind: "error" };
  }
}

/** Quantos emblemas já foram conquistados. */
export function countUnlocked(badges: Badge[]): number {
  return badges.filter((badge) => badge.unlocked).length;
}

/** "Desbloqueado em 12/12/2026" (data no fuso do navegador, pt-BR). */
export function formatUnlockedAt(unlockedAt: string): string {
  return new Date(unlockedAt).toLocaleDateString("pt-BR");
}
