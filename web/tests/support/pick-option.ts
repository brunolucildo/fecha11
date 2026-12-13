import { fireEvent, screen } from "@testing-library/react";

/** Escolhe uma opção do `OptionPicker`: abre o seletor e clica na opção. */
export function pickOption(testId: string, value: string) {
  fireEvent.click(screen.getByTestId(testId));
  fireEvent.click(screen.getByTestId(`${testId}-option-${value}`));
}
