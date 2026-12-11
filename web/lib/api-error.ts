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

export type ProblemBody = {
  code: string | null;
  title: string | null;
  errors: Record<string, string[]>;
  blockingOccurrences: { occurrenceId: string; startsAt: string }[];
};

/**
 * Lê um ProblemDetails/ValidationProblemDetails completo: código do `type`,
 * `title`, `errors` por campo (400) e a extensão `blockingOccurrences` do
 * `match-frozen` da série (spec 0014). Corpo vazio ou não JSON devolve tudo
 * vazio.
 */
export async function readProblem(response: Response): Promise<ProblemBody> {
  const problem: ProblemBody = {
    code: null,
    title: null,
    errors: {},
    blockingOccurrences: [],
  };
  try {
    const body = (await response.json()) as {
      type?: unknown;
      title?: unknown;
      errors?: unknown;
      blockingOccurrences?: unknown;
    };
    if (
      typeof body.type === "string" &&
      body.type.startsWith(ERROR_TYPE_PREFIX)
    ) {
      problem.code = body.type.slice(ERROR_TYPE_PREFIX.length);
    }
    if (typeof body.title === "string") {
      problem.title = body.title;
    }
    if (body.errors !== null && typeof body.errors === "object") {
      problem.errors = body.errors as Record<string, string[]>;
    }
    if (Array.isArray(body.blockingOccurrences)) {
      problem.blockingOccurrences =
        body.blockingOccurrences as ProblemBody["blockingOccurrences"];
    }
  } catch {
    // Corpo vazio ou não JSON: devolve o problema vazio.
  }
  return problem;
}
