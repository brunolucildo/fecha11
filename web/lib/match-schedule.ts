/**
 * Conversões de data/hora das telas de edição (spec 0014). O horário das
 * partidas é sempre o de Brasília (America/Sao_Paulo, sem horário de verão
 * desde 2019, offset fixo −03:00 — o mesmo que o back usa em
 * `UpdateSeriesUseCase`): o valor de `<input type="datetime-local">` é lido e
 * escrito nesse fuso, independentemente do fuso do navegador, para que abrir
 * e salvar sem mexer não desloque a data.
 */

const SAO_PAULO_OFFSET = "-03:00";
const DATETIME_LOCAL_PATTERN = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/;

const saoPauloPartsFormatter = new Intl.DateTimeFormat("en-CA", {
  timeZone: "America/Sao_Paulo",
  year: "numeric",
  month: "2-digit",
  day: "2-digit",
  hour: "2-digit",
  minute: "2-digit",
  hourCycle: "h23",
});

function readSaoPauloParts(iso: string): Record<string, string> {
  const parts: Record<string, string> = {};
  for (const part of saoPauloPartsFormatter.formatToParts(new Date(iso))) {
    parts[part.type] = part.value;
  }
  return parts;
}

/** ISO (UTC) -> valor de `datetime-local` (`YYYY-MM-DDTHH:mm`) em Brasília. */
export function isoToSaoPauloInput(iso: string): string {
  const p = readSaoPauloParts(iso);
  return `${p.year}-${p.month}-${p.day}T${p.hour}:${p.minute}`;
}

/** Valor de `datetime-local` (hora de Brasília) -> ISO em UTC; `null` se inválido. */
export function saoPauloInputToIso(value: string): string | null {
  if (!DATETIME_LOCAL_PATTERN.test(value)) {
    return null;
  }
  const date = new Date(`${value}:00${SAO_PAULO_OFFSET}`);
  return Number.isNaN(date.getTime()) ? null : date.toISOString();
}
