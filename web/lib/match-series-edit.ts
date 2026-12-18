import { formatCep } from "@/lib/cep";
import { buildMatchFormBody, type MatchFormValues } from "@/lib/match-form";

/**
 * Tipos e utilitários da edição da série (spec 0014, Fatia 3d):
 * `PATCH /api/v1/matches/{id}/series[?dryRun=]`. Corpo = campos do `Match`
 * (valem para toda a série) + campos de ocorrência opcionais, só enviados
 * quando preenchidos.
 */

export type SeriesFormValues = MatchFormValues & {
  startTime: string;
  durationMinutes: string;
  totalCapacity: string;
  minimumPlayers: string;
};

export type SeriesFormFieldErrors = Partial<
  Record<keyof SeriesFormValues, string>
>;

export const SERIES_FIELD_NAMES: readonly (keyof SeriesFormValues)[] = [
  "name",
  "description",
  "sportCategoryId",
  "competitionLevelId",
  "minAge",
  "maxAge",
  "isFree",
  "pricePerParticipant",
  "approvalMode",
  "additionalInstructions",
  "addressStreet",
  "addressNeighborhood",
  "addressCity",
  "addressState",
  "addressZipCode",
  "startTime",
  "durationMinutes",
  "totalCapacity",
  "minimumPlayers",
];

export type SeriesSkipped = { fields: string[]; reason: string };

export type SeriesOccurrenceResult = {
  occurrenceId: string;
  startsAt: string;
  appliedFields: string[];
  skipped: SeriesSkipped[];
};

export type SeriesUpdateResponse = {
  dryRun: boolean;
  results: SeriesOccurrenceResult[];
};

export function buildSeriesBody(values: SeriesFormValues) {
  return {
    ...buildMatchFormBody(values),
    ...(values.startTime !== "" && {
      startTime: values.startTime,
      durationMinutes: Number(values.durationMinutes),
    }),
    ...(values.totalCapacity !== "" && {
      totalCapacity: Number(values.totalCapacity),
    }),
    ...(values.minimumPlayers !== "" && {
      minimumPlayers: Number(values.minimumPlayers),
    }),
  };
}

/** `startTime` e `durationMinutes` só valem juntos (mesma regra do back). */
export function validateSeriesSchedule(
  values: SeriesFormValues,
): SeriesFormFieldErrors {
  const hasTime = values.startTime !== "";
  const hasDuration = values.durationMinutes !== "";
  if (hasTime && !hasDuration) {
    return { durationMinutes: "Informe a duração junto com o horário." };
  }
  if (hasDuration && !hasTime) {
    return { startTime: "Informe o horário junto com a duração." };
  }
  return {};
}

const SKIP_REASON_LABELS: Record<string, string> = {
  HasConfirmedParticipants: "tem jogadores confirmados",
  WouldStartInPast: "o novo horário já passou",
  CapacityBelowConfirmed: "capacidade menor que os confirmados",
  MinimumAboveCapacity: "mínimo maior que a capacidade",
};

const SKIPPED_FIELD_LABELS: Record<string, string> = {
  startTime: "horário",
  durationMinutes: "duração",
  totalCapacity: "capacidade",
  minimumPlayers: "mínimo de jogadores",
};

export function translateSkipReason(reason: string): string {
  return SKIP_REASON_LABELS[reason] ?? reason;
}

export function translateSkippedFields(fields: string[]): string {
  return fields.map((field) => SKIPPED_FIELD_LABELS[field] ?? field).join(", ");
}

export type SeriesSummary = {
  updatedCount: number;
  leftOut: SeriesOccurrenceResult[];
};

/** Datas sem nada de fora contam como atualizadas; as demais ficam em `leftOut`. */
export function summarizeSeriesResults(
  results: SeriesOccurrenceResult[],
): SeriesSummary {
  const leftOut = results.filter((result) => result.skipped.length > 0);
  return { updatedCount: results.length - leftOut.length, leftOut };
}

export function pluralizeDates(count: number): string {
  return count === 1 ? "1 data" : `${count} datas`;
}

export function formatSeriesSummary(
  summary: SeriesSummary,
  tense: "preview" | "done",
): string {
  const { updatedCount, leftOut } = summary;
  if (tense === "preview") {
    const updated =
      updatedCount === 1
        ? "1 data será atualizada"
        : `${updatedCount} datas serão atualizadas`;
    const out =
      leftOut.length === 1
        ? "1 fica de fora"
        : `${leftOut.length} ficam de fora`;
    return `${updated}; ${out}.`;
  }
  const updated =
    updatedCount === 1
      ? "1 data atualizada"
      : `${updatedCount} datas atualizadas`;
  const out =
    leftOut.length === 1
      ? "1 ficou de fora"
      : `${leftOut.length} ficaram de fora`;
  return `${updated}; ${out}.`;
}

/** Subconjunto de `GET /api/v1/matches/{id}` que as telas de edição usam. O organizador recebe todos esses campos (endereço completo em `address`). */
export type EditableMatchDetails = {
  matchId: string;
  occurrenceId: string;
  name: string;
  description: string | null;
  sportCategoryId: string;
  competitionLevelId: string;
  minAge: number | null;
  maxAge: number | null;
  isFree: boolean;
  pricePerParticipant: number | null;
  approvalMode: string;
  additionalInstructions: string | null;
  startsAt: string;
  endsAt: string;
  totalCapacity: number;
  minimumPlayers: number;
  confirmedCount: number;
  /** Total já preenchido (com o organizador); só o organizador recebe. */
  prefilledSlots?: number | null;
  isOrganizer: boolean;
  neighborhood: string;
  city: string;
  state: string;
  address: { street: string; zipCode: string } | null;
  occurrenceStatus: string;
  occurrenceCount: number;
  coverImageUrl?: string;
  coverImageSource?: string;
  /** Spec 0015: a foto do Google já foi usada nesta partida (só o organizador recebe `true`). */
  placeImageUsed?: boolean;
};

export function toSeriesFormValues(
  match: EditableMatchDetails,
  address: { street: string; zipCode: string },
): SeriesFormValues {
  return {
    name: match.name,
    description: match.description ?? "",
    sportCategoryId: match.sportCategoryId,
    competitionLevelId: match.competitionLevelId,
    minAge: match.minAge === null ? "" : String(match.minAge),
    maxAge: match.maxAge === null ? "" : String(match.maxAge),
    isFree: match.isFree,
    pricePerParticipant:
      match.pricePerParticipant === null
        ? ""
        : String(match.pricePerParticipant),
    approvalMode: match.approvalMode,
    additionalInstructions: match.additionalInstructions ?? "",
    addressStreet: address.street,
    addressNeighborhood: match.neighborhood,
    addressCity: match.city,
    addressState: match.state,
    addressZipCode: formatCep(address.zipCode),
    startTime: "",
    durationMinutes: "",
    totalCapacity: "",
    minimumPlayers: "",
  };
}
