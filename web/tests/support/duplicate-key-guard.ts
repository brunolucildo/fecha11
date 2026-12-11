import { afterEach, beforeEach, expect } from "vitest";

/**
 * Falha o teste se o React avisar de `key` duplicada ("same key") no console.
 * Os avisos continuam sendo repassados ao console original (sem silenciar nada).
 * Uso: chamar `installDuplicateKeyGuard()` no topo do arquivo de teste.
 */
export function installDuplicateKeyGuard() {
  let originalError: typeof console.error;
  const messages: string[] = [];

  beforeEach(() => {
    messages.length = 0;
    originalError = console.error;
    console.error = (...args: unknown[]) => {
      messages.push(args.map((arg) => String(arg)).join(" "));
      originalError.apply(console, args);
    };
  });

  afterEach(() => {
    console.error = originalError;
    expect(messages.filter((message) => message.includes("same key"))).toEqual(
      [],
    );
  });
}
