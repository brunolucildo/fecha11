/**
 * Destino pós-autenticação (spec 0009 R4; `.plans/0009-match-details-plan.md`,
 * decisão D3 e Abordagem 10). O destino (ex. `/matches/{id}`) precisa
 * sobreviver ao fluxo login ⇄ cadastro ⇄ verifique-seu-email ⇄ confirmar-email
 * (inclusive com o e-mail aberto em outra aba do mesmo navegador), então além
 * do `?redirect=` guarda-se o caminho em `localStorage` por 24 h.
 */

const FALLBACK_TARGET = "/perfil";
const STORAGE_KEY = "fecha11_post_auth_redirect";
const MAX_AGE_MS = 24 * 60 * 60 * 1000;

// Telas do próprio fluxo de autenticação nunca são destino guardado (evita laço).
const AUTH_FLOW_PATHS = [
  "/login",
  "/cadastro",
  "/verifique-seu-email",
  "/confirmar-email",
];

type StoredRedirect = { path: string; savedAt: number };

/**
 * Previne open redirect (plano 0003, "Decisões"). Checar só o prefixo da
 * string não basta: o parser de URL do navegador (WHATWG) remove caracteres de
 * controle (TAB, quebra de linha) antes de resolver, então `/\t/evil.example`
 * passaria num `startsWith("/")` mas resolveria para outro host. Resolve o
 * valor contra a origem atual e compara a origem resultante. Devolve `null`
 * quando vazio, inválido ou de outra origem.
 */
export function parseSafeRedirectTarget(rawRedirect: string): string | null {
  if (!rawRedirect || typeof window === "undefined") {
    return null;
  }

  try {
    const resolved = new URL(rawRedirect, window.location.origin);
    if (resolved.origin !== window.location.origin) {
      return null;
    }
    return `${resolved.pathname}${resolved.search}${resolved.hash}`;
  } catch {
    return null;
  }
}

/** Mesma validação, com `/perfil` como padrão quando inválido. */
export function resolveSafeRedirectTarget(rawRedirect: string): string {
  return parseSafeRedirectTarget(rawRedirect) ?? FALLBACK_TARGET;
}

function isAuthFlowPath(path: string): boolean {
  const pathname = path.split(/[?#]/)[0];
  return AUTH_FLOW_PATHS.some(
    (flowPath) => pathname === flowPath || pathname.startsWith(`${flowPath}/`),
  );
}

export function rememberPostAuthRedirect(path: string): void {
  if (!path.startsWith("/")) {
    return;
  }

  const safe = parseSafeRedirectTarget(path);
  if (!safe || isAuthFlowPath(safe)) {
    return;
  }

  try {
    const value: StoredRedirect = { path: safe, savedAt: Date.now() };
    window.localStorage.setItem(STORAGE_KEY, JSON.stringify(value));
  } catch {
    // Storage indisponível (modo privado, cota): o destino só não sobrevive.
  }
}

export function clearPostAuthRedirect(): void {
  try {
    window.localStorage.removeItem(STORAGE_KEY);
  } catch {
    // Ignorado: storage indisponível não pode quebrar a tela.
  }
}

export function readPostAuthRedirect(): string | null {
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY);
    if (raw === null) {
      return null;
    }

    const parsed: unknown = JSON.parse(raw);
    if (
      typeof parsed === "object" &&
      parsed !== null &&
      "path" in parsed &&
      "savedAt" in parsed &&
      typeof parsed.path === "string" &&
      typeof parsed.savedAt === "number" &&
      Date.now() - parsed.savedAt >= 0 &&
      Date.now() - parsed.savedAt <= MAX_AGE_MS
    ) {
      const safe = parseSafeRedirectTarget(parsed.path);
      if (safe && !isAuthFlowPath(safe)) {
        return safe;
      }
    }
  } catch {
    // JSON quebrado ou storage indisponível: cai na limpeza abaixo.
  }

  clearPostAuthRedirect();
  return null;
}
