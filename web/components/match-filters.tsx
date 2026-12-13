"use client";

import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import {
  COMPETITION_LEVELS,
  SPORT_CATEGORIES,
} from "@/lib/match-reference-data";

/**
 * Painel de filtros não geográficos da tela `/explorar` (spec 0008,
 * `.plans/0008-location-discovery-filters-plan.md`, Fatia 2b, R3/R5–R10/R12).
 * Localização, raio e ordenação ficam numa seção própria em
 * `app/explorar/page.tsx` (Fatia 2a) — este componente nunca lê nem altera
 * esse estado, só os filtros abaixo.
 *
 * Controlado: `value`/`onChange` (a tela-mãe decide quando disparar uma nova
 * busca e reiniciar a paginação — este componente só reporta a intenção do
 * usuário). `onClear` é um botão à parte porque sua semântica é "limpar só os
 * filtros desta fatia", nunca a localização/raio (ver `.plans/...md`,
 * "Decisões e premissas" — "Limpar filtros" preserva a localização
 * conhecida).
 *
 * `dayOfWeek` usa os nomes exatos de `System.DayOfWeek` (PascalCase,
 * ex. `"Sunday"`); `timeOfDay` usa os nomes exatos de `MatchTimeOfDay`
 * (`"Manha"`/`"Tarde"`/`"Noite"`) — mesma regra de binding do back
 * (`MatchesController.ParseEnumByNameOnly`), nunca tradução livre.
 */

export type DayOfWeekFilterId =
  | "Sunday"
  | "Monday"
  | "Tuesday"
  | "Wednesday"
  | "Thursday"
  | "Friday"
  | "Saturday";

export type TimeOfDayFilterId = "Manha" | "Tarde" | "Noite";

export type MatchFiltersValue = {
  sportCategoryIds: string[];
  competitionLevelIds: string[];
  minAge: string;
  maxAge: string;
  isFree: boolean;
  hasAvailableSlots: boolean;
  /** Só partidas de organizadores que dividem um grupo comigo (spec 0025). */
  fromMyGroups: boolean;
  startsOnDate: string;
  dayOfWeek: DayOfWeekFilterId | "";
  timeOfDay: TimeOfDayFilterId | "";
};

export const DEFAULT_MATCH_FILTERS: MatchFiltersValue = {
  sportCategoryIds: [],
  competitionLevelIds: [],
  minAge: "",
  maxAge: "",
  isFree: false,
  hasAvailableSlots: false,
  fromMyGroups: false,
  startsOnDate: "",
  dayOfWeek: "",
  timeOfDay: "",
};

// R10/`MatchTimeOfDay` (spec 0008, "Fuso horário e janelas de horário") —
// janelas fixas America/São Paulo, mesmas do back: Manha [05h,12h), Tarde
// [12h,18h), Noite [18h,05h) (cruza a meia-noite). O rótulo mostra os limites
// de hora para o usuário entender o recorte sem precisar ler a spec.
export const DAY_OF_WEEK_OPTIONS: ReadonlyArray<{
  id: DayOfWeekFilterId;
  label: string;
}> = [
  { id: "Sunday", label: "Domingo" },
  { id: "Monday", label: "Segunda-feira" },
  { id: "Tuesday", label: "Terça-feira" },
  { id: "Wednesday", label: "Quarta-feira" },
  { id: "Thursday", label: "Quinta-feira" },
  { id: "Friday", label: "Sexta-feira" },
  { id: "Saturday", label: "Sábado" },
];

export const TIME_OF_DAY_OPTIONS: ReadonlyArray<{
  id: TimeOfDayFilterId;
  label: string;
}> = [
  { id: "Manha", label: "Manhã (05h–12h)" },
  { id: "Tarde", label: "Tarde (12h–18h)" },
  { id: "Noite", label: "Noite (18h–05h)" },
];

const legendClassName =
  "text-sm font-semibold uppercase tracking-wide text-muted-foreground";

const selectClassName =
  "h-8 rounded-lg border border-input bg-transparent px-2 py-1 text-sm outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50";

type MatchFiltersProps = {
  value: MatchFiltersValue;
  onChange: (next: MatchFiltersValue) => void;
  onClear: () => void;
  /** Esconde "Minha turma" (sem sessão não há turma, spec 0031). */
  hideFromMyGroups?: boolean;
};

