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
