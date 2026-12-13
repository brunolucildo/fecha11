import { describe, expect, it } from "vitest";
import { fireEvent, render, screen } from "@testing-library/react";
import { FormField } from "@/components/auth-kit";

describe("campo de senha com exibir/ocultar", () => {
  it("começa oculto, alterna para texto e volta, mantendo o valor", () => {
    render(
      <FormField
        id="password"
        label="Senha"
        type="password"
        defaultValue="Senha@123"
      />,
    );

    const input = screen.getByLabelText("Senha", { exact: true });
    expect(input).toHaveAttribute("type", "password");

    const toggle = screen.getByRole("button", { name: "Exibir caracteres" });
    expect(toggle).toHaveAttribute("aria-pressed", "false");

    fireEvent.click(toggle);
    expect(input).toHaveAttribute("type", "text");
    expect(input).toHaveValue("Senha@123");
    expect(
      screen.getByRole("button", { name: "Ocultar caracteres" }),
    ).toHaveAttribute("aria-pressed", "true");

    fireEvent.click(screen.getByRole("button", { name: "Ocultar caracteres" }));
    expect(input).toHaveAttribute("type", "password");
  });

  it("campos que não são senha não ganham o botão", () => {
    render(<FormField id="email" label="E-mail" type="email" />);
    expect(screen.queryByRole("button")).toBeNull();
  });
});
