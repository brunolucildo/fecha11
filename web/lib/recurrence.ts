/**
 * Prévia da recorrência de partidas (spec 0013, `.plans/0013-match-recurrence-creation-plan.md`,
 * Fatia 3). Função pura, **só para exibição**: o back (`RecurrenceSchedule`) é
 * a fonte de verdade das datas realmente criadas. Mesma regra do back:
 * ocorrência `k` = início original deslocado `k` × passo (Daily +1 dia, Weekly
 * +7, Biweekly +14, Monthly `k` meses a partir do início original, sem deriva,
 * último dia do mês se o dia não existir), no horário local de
 * America/Sao_Paulo (offset fixo −03:00, sem horário de verão).
 */

export const RECURRENCE_TYPES = [
  { id: "Single", label: "Única" },
  { id: "Daily", label: "Diária" },
  { id: "Weekly", label: "Semanal" },
  { id: "Biweekly", label: "Quinzenal" },
  { id: "Monthly", label: "Mensal" },
] as const;

export type RecurrenceType = (typeof RECURRENCE_TYPES)[number]["id"];

export const MIN_RECURRENCE_COUNT = 2;
export const MAX_RECURRENCE_COUNT = 52;

const SAO_PAULO_OFFSET_MS = 3 * 60 * 60 * 1000;
const DAY_MS = 24 * 60 * 60 * 1000;

const occurrenceFormatter = new Intl.DateTimeFormat("pt-BR", {
  day: "2-digit",
  month: "2-digit",
  year: "numeric",
  hour: "2-digit",
  minute: "2-digit",
  timeZone: "America/Sao_Paulo",
});

const occurrenceWeekdayFormatter = new Intl.DateTimeFormat("pt-BR", {
  weekday: "short",
  day: "2-digit",
  month: "2-digit",
  hour: "2-digit",
  minute: "2-digit",
  timeZone: "America/Sao_Paulo",
});

/** Data/hora curta (America/Sao_Paulo) usada na prévia. */
export function formatOccurrenceDateTime(date: Date): string {
  return occurrenceFormatter.format(date);
}

/** Dia da semana + data/hora (America/Sao_Paulo) usada na lista de datas. */
export function formatOccurrenceWithWeekday(date: Date): string {
  return occurrenceWeekdayFormatter.format(date);
}

function daysInMonth(year: number, monthIndex: number): number {
  return new Date(Date.UTC(year, monthIndex + 1, 0)).getUTCDate();
}

function stepDays(type: RecurrenceType): number | null {
  switch (type) {
    case "Daily":
      return 1;
    case "Weekly":
      return 7;
    case "Biweekly":
      return 14;
    default:
      return null;
  }
}

export type RecurrenceInput = {
  type: RecurrenceType;
  startsAt: Date;
  /** `YYYY-MM-DD` (data local de São Paulo, inclusiva) ou `null`. */
  endDate: string | null;
  /** Total de datas, inclui a primeira, ou `null`. */
  count: number | null;
};

/**
 * Datas (instantes) da série. Devolve `[]` quando os dados não formam uma série
 * válida para exibição: tipo `Single`, início inválido, sem exatamente um
 * limite, ou menos de 2 / mais de 52 datas.
 */
export function buildRecurrenceDates(input: RecurrenceInput): Date[] {
  const dates = generateRecurrenceDates(input);
  if (
    dates.length < MIN_RECURRENCE_COUNT ||
    dates.length > MAX_RECURRENCE_COUNT
  ) {
    return [];
  }
  return dates;
}

function buildRecurrenceDatesUncapped(input: RecurrenceInput): number {
  return generateRecurrenceDates(input).length;
}

function generateRecurrenceDates(input: RecurrenceInput): Date[] {
  const { type, startsAt, endDate, count } = input;

  if (type === "Single" || Number.isNaN(startsAt.getTime())) {
    return [];
  }
  if ((endDate === null) === (count === null)) {
    return [];
  }
  if (count !== null && !Number.isInteger(count)) {
    return [];
  }

  // Relógio de parede em São Paulo, lido pelos campos UTC do instante deslocado.
  const wall = new Date(startsAt.getTime() - SAO_PAULO_OFFSET_MS);
  const year = wall.getUTCFullYear();
  const month = wall.getUTCMonth();
  const day = wall.getUTCDate();
  const hours = wall.getUTCHours();
  const minutes = wall.getUTCMinutes();
  const days = stepDays(type);

  // Gera até 53 para distinguir "exatamente 52" de "excede 52" (como o back).
  const limit = MAX_RECURRENCE_COUNT + 1;
  const dates: Date[] = [];

  for (let k = 0; k < limit; k++) {
    if (count !== null && k >= count) {
      break;
    }

    let wallMs: number;
    if (days !== null) {
      wallMs = Date.UTC(year, month, day, hours, minutes) + k * days * DAY_MS;
    } else {
      const target = month + k;
      const targetYear = year + Math.floor(target / 12);
      const targetMonth = target % 12;
      wallMs = Date.UTC(
        targetYear,
        targetMonth,
        Math.min(day, daysInMonth(targetYear, targetMonth)),
        hours,
        minutes,
      );
    }

    if (
      endDate !== null &&
      new Date(wallMs).toISOString().slice(0, 10) > endDate
    ) {
      break;
    }

    dates.push(new Date(wallMs + SAO_PAULO_OFFSET_MS));
  }

  return dates;
}

/** "N datas: de <primeira> a <última>", ou `null` se não há série para exibir. */
export function buildRecurrencePreview(input: RecurrenceInput): string | null {
  const dates = buildRecurrenceDates(input);
  if (dates.length === 0) {
    return null;
  }

  return `${dates.length} datas: de ${formatOccurrenceDateTime(dates[0])} a ${formatOccurrenceDateTime(dates[dates.length - 1])}`;
}

/**
 * `true` quando os limites formam uma série válida mas com mais de 52 datas
 * (a prévia some; a UI avisa em vez de calar). Só exibição.
 */
export function recurrenceExceedsMax(input: RecurrenceInput): boolean {
  const { type, startsAt, endDate, count } = input;
  if (type === "Single" || Number.isNaN(startsAt.getTime())) {
    return false;
  }
  if (count !== null) {
    return Number.isInteger(count) && count > MAX_RECURRENCE_COUNT;
  }
  if (endDate === null) {
    return false;
  }
  // Com a data final, a série gera até 53 datas: 53 significa "excede 52".
  const probe = buildRecurrenceDatesUncapped(input);
  return probe > MAX_RECURRENCE_COUNT;
}
