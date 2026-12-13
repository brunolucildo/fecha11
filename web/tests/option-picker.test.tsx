import { useState } from "react";
import { describe, expect, it } from "vitest";
import { fireEvent, render, screen } from "@testing-library/react";
import { OptionPicker } from "@/components/ui/option-picker";

const OPTIONS = [
  { value: "RJ", label: "RJ — Rio de Janeiro" },
  { value: "SP", label: "SP — São Paulo" },
  { value: "TO", label: "TO — Tocantins" },
];

function Harness() {
  const [value, setValue] = useState("");
  return (
    <>
      <label htmlFor="uf">UF</label>
      <OptionPicker
        id="uf"
        value={value}
        onValueChange={setValue}
        options={OPTIONS}
        placeholder="Selecione a UF"
        testId="uf"
      />
    </>
  );
}

describe("OptionPicker", () => {
  it("mostra o placeholder, abre a lista, escolhe e fecha", () => {
    render(<Harness />);
    const trigger = screen.getByRole("combobox", { name: "UF" });
    expect(trigger).toHaveTextContent("Selecione a UF");
    expect(trigger).toHaveAttribute("aria-expanded", "false");

    fireEvent.click(trigger);
    expect(screen.getByRole("listbox")).toBeInTheDocument();
    expect(screen.getAllByRole("option")).toHaveLength(3);

    fireEvent.click(screen.getByTestId("uf-option-SP"));
    expect(screen.queryByRole("listbox")).toBeNull();
    expect(trigger).toHaveTextContent("SP — São Paulo");
    expect(trigger).toHaveAttribute("data-value", "SP");
  });

  it("setas movem o foco e a opção selecionada fica marcada", () => {
    render(<Harness />);
    fireEvent.click(screen.getByTestId("uf"));
    const options = screen.getAllByRole("option");
    options[0].focus();
    fireEvent.keyDown(options[0], { key: "ArrowDown" });
    expect(options[1]).toHaveFocus();
    fireEvent.keyDown(options[1], { key: "t" });
    expect(options[2]).toHaveFocus();
    fireEvent.click(options[2]);
    fireEvent.click(screen.getByTestId("uf"));
    expect(screen.getByTestId("uf-option-TO")).toHaveAttribute(
      "aria-selected",
      "true",
    );
  });
});
