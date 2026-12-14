import { describe, expect, it } from "vitest";
import { fireEvent, render, screen } from "@testing-library/react";
import { UserAvatar } from "@/components/ui/user-avatar";

/** Spec 0034, R10: avatar com foto, iniciais e fallback quando a imagem falha. */

const URL_A = "https://cdn.example.com/avatars/abc123.jpg";

describe("UserAvatar", () => {
  it("mostra a foto decorativa, sem referrer, quando há photoUrl", () => {
    render(<UserAvatar photoUrl={URL_A} name="Maria Souza" data-testid="av" />);
    const img = screen.getByTestId("av");
    expect(img).toHaveAttribute("src", URL_A);
    expect(img).toHaveAttribute("alt", "");
    expect(img).toHaveAttribute("referrerpolicy", "no-referrer");
    expect(screen.queryByText("MS")).not.toBeInTheDocument();
  });

  it("usa o alt informado como nome acessível", () => {
    render(<UserAvatar photoUrl={URL_A} alt="Sua foto de perfil" />);
    expect(screen.getByAltText("Sua foto de perfil")).toBeInTheDocument();
  });

  it("sem photoUrl mostra as iniciais do nome", () => {
    render(<UserAvatar photoUrl={null} name="Maria Souza" />);
    expect(screen.getByText("MS")).toBeInTheDocument();
    expect(screen.queryByRole("img")).not.toBeInTheDocument();
  });

  it("se a imagem falhar ao carregar, volta às iniciais", () => {
    render(<UserAvatar photoUrl={URL_A} name="Maria Souza" data-testid="av" />);
    fireEvent.error(screen.getByTestId("av"));
    expect(screen.queryByTestId("av")).not.toBeInTheDocument();
    expect(screen.getByText("MS")).toBeInTheDocument();
  });

  it("usa o fallback informado no lugar das iniciais", () => {
    render(
      <UserAvatar
        photoUrl={null}
        fallback={<span data-testid="fb">ícone</span>}
      />,
    );
    expect(screen.getByTestId("fb")).toBeInTheDocument();
  });
});
