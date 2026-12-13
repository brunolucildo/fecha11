/**
 * Máscara de telefone brasileiro: "(11) 9999-8888" (10 dígitos) ou
 * "(11) 99999-8888" (11). O valor enviado ao back é sempre só dígitos
 * (`phoneDigits`); a máscara é só de exibição/digitação.
 */

export function phoneDigits(value: string): string {
  return value.replace(/\D/g, "");
}

export function formatPhone(value: string): string {
  const digits = phoneDigits(value).slice(0, 11);

  if (digits.length === 0) {
    return "";
  }
  if (digits.length <= 2) {
    return `(${digits}`;
  }
  if (digits.length <= 6) {
    return `(${digits.slice(0, 2)}) ${digits.slice(2)}`;
  }
  if (digits.length <= 10) {
    return `(${digits.slice(0, 2)}) ${digits.slice(2, 6)}-${digits.slice(6)}`;
  }
  return `(${digits.slice(0, 2)}) ${digits.slice(2, 7)}-${digits.slice(7)}`;
}
