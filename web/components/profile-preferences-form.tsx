"use client";

import * as React from "react";
import { useEffect, useState, type FormEvent } from "react";
import { apiFetch } from "@/lib/session";
import {
  extractValidationMessages,
  GENERIC_VALIDATION_MESSAGE,
  LOAD_ERROR_MESSAGE,
  NETWORK_ERROR_MESSAGE,
  type FetchState,
  type FormSubmitState,
} from "@/lib/me-profile";
import { Button } from "@/components/ui/button";
import {
  FormAlert,
  FormField,
  FormNotice,
  MessageList,
} from "@/components/auth-kit";

/**
 * Formulário "Preferências esportivas" (`GET`/`PUT /api/v1/me/preferences`),
 * movido de `/perfil` para `/perfil/preferencias` (spec 0037). A leitura
 * acontece aqui, só com a sessão autenticada (a casca `ProfileSubpage` só
 * monta os filhos nesse caso).
 */

type PreferencesData = {
  id: string;
  preferredSportCategories: string[];
  preferredCompetitionLevels: string[];
  minPreferredAge: number | null;
  maxPreferredAge: number | null;
  maxDistanceKm: number | null;
  availableWeekdays: string[];
  preferredTimesOfDay: string[];
};

type PreferencesFormFields = {
  sportCategories: string[];
  competitionLevels: string[];
  weekdays: string[];
  timesOfDay: string[];
  minAge: string;
  maxAge: string;
  maxDistance: string;
};

const SPORT_CATEGORIES = ["Futsal", "Society", "Campo"] as const;
const SPORT_CATEGORY_LABELS: Record<string, string> = {
  Futsal: "Futsal",
  Society: "Society (campo society)",
  Campo: "Campo",
};

const COMPETITION_LEVELS = ["Recreativo", "Rachao", "Campeonato"] as const;
const COMPETITION_LEVEL_LABELS: Record<string, string> = {
  Recreativo: "Recreativo",
  Rachao: "Racha",
  Campeonato: "Campeonato",
};

const WEEKDAYS = [
  "Sunday",
  "Monday",
  "Tuesday",
  "Wednesday",
  "Thursday",
  "Friday",
  "Saturday",
] as const;
const WEEKDAY_LABELS: Record<string, string> = {
  Sunday: "Domingo",
  Monday: "Segunda-feira",
  Tuesday: "Terça-feira",
  Wednesday: "Quarta-feira",
  Thursday: "Quinta-feira",
  Friday: "Sexta-feira",
  Saturday: "Sábado",
};

const TIMES_OF_DAY = ["Manha", "Tarde", "Noite"] as const;
const TIME_OF_DAY_LABELS: Record<string, string> = {
  Manha: "Manhã",
  Tarde: "Tarde",
  Noite: "Noite",
};

function toPreferencesFormFields(data: PreferencesData): PreferencesFormFields {
  return {
    sportCategories: data.preferredSportCategories,
    competitionLevels: data.preferredCompetitionLevels,
    weekdays: data.availableWeekdays,
    timesOfDay: data.preferredTimesOfDay,
    minAge: data.minPreferredAge?.toString() ?? "",
    maxAge: data.maxPreferredAge?.toString() ?? "",
    maxDistance: data.maxDistanceKm?.toString() ?? "",
  };
}

function toggleValue(values: string[], value: string): string[] {
  return values.includes(value)
    ? values.filter((item) => item !== value)
    : [...values, value];
}

function parseOptionalInt(value: string): number | null {
  const trimmed = value.trim();

  if (trimmed === "") {
    return null;
  }

  const parsed = Number.parseInt(trimmed, 10);
  return Number.isNaN(parsed) ? null : parsed;
}

/** Grupo de opções marcáveis, em pílulas de 44 px (a caixa nativa segue visível). */
function OptionGroup({
  legend,
  children,
}: {
  legend: string;
  children: React.ReactNode;
}) {
  return (
    <fieldset className="flex flex-col gap-3">
      <legend className="mb-3 text-sm font-semibold">{legend}</legend>
      <div className="flex flex-wrap gap-2">{children}</div>
    </fieldset>
  );
}

