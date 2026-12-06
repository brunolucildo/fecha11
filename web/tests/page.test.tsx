import { describe, expect, it } from "vitest";
import { render, screen } from "@testing-library/react";
import Home from "@/app/page";

describe("Home", () => {
  it("renders the Fecha11 placeholder", () => {
    render(<Home />);

    expect(
      screen.getByRole("heading", { name: "Fecha11" }),
    ).toBeInTheDocument();
    expect(
      screen.getByText("Faltou jogador? A gente fecha o time."),
    ).toBeInTheDocument();
  });
});
