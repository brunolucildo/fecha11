import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  clearSearchLocation,
  getSearchLocation,
  setSearchLocation,
} from "@/lib/search-location";

/**
 * Tester, Fatia 2a de `.plans/0009-match-details-plan.md` (P4/Abordagem 7):
 * `lib/search-location.ts` guarda a última localização de busca só em memória
 * (set/get/clear). Nunca em storage nem na URL — a decisão de privacidade da
 * spec 0008 (coordenada nunca persistida) não pode ser revertida.
 */

describe("search-location (lib/search-location.ts)", () => {
  beforeEach(() => {
    clearSearchLocation();
  });

  afterEach(() => {
    clearSearchLocation();
    vi.restoreAllMocks();
  });

  it("começa sem localização", () => {
    expect(getSearchLocation()).toBeNull();
  });

  it("set/get devolvem a latitude e a longitude gravadas", () => {
    setSearchLocation({ latitude: -23.551, longitude: -46.633 });

    expect(getSearchLocation()).toEqual({
      latitude: -23.551,
      longitude: -46.633,
    });
  });

  it("set substitui a localização anterior", () => {
    setSearchLocation({ latitude: -23.551, longitude: -46.633 });
    setSearchLocation({ latitude: -22.9, longitude: -43.2 });

    expect(getSearchLocation()).toEqual({ latitude: -22.9, longitude: -43.2 });
  });

  it("set copia os valores: mudar o objeto original depois não altera o valor guardado", () => {
    const input = { latitude: -23.551, longitude: -46.633 };
    setSearchLocation(input);

    input.latitude = 0;
    input.longitude = 0;

    expect(getSearchLocation()).toEqual({
      latitude: -23.551,
      longitude: -46.633,
    });
  });

  it("clear devolve null", () => {
    setSearchLocation({ latitude: -23.551, longitude: -46.633 });

    clearSearchLocation();

    expect(getSearchLocation()).toBeNull();
  });

  it("não grava em localStorage nem sessionStorage (só memória)", () => {
    const localSet = vi.spyOn(Storage.prototype, "setItem");

    setSearchLocation({ latitude: -23.551, longitude: -46.633 });
    clearSearchLocation();
    setSearchLocation({ latitude: -23.551, longitude: -46.633 });

    expect(localSet).not.toHaveBeenCalled();
    expect(window.localStorage.length).toBe(0);
    expect(window.sessionStorage.length).toBe(0);
  });

  it("não coloca a coordenada na URL", () => {
    const before = window.location.href;

    setSearchLocation({ latitude: -23.551, longitude: -46.633 });

    expect(window.location.href).toBe(before);
    expect(window.location.href).not.toContain("-23.551");
  });
});
