import { apiFetch } from "@/lib/session";

/**
 * Estatísticas de jogador (spec 0022, ADR 0026). `GET /api/v1/users/{id}/statistics`
 * devolve só agregados: `totalPlayed`, `byCategory` e `byLevel` contam **jogos**
 * (encontros); `organized` conta **partidas**; `longestStreak` é a maior sequência
 * de jogos seguidos de uma mesma série.
 */

export type StatisticsCount = { id: string; count: number };

export type PlayerStatistics = {
  totalPlayed: number;
  byCategory: StatisticsCount[];
  byLevel: StatisticsCount[];
  organized: number;
  longestStreak: number;
};

export type FetchStatisticsResult =
  | { kind: "ok"; statistics: PlayerStatistics }
  | { kind: "unauthorized" }
  | { kind: "error" };

export async function fetchPlayerStatistics(
  userId: string,
): Promise<FetchStatisticsResult> {
  try {
    const response = await apiFetch(
      `/api/v1/users/${encodeURIComponent(userId)}/statistics`,
    );
    if (response.status === 401) {
      return { kind: "unauthorized" };
    }
    if (!response.ok) {
      return { kind: "error" };
    }
    return {
      kind: "ok",
      statistics: (await response.json()) as PlayerStatistics,
    };
  } catch {
    return { kind: "error" };
  }
}

/** Sem nenhum jogo nem partida organizada: mostra o convite em vez de zeros soltos. */
export function isEmptyStatistics(statistics: PlayerStatistics): boolean {
  return statistics.totalPlayed === 0 && statistics.organized === 0;
}
