const ERROR_TYPE_PREFIX = "https://fecha11.app/errors/";

/**
 * Extrai o código do erro (`https://fecha11.app/errors/<code>`) de uma
 * resposta ProblemDetails. Corpo vazio, não JSON ou sem `type` conhecido
 * devolve `null` (quem chama cai na mensagem genérica).
 */
export async function readErrorCode(
  response: Response,
): Promise<string | null> {
  try {
    const body = (await response.json()) as { type?: unknown };
    if (
      typeof body.type === "string" &&
      body.type.startsWith(ERROR_TYPE_PREFIX)
    ) {
      return body.type.slice(ERROR_TYPE_PREFIX.length);
    }
  } catch {
    // Corpo vazio ou não JSON: cai na mensagem genérica.
  }
  return null;
}
