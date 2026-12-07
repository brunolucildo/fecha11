/**
 * Dados de referência de categoria esportiva e nível de competição (spec
 * 0007, `.plans/0007-match-listing-plan.md`, "Decisões e premissas").
 * Extraído de `app/partidas/criar/page.tsx` (spec 0006) — valores fixos e
 * conhecidos de antemão, sem endpoint de listagem — para que a tela nova
 * (`/explorar`) reaproveite a mesma lista em vez de duplicá-la. Nenhuma
 * mudança de valor/ordem em relação ao que já existia em `criar/page.tsx`.
 */

export const SPORT_CATEGORIES = [
  { id: "Futsal", label: "Futsal" },
  { id: "Society", label: "Society" },
  { id: "Campo", label: "Campo" },
] as const;

export const COMPETITION_LEVELS = [
  { id: "Recreativo", label: "Recreativo" },
  { id: "Rachao", label: "Rachão" },
  { id: "Campeonato", label: "Campeonato" },
] as const;

// Derivados dos arrays acima (não duplicam o texto do label) — usados por
// `MatchCard` para resolver `sportCategoryId`/`competitionLevelId` (valores
// em inglês vindos do back) para o rótulo em português correspondente.
export const SPORT_CATEGORY_LABELS: Record<string, string> = Object.fromEntries(
  SPORT_CATEGORIES.map((category) => [category.id, category.label]),
);

export const COMPETITION_LEVEL_LABELS: Record<string, string> =
  Object.fromEntries(
    COMPETITION_LEVELS.map((level) => [level.id, level.label]),
  );
