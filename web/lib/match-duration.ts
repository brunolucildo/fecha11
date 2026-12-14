import { isoToSaoPauloInput } from "@/lib/match-schedule";

/**
 * Início + duração -> término. Nenhuma partida dura mais de um dia, então o
 * formulário pede data, hora de início e duração; o término é calculado aqui
 * (hora local, mesmo formato de `<input type="datetime-local">`).
 */

export const DEFAULT_DURATION_MINUTES = 90;

export type DurationOption = { value: string; label: string };

/** Duração em "h:mm" ("1:30"). */
export function formatDuration(minutes: number): string {
  const h = Math.floor(minutes / 60);
  const m = minutes % 60;
  return `${h}:${String(m).padStart(2, "0")}`;
}

/** De 0:30 a 8:00, de 15 em 15 minutos. */
export const DURATION_OPTIONS: DurationOption[] = Array.from(
  { length: (480 - 30) / 15 + 1 },
  (_, index) => {
    const minutes = 30 + index * 15;
    return { value: String(minutes), label: formatDuration(minutes) };
  },
);

const LOCAL_INPUT_PATTERN = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/;

function localInputToMs(value: string): number {
  if (!LOCAL_INPUT_PATTERN.test(value)) {
    return Number.NaN;
  }
  // Como UTC: a diferença entre dois horários de parede não sofre com fuso.
  return new Date(`${value}:00Z`).getTime();
}

/**
 * Minutos entre dois `YYYY-MM-DDTHH:mm` (hora de parede). Cruza meia-noite
 * normalmente. Formato inválido ou término não posterior ao início devolve 0
 * (nunca NaN nem negativo), que quem chama trata como "sem duração".
 */
export function durationBetween(
  startsAtLocal: string,
  endsAtLocal: string,
): number {
  const diff =
    (localInputToMs(endsAtLocal) - localInputToMs(startsAtLocal)) / 60_000;
  return Number.isFinite(diff) && diff > 0 ? Math.round(diff) : 0;
}

/**
 * DURATION_OPTIONS mais a duração atual quando ela não está na lista (ex.:
 * 1:40 salvo antes), mantendo a ordem crescente e sem duplicar.
 */
export function durationOptionsWith(currentMinutes: number): DurationOption[] {
  if (
    !Number.isFinite(currentMinutes) ||
    currentMinutes <= 0 ||
    DURATION_OPTIONS.some((option) => option.value === String(currentMinutes))
  ) {
    return DURATION_OPTIONS;
  }
  return [
    ...DURATION_OPTIONS,
    { value: String(currentMinutes), label: formatDuration(currentMinutes) },
  ].sort((a, b) => Number(a.value) - Number(b.value));
}

function pad(value: number): string {
  return String(value).padStart(2, "0");
}

function toLocalInput(date: Date): string {
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

export type ComputedEnd = {
  /** `YYYY-MM-DDTHH:mm` local, ou "" sem data/hora/duração válidas. */
  endsAt: string;
  /** "11:00" */
  endTime: string;
  /** O término cai no dia seguinte ao início. */
  nextDay: boolean;
};

const EMPTY_END: ComputedEnd = { endsAt: "", endTime: "", nextDay: false };

export function computeEnd(
  startDate: string,
  startTime: string,
  durationMinutes: string,
): ComputedEnd {
  const minutes = Number(durationMinutes);
  if (!startDate || !startTime || !Number.isFinite(minutes) || minutes <= 0) {
    return EMPTY_END;
  }
  const start = new Date(`${startDate}T${startTime}`);
  if (Number.isNaN(start.getTime())) {
    return EMPTY_END;
  }
  const end = new Date(start.getTime() + minutes * 60_000);
  return {
    endsAt: toLocalInput(end),
    endTime: `${pad(end.getHours())}:${pad(end.getMinutes())}`,
    nextDay: end.getDate() !== start.getDate(),
  };
}

export type InstantEnd = {
  /** ISO (UTC) do término: início + duração, em instantes. */
  endsAtIso: string;
  /** "HH:mm" em Brasília. */
  endTime: string;
  /** O término cai em outro dia de Brasília que o início. */
  nextDay: boolean;
};

/**
 * Término a partir do instante de início (ISO) e da duração em minutos. Não
 * depende do fuso do navegador: a soma é em milissegundos e a exibição lê o
 * resultado em Brasília. `null` sem início ISO válido ou sem duração > 0.
 */
export function computeEndFromInstant(
  startsAtIso: string | null,
  durationMinutes: string,
): InstantEnd | null {
  const minutes = Number(durationMinutes);
  if (
    startsAtIso === null ||
    durationMinutes.trim() === "" ||
    !Number.isFinite(minutes) ||
    minutes <= 0
  ) {
    return null;
  }
  const startMs = Date.parse(startsAtIso);
  if (Number.isNaN(startMs)) {
    return null;
  }
  const endsAtIso = new Date(startMs + minutes * 60_000).toISOString();
  const startLocal = isoToSaoPauloInput(startsAtIso);
  const endLocal = isoToSaoPauloInput(endsAtIso);
  return {
    endsAtIso,
    endTime: endLocal.slice(11, 16),
    nextDay: endLocal.slice(0, 10) !== startLocal.slice(0, 10),
  };
}