function OptionPill({
  id,
  label,
  checked,
  onChange,
  testId,
}: {
  id: string;
  label: string;
  checked: boolean;
  onChange: () => void;
  testId: string;
}) {
  return (
    <label
      htmlFor={id}
      className="flex h-11 cursor-pointer items-center gap-2 rounded-full border border-border bg-card px-4 text-sm font-medium transition-[background-color,border-color] duration-150 has-[:checked]:border-primary has-[:checked]:bg-primary/10 has-[:focus-visible]:ring-3 has-[:focus-visible]:ring-ring/50"
    >
      <input
        id={id}
        type="checkbox"
        className="size-4 accent-primary"
        checked={checked}
        onChange={onChange}
        data-testid={testId}
      />
      {label}
    </label>
  );
}

export function PreferencesForm() {
  const [fetchState, setFetchState] = useState<FetchState<PreferencesData>>({
    kind: "loading",
  });

  useEffect(() => {
    let cancelled = false;

    apiFetch("/api/v1/me/preferences")
      .then(async (response) => {
        if (cancelled) {
          return;
        }

        if (!response.ok) {
          setFetchState({ kind: "error" });
          return;
        }

        const data = (await response.json()) as PreferencesData;
        if (!cancelled) {
          setFetchState({ kind: "loaded", data });
        }
      })
      .catch(() => {
        if (!cancelled) {
          setFetchState({ kind: "error" });
        }
      });

    return () => {
      cancelled = true;
    };
  }, []);

  if (fetchState.kind === "loading") {
    return <p className="text-sm text-muted-foreground">Carregando…</p>;
  }

  if (fetchState.kind === "error") {
    return (
      <FormAlert data-testid="perfil-preferencias-error">
        {LOAD_ERROR_MESSAGE}
      </FormAlert>
    );
  }

  return <PreferencesFormBody initialData={fetchState.data} />;
}

