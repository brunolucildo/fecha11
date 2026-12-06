import "@testing-library/jest-dom/vitest";
import { afterEach } from "vitest";
import { cleanup } from "@testing-library/react";

// Sem isso, o DOM renderizado por um teste permanece montado para o
// próximo dentro do mesmo arquivo (`globals: true` não está ativado em
// `vitest.config.mts`, então o auto-cleanup do Testing Library não dispara
// sozinho) — causava "multiple elements found" em suítes com mais de um
// teste no mesmo componente (ver `tests/cadastro.test.tsx`).
afterEach(() => {
  cleanup();
});
