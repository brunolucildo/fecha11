import { describe, expect, it } from "vitest";
import {
  formatNotificationDate,
  formatUnreadBadge,
  isInternalLink,
} from "@/lib/notifications";

/** Unidades puras de `lib/notifications.ts` (spec 0018, Fatia 4). */

describe("isInternalLink", () => {
  it.each([["/matches/abc"], ["/notificacoes"], ["/"]])(
    "aceita link relativo interno %s",
    (link) => {
      expect(isInternalLink(link)).toBe(true);
    },
  );

  it.each([
    ["//evil.example/x"],
    ["http://evil.example/x"],
    ["https://evil.example/x"],
    ["javascript:alert(1)"],
    ["matches/abc"],
    [""],
    [null],
  ])("rejeita %s", (link) => {
    expect(isInternalLink(link)).toBe(false);
  });
});

describe("formatUnreadBadge", () => {
  it("mostra o número exato até 99", () => {
    expect(formatUnreadBadge(0)).toBe("0");
    expect(formatUnreadBadge(1)).toBe("1");
    expect(formatUnreadBadge(99)).toBe("99");
  });

  it("mostra '99+' acima de 99", () => {
    expect(formatUnreadBadge(100)).toBe("99+");
    expect(formatUnreadBadge(5000)).toBe("99+");
  });
});

describe("formatNotificationDate", () => {
  const now = Date.parse("2026-12-11T12:00:00.000Z");

  it("menos de 1 minuto: 'agora'", () => {
    expect(
      formatNotificationDate(new Date(now - 30_000).toISOString(), now),
    ).toBe("agora");
  });

  it("menos de 1 hora: minutos", () => {
    expect(
      formatNotificationDate(new Date(now - 5 * 60_000).toISOString(), now),
    ).toBe("há 5 min");
  });

  it("menos de 24 horas: horas", () => {
    expect(
      formatNotificationDate(new Date(now - 3 * 3_600_000).toISOString(), now),
    ).toBe("há 3 h");
  });

  it("mais antigo: data e hora em America/Sao_Paulo", () => {
    // 2026-12-01T12:00Z = 01/12 às 09:00 em São Paulo (UTC-3).
    expect(formatNotificationDate("2026-12-01T12:00:00.000Z", now)).toBe(
      "01/12 às 09:00",
    );
  });

  it("data inválida devolve string vazia", () => {
    expect(formatNotificationDate("nao-e-data", now)).toBe("");
  });
});