function PreferencesFormBody({
  initialData,
}: {
  initialData: PreferencesData;
}) {
  const [data, setData] = useState<PreferencesData>(initialData);
  const [preferencesFields, setPreferencesFields] =
    useState<PreferencesFormFields>(() => toPreferencesFormFields(initialData));
  const [preferencesSubmit, setPreferencesSubmit] = useState<FormSubmitState>({
    kind: "idle",
  });

  function togglePreference(
    group: "sportCategories" | "competitionLevels" | "weekdays" | "timesOfDay",
    value: string,
  ) {
    setPreferencesFields((previous) => ({
      ...previous,
      [group]: toggleValue(previous[group], value),
    }));
  }

  function updatePreferencesNumberField(
    key: "minAge" | "maxAge" | "maxDistance",
    value: string,
  ) {
    setPreferencesFields((previous) => ({ ...previous, [key]: value }));
  }

  function handlePreferencesCancel() {
    setPreferencesFields(toPreferencesFormFields(data));
    setPreferencesSubmit({ kind: "idle" });
  }

  async function handlePreferencesSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();

    setPreferencesSubmit({ kind: "loading" });

    try {
      const response = await apiFetch("/api/v1/me/preferences", {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          preferredSportCategories: preferencesFields.sportCategories,
          preferredCompetitionLevels: preferencesFields.competitionLevels,
          minPreferredAge: parseOptionalInt(preferencesFields.minAge),
          maxPreferredAge: parseOptionalInt(preferencesFields.maxAge),
          maxDistanceKm: parseOptionalInt(preferencesFields.maxDistance),
          availableWeekdays: preferencesFields.weekdays,
          preferredTimesOfDay: preferencesFields.timesOfDay,
        }),
      });

      if (response.ok) {
        const saved = (await response.json()) as PreferencesData;
        setData(saved);
        setPreferencesFields(toPreferencesFormFields(saved));
        setPreferencesSubmit({ kind: "success" });
        return;
      }

      if (response.status === 400) {
        const messages = await extractValidationMessages(response);
        setPreferencesSubmit({
          kind: "validation-error",
          messages:
            messages.length > 0 ? messages : [GENERIC_VALIDATION_MESSAGE],
        });
        return;
      }

      setPreferencesSubmit({ kind: "network-error" });
    } catch {
      setPreferencesSubmit({ kind: "network-error" });
    }
  }

  const preferencesIsLoading = preferencesSubmit.kind === "loading";
  const preferencesDirty =
    JSON.stringify(preferencesFields) !==
    JSON.stringify(toPreferencesFormFields(data));

  return (
    <form
      onSubmit={handlePreferencesSubmit}
      data-testid="perfil-preferencias-form"
      className="flex flex-col gap-6"
    >
      <OptionGroup legend="Categorias esportivas preferidas">
        {SPORT_CATEGORIES.map((value) => (
          <OptionPill
            key={value}
            id={`sport-${value}`}
            label={SPORT_CATEGORY_LABELS[value]}
            checked={preferencesFields.sportCategories.includes(value)}
            onChange={() => togglePreference("sportCategories", value)}
            testId={`preferencias-sport-${value.toLowerCase()}`}
          />
        ))}
      </OptionGroup>

      <OptionGroup legend="Níveis de competição preferidos">
        {COMPETITION_LEVELS.map((value) => (
          <OptionPill
            key={value}
            id={`level-${value}`}
            label={COMPETITION_LEVEL_LABELS[value]}
            checked={preferencesFields.competitionLevels.includes(value)}
            onChange={() => togglePreference("competitionLevels", value)}
            testId={`preferencias-level-${value.toLowerCase()}`}
          />
        ))}
      </OptionGroup>

      <OptionGroup legend="Dias da semana disponíveis">
        {WEEKDAYS.map((value) => (
          <OptionPill
            key={value}
            id={`weekday-${value}`}
            label={WEEKDAY_LABELS[value]}
            checked={preferencesFields.weekdays.includes(value)}
            onChange={() => togglePreference("weekdays", value)}
            testId={`preferencias-weekday-${value.toLowerCase()}`}
          />
        ))}
      </OptionGroup>

      <OptionGroup legend="Horários preferidos">
        {TIMES_OF_DAY.map((value) => (
          <OptionPill
            key={value}
            id={`time-${value}`}
            label={TIME_OF_DAY_LABELS[value]}
            checked={preferencesFields.timesOfDay.includes(value)}
            onChange={() => togglePreference("timesOfDay", value)}
            testId={`preferencias-time-${value.toLowerCase()}`}
          />
        ))}
      </OptionGroup>

      <div className="grid grid-cols-2 gap-4">
        <FormField
          id="minAge"
          label="Idade mínima"
          name="minAge"
          type="number"
          min={0}
          max={120}
          value={preferencesFields.minAge}
          onChange={(event) =>
            updatePreferencesNumberField("minAge", event.target.value)
          }
          data-testid="perfil-preferencias-min-age-input"
        />

        <FormField
          id="maxAge"
          label="Idade máxima"
          name="maxAge"
          type="number"
          min={0}
          max={120}
          value={preferencesFields.maxAge}
          onChange={(event) =>
            updatePreferencesNumberField("maxAge", event.target.value)
          }
          data-testid="perfil-preferencias-max-age-input"
        />

        <FormField
          id="maxDistance"
          label="Distância máxima (km)"
          name="maxDistance"
          type="number"
          min={1}
          max={500}
          value={preferencesFields.maxDistance}
          onChange={(event) =>
            updatePreferencesNumberField("maxDistance", event.target.value)
          }
          data-testid="perfil-preferencias-max-distance-input"
          className="col-span-2"
        />
      </div>

      {preferencesSubmit.kind === "success" && (
        <FormNotice data-testid="perfil-preferencias-status">
          Preferências salvas com sucesso!
        </FormNotice>
      )}

      {preferencesSubmit.kind === "validation-error" && (
        <FormAlert data-testid="perfil-preferencias-error">
          <MessageList messages={preferencesSubmit.messages} />
        </FormAlert>
      )}

      {preferencesSubmit.kind === "network-error" && (
        <FormAlert data-testid="perfil-preferencias-error">
          {NETWORK_ERROR_MESSAGE}
        </FormAlert>
      )}

      <div className="flex gap-3">
        <Button
          type="submit"
          disabled={preferencesIsLoading || !preferencesDirty}
          data-testid="perfil-preferencias-save"
          className="flex-1"
        >
          {preferencesIsLoading ? "Salvando…" : "Salvar"}
        </Button>
        <Button
          type="button"
          variant="outline"
          disabled={preferencesIsLoading}
          onClick={handlePreferencesCancel}
          data-testid="perfil-preferencias-cancel"
        >
          Cancelar
        </Button>
      </div>
    </form>
  );
}
