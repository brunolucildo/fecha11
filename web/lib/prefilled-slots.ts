/**
 * Vagas já preenchidas fora do Fecha11 (spec 0033). O valor digitado é o total
 * de jogadores que já têm vaga, contando o organizador (1..capacidade).
 */

export const PREFILLED_SLOTS_HELP =
  "Jogadores que já têm vaga garantida fora do Fecha11. Você conta como 1.";

/** Inteiro positivo a partir do texto digitado; `null` se vazio ou inválido. */
export function parseWholeNumber(raw: string): number | null {
  const trimmed = raw.trim();
  if (!/^\d+$/.test(trimmed)) {
    return null;
  }
  return Number(trimmed);
}

/**
 * Valida o campo local. Vazio é válido (só o organizador). Sem capacidade
 * válida ainda, só confere que é inteiro >= 1.
 */
export function validatePrefilledSlots(
  raw: string,
  totalCapacity: number | null,
): string | null {
  if (raw.trim() === "") {
    return null;
  }
  const value = parseWholeNumber(raw);
  if (value === null || value < 1) {
    return "Informe um número inteiro a partir de 1 (você conta como 1).";
  }
  if (totalCapacity !== null && value > totalCapacity) {
    return `Não pode passar da capacidade total (${totalCapacity}).`;
  }
  return null;
}

export function formatOpenSlots(count: number): string {
  return count === 1 ? "1 vaga aberta" : `${count} vagas abertas`;
}

/**
 * Texto "N vagas abertas" ao vivo. `emptyValue` é o que o campo vazio
 * significa: "1" na criação, o valor atual na edição (vazio mantém).
 * Devolve `null` quando não dá para calcular
 * (capacidade vazia/inválida ou valor inválido).
 */
export function openSlotsText(
  prefilledRaw: string,
  totalCapacity: number | null,
  confirmedBeyondOrganizer = 0,
  emptyValue = "1",
): string | null {
  if (totalCapacity === null || totalCapacity < 1) {
    return null;
  }
  const prefilled = parseWholeNumber(
    prefilledRaw.trim() === "" ? emptyValue : prefilledRaw,
  );
  if (prefilled === null || prefilled < 1 || prefilled > totalCapacity) {
    return null;
  }
  return formatOpenSlots(
    Math.max(0, totalCapacity - prefilled - confirmedBeyondOrganizer),
  );
}