export function MatchFilters({
  value,
  onChange,
  onClear,
  hideFromMyGroups = false,
}: MatchFiltersProps) {
  function toggleSportCategory(id: string) {
    const next = value.sportCategoryIds.includes(id)
      ? value.sportCategoryIds.filter((current) => current !== id)
      : [...value.sportCategoryIds, id];
    onChange({ ...value, sportCategoryIds: next });
  }

  function toggleCompetitionLevel(id: string) {
    const next = value.competitionLevelIds.includes(id)
      ? value.competitionLevelIds.filter((current) => current !== id)
      : [...value.competitionLevelIds, id];
    onChange({ ...value, competitionLevelIds: next });
  }

  return (
    <section
      aria-label="Filtros"
      data-testid="match-filters"
      className="flex flex-col gap-5 rounded-lg border border-border bg-card p-4"
    >
      <div className="flex items-center justify-between gap-3">
        <h2 className="font-display text-lg font-semibold uppercase tracking-tight">
          Filtros
        </h2>
        <Button
          type="button"
          variant="outline"
          size="sm"
          onClick={onClear}
          data-testid="match-filters-clear"
        >
          Limpar filtros
        </Button>
      </div>

      <fieldset className="flex flex-col gap-2">
        <legend className={legendClassName}>Categoria esportiva</legend>
        <div className="flex flex-wrap gap-2">
          {SPORT_CATEGORIES.map((category) => {
            const active = value.sportCategoryIds.includes(category.id);
            return (
              <Button
                key={category.id}
                type="button"
                variant={active ? "default" : "outline"}
                size="sm"
                className="rounded-full"
                aria-pressed={active}
                onClick={() => toggleSportCategory(category.id)}
                data-testid={`match-filters-category-${category.id}`}
              >
                {category.label}
              </Button>
            );
          })}
        </div>
      </fieldset>

      <fieldset className="flex flex-col gap-2">
        <legend className={legendClassName}>Nível de competição</legend>
        <div className="flex flex-wrap gap-2">
          {COMPETITION_LEVELS.map((level) => {
            const active = value.competitionLevelIds.includes(level.id);
            return (
              <Button
                key={level.id}
                type="button"
                variant={active ? "default" : "outline"}
                size="sm"
                className="rounded-full"
                aria-pressed={active}
                onClick={() => toggleCompetitionLevel(level.id)}
                data-testid={`match-filters-level-${level.id}`}
              >
                {level.label}
              </Button>
            );
          })}
        </div>
      </fieldset>

      <fieldset className="flex flex-wrap gap-4">
        <legend className={`w-full ${legendClassName}`}>Faixa etária</legend>
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="match-filters-min-age">Mínima</Label>
          <Input
            id="match-filters-min-age"
            name="minAge"
            type="number"
            inputMode="numeric"
            min={0}
            max={120}
            placeholder="Sem limite"
            value={value.minAge}
            onChange={(event) =>
              onChange({ ...value, minAge: event.target.value })
            }
            data-testid="match-filters-min-age"
            className="w-24"
          />
        </div>
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="match-filters-max-age">Máxima</Label>
          <Input
            id="match-filters-max-age"
            name="maxAge"
            type="number"
            inputMode="numeric"
            min={0}
            max={120}
            placeholder="Sem limite"
            value={value.maxAge}
            onChange={(event) =>
              onChange({ ...value, maxAge: event.target.value })
            }
            data-testid="match-filters-max-age"
            className="w-24"
          />
        </div>
      </fieldset>

      <fieldset className="flex flex-col gap-2">
        <legend className={legendClassName}>Preço e vagas</legend>
        <div className="flex flex-wrap gap-2">
          <Button
            type="button"
            variant={value.isFree ? "default" : "outline"}
            size="sm"
            className="rounded-full"
            aria-pressed={value.isFree}
            onClick={() => onChange({ ...value, isFree: !value.isFree })}
            data-testid="match-filters-is-free"
          >
            Só gratuitas
          </Button>
          <Button
            type="button"
            variant={value.hasAvailableSlots ? "default" : "outline"}
            size="sm"
            className="rounded-full"
            aria-pressed={value.hasAvailableSlots}
            onClick={() =>
              onChange({
                ...value,
                hasAvailableSlots: !value.hasAvailableSlots,
              })
            }
            data-testid="match-filters-has-available-slots"
          >
            Com vaga disponível
          </Button>
          {!hideFromMyGroups && (
            <Button
              type="button"
              variant={value.fromMyGroups ? "default" : "outline"}
              size="sm"
              className="rounded-full"
              aria-pressed={value.fromMyGroups}
              onClick={() =>
                onChange({ ...value, fromMyGroups: !value.fromMyGroups })
              }
              data-testid="match-filters-from-my-groups"
            >
              Minha turma
            </Button>
          )}
        </div>
      </fieldset>

      <fieldset className="flex flex-col gap-3">
        <legend className={legendClassName}>Data e horário</legend>
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="match-filters-starts-on-date">Data</Label>
          <Input
            id="match-filters-starts-on-date"
            name="startsOnDate"
            type="date"
            value={value.startsOnDate}
            onChange={(event) =>
              onChange({ ...value, startsOnDate: event.target.value })
            }
            data-testid="match-filters-starts-on-date"
            className="w-auto"
          />
        </div>

        <div className="flex flex-wrap gap-4">
          <div className="flex flex-col gap-1.5">
            <Label htmlFor="match-filters-day-of-week">Dia da semana</Label>
            <select
              id="match-filters-day-of-week"
              name="dayOfWeek"
              value={value.dayOfWeek}
              onChange={(event) =>
                onChange({
                  ...value,
                  dayOfWeek: event.target
                    .value as MatchFiltersValue["dayOfWeek"],
                })
              }
              data-testid="match-filters-day-of-week"
              className={selectClassName}
            >
              <option value="">Qualquer dia</option>
              {DAY_OF_WEEK_OPTIONS.map((day) => (
                <option key={day.id} value={day.id}>
                  {day.label}
                </option>
              ))}
            </select>
          </div>

          <div className="flex flex-col gap-1.5">
            <Label htmlFor="match-filters-time-of-day">Horário</Label>
            <select
              id="match-filters-time-of-day"
              name="timeOfDay"
              value={value.timeOfDay}
              onChange={(event) =>
                onChange({
                  ...value,
                  timeOfDay: event.target
                    .value as MatchFiltersValue["timeOfDay"],
                })
              }
              data-testid="match-filters-time-of-day"
              className={selectClassName}
            >
              <option value="">Qualquer horário</option>
              {TIME_OF_DAY_OPTIONS.map((time) => (
                <option key={time.id} value={time.id}>
                  {time.label}
                </option>
              ))}
            </select>
          </div>
        </div>
      </fieldset>
    </section>
  );
}
