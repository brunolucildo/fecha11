/** Preço máximo aceito pelo formulário de partida (R$). */
const MAX_CENTS = 100_000 * 100;

/**
 * Máscara de dinheiro estilo "centavos": cada dígito digitado entra pela
 * direita (digitar 2550 vira 25,50). O valor guardado no formulário continua
 * sendo um número com ponto decimal ("25.50"), o que o corpo da API espera.
 */
export function priceFromTyped(typed: string): string {
  const digits = typed.replace(/\D/g, "").replace(/^0+/, "");
  if (digits === "") {
    return "";
  }
  const cents = Math.min(Number(digits), MAX_CENTS);
  return (cents / 100).toFixed(2);
}

/** "25.50" -> "R$ 25,50"; vazio continua vazio (o placeholder aparece). */
export function formatPrice(value: string): string {
  if (value === "" || Number.isNaN(Number(value))) {
    return "";
  }
  const [integer, cents = "00"] = Number(value).toFixed(2).split(".");
  const grouped = integer.replace(/\B(?=(\d{3})+(?!\d))/g, ".");
  return `R$ ${grouped},${cents}`;
}
