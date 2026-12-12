import { describe, expect, it, vi, beforeEach } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { PushToggle } from "@/components/push-toggle";

/** Spec 0020: botão de avisos no aparelho em `/notificacoes` (`lib/push` mockado). */

const getPushState = vi.fn();
const enablePush = vi.fn();
const disablePush = vi.fn();
const syncPushSubscription = vi.fn();

vi.mock("@/lib/push", () => ({
  getPushState: () => getPushState(),
  enablePush: () => enablePush(),
  disablePush: () => disablePush(),
  syncPushSubscription: () => syncPushSubscription(),
}));

describe("PushToggle", () => {
  beforeEach(() => {
    getPushState.mockReset();
    enablePush.mockReset();
    disablePush.mockReset();
    syncPushSubscription.mockReset().mockResolvedValue(undefined);
  });

  it("não pede permissão ao abrir; só no clique", async () => {
    getPushState.mockResolvedValue("disabled");
    render(<PushToggle />);

    const button = await screen.findByRole("button", {
      name: "Ativar avisos neste aparelho",
    });
    expect(enablePush).not.toHaveBeenCalled();

    enablePush.mockResolvedValue("enabled");
    fireEvent.click(button);

    expect(
      await screen.findByRole("button", {
        name: "Desativar avisos neste aparelho",
      }),
    ).toBeTruthy();
  });

  it("ativo: renova a assinatura ao abrir e desativa no clique", async () => {
    getPushState.mockResolvedValue("enabled");
    disablePush.mockResolvedValue(undefined);
    render(<PushToggle />);

    fireEvent.click(
      await screen.findByRole("button", {
        name: "Desativar avisos neste aparelho",
      }),
    );

    await waitFor(() => expect(disablePush).toHaveBeenCalled());
    expect(syncPushSubscription).toHaveBeenCalled();
    expect(
      await screen.findByRole("button", {
        name: "Ativar avisos neste aparelho",
      }),
    ).toBeTruthy();
  });

  it("bloqueado e sem suporte mostram orientação, sem botão", async () => {
    getPushState.mockResolvedValue("denied");
    const { unmount } = render(<PushToggle />);
    expect(await screen.findByText(/bloqueados neste navegador/)).toBeTruthy();
    expect(screen.queryByRole("button")).toBeNull();
    unmount();

    getPushState.mockResolvedValue("unsupported");
    render(<PushToggle />);
    expect(await screen.findByText(/não suporta avisos/)).toBeTruthy();
  });

  it("falha ao ativar mostra erro e mantém o botão", async () => {
    getPushState.mockResolvedValue("disabled");
    enablePush.mockResolvedValue("error");
    render(<PushToggle />);

    fireEvent.click(
      await screen.findByRole("button", {
        name: "Ativar avisos neste aparelho",
      }),
    );

    expect(await screen.findByRole("alert")).toBeTruthy();
    expect(
      screen.getByRole("button", { name: "Ativar avisos neste aparelho" }),
    ).toBeTruthy();
  });

  it("negado no prompt passa para bloqueado", async () => {
    getPushState.mockResolvedValue("disabled");
    enablePush.mockResolvedValue("denied");
    render(<PushToggle />);

    fireEvent.click(
      await screen.findByRole("button", {
        name: "Ativar avisos neste aparelho",
      }),
    );

    expect(await screen.findByText(/bloqueados neste navegador/)).toBeTruthy();
  });
});
