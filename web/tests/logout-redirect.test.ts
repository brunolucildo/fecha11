import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { logoutAndGoHome } from "@/lib/logout-redirect";

/**
 * Spec 0030 (R7): `logoutAndGoHome` chama `logout()` e depois navega com
 * recarga completa para a URL absoluta de `/`. `window.location` é trocado
 * por um objeto com `assign` mockado e restaurado no `afterEach`.
 */

const ORIGINAL_LOCATION = window.location;

let assignMock: ReturnType<typeof vi.fn>;

beforeEach(() => {
  assignMock = vi.fn();
  Object.defineProperty(window, "location", {
    configurable: true,
    value: {
      ...ORIGINAL_LOCATION,
      origin: "http://localhost:3000",
      href: "http://localhost:3000/perfil",
      assign: assignMock,
    },
  });
});

afterEach(() => {
  Object.defineProperty(window, "location", {
    configurable: true,
    value: ORIGINAL_LOCATION,
  });
  vi.restoreAllMocks();
});

describe("logoutAndGoHome", () => {
  it("chama logout antes de navegar", async () => {
    const order: string[] = [];
    const logout = vi.fn(async () => {
      order.push("logout");
    });
    assignMock.mockImplementation(() => {
      order.push("assign");
    });

    await logoutAndGoHome(logout);

    expect(logout).toHaveBeenCalledTimes(1);
    expect(assignMock).toHaveBeenCalledTimes(1);
    expect(order).toEqual(["logout", "assign"]);
  });

  it("navega para a URL absoluta de / (origem atual)", async () => {
    const logout = vi.fn(async () => {});

    await logoutAndGoHome(logout);

    const target = assignMock.mock.calls[0][0] as URL;
    expect(target).toBeInstanceOf(URL);
    expect(target.href).toBe("http://localhost:3000/");
  });

  it("se logout rejeita, assign não é chamado e o erro sobe", async () => {
    const logout = vi.fn(async () => {
      throw new Error("falha de rede");
    });

    await expect(logoutAndGoHome(logout)).rejects.toThrow("falha de rede");
    expect(assignMock).not.toHaveBeenCalled();
  });
});
