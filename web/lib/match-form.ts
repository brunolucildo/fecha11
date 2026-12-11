/**
 * Valores e utilitários compartilhados dos formulários de partida (criação —
 * spec 0006/0013 — e edição da série — spec 0014). Cobre só os campos do
 * `Match` (valem para toda a série): nome, descrição, categoria, nível,
 * idades, preço, aprovação, instruções e endereço. Data, capacidade e
 * recorrência ficam em cada formulário.
 */

export const APPROVAL_MODES = [
  { id: "Manual", label: "Manual" },
  { id: "Automatic", label: "Automática" },
] as const;

export const BRAZILIAN_STATES = [
  ["AC", "Acre"],
  ["AL", "Alagoas"],
  ["AP", "Amapá"],
  ["AM", "Amazonas"],
  ["BA", "Bahia"],
  ["CE", "Ceará"],
  ["DF", "Distrito Federal"],
  ["ES", "Espírito Santo"],
  ["GO", "Goiás"],
  ["MA", "Maranhão"],
  ["MT", "Mato Grosso"],
  ["MS", "Mato Grosso do Sul"],
  ["MG", "Minas Gerais"],
  ["PA", "Pará"],
  ["PB", "Paraíba"],
  ["PR", "Paraná"],
  ["PE", "Pernambuco"],
  ["PI", "Piauí"],
  ["RJ", "Rio de Janeiro"],
  ["RN", "Rio Grande do Norte"],
  ["RS", "Rio Grande do Sul"],
  ["RO", "Rondônia"],
  ["RR", "Roraima"],
  ["SC", "Santa Catarina"],
  ["SP", "São Paulo"],
  ["SE", "Sergipe"],
  ["TO", "Tocantins"],
] as const;

export type MatchFormValues = {
  name: string;
  description: string;
  sportCategoryId: string;
  competitionLevelId: string;
  minAge: string;
  maxAge: string;
  isFree: boolean;
  pricePerParticipant: string;
  approvalMode: string;
  additionalInstructions: string;
  addressStreet: string;
  addressNeighborhood: string;
  addressCity: string;
  addressState: string;
  addressZipCode: string;
};

export type MatchFormFieldErrors = Partial<
  Record<keyof MatchFormValues, string>
>;

export const initialMatchFormValues: MatchFormValues = {
  name: "",
  description: "",
  sportCategoryId: "",
  competitionLevelId: "",
  minAge: "",
  maxAge: "",
  isFree: false,
  pricePerParticipant: "",
  approvalMode: "",
  additionalInstructions: "",
  addressStreet: "",
  addressNeighborhood: "",
  addressCity: "",
  addressState: "",
  addressZipCode: "",
};

/** Corpo (parte do `Match`) enviado ao back, já normalizado. */
export function buildMatchFormBody(values: MatchFormValues) {
  return {
    name: values.name,
    description: values.description.trim() === "" ? null : values.description,
    sportCategoryId: values.sportCategoryId,
    competitionLevelId: values.competitionLevelId,
    minAge: values.minAge === "" ? null : Number(values.minAge),
    maxAge: values.maxAge === "" ? null : Number(values.maxAge),
    isFree: values.isFree,
    pricePerParticipant:
      values.isFree || values.pricePerParticipant === ""
        ? null
        : Number(values.pricePerParticipant),
    approvalMode: values.approvalMode,
    additionalInstructions:
      values.additionalInstructions.trim() === ""
        ? null
        : values.additionalInstructions,
    addressStreet: values.addressStreet,
    addressNeighborhood: values.addressNeighborhood,
    addressCity: values.addressCity,
    addressState: values.addressState,
    addressZipCode: values.addressZipCode.replace(/\D/g, ""),
  };
}

/**
 * Mapeia `ValidationProblemDetails.errors` para o campo local correspondente
 * por sufixo, case-insensitive: tanto uma falha de validação de negócio (chave
 * PascalCase, ex. `"Name"`) quanto uma falha de desserialização (chave de path
 * JSON, ex. `"$.approvalMode"`) terminam com o nome do campo. Chaves sem campo
 * correspondente caem em `general`.
 */
export function extractFieldErrors<K extends string>(
  errors: Record<string, string[]>,
  fieldNames: readonly K[],
  fallbackMessage: string,
): { fieldErrors: Partial<Record<K, string>>; general: string[] } {
  const fieldErrors: Partial<Record<K, string>> = {};
  const general: string[] = [];

  for (const [key, messages] of Object.entries(errors)) {
    const matchedField = fieldNames.find((field) =>
      key.toLowerCase().endsWith(field.toLowerCase()),
    );

    if (matchedField) {
      fieldErrors[matchedField] = messages[0] ?? fallbackMessage;
    } else {
      general.push(...messages);
    }
  }

  return { fieldErrors, general };
}
