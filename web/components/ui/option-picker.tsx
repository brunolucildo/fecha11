"use client";

import * as React from "react";
import { Check, ChevronDown } from "lucide-react";
import { Popover } from "radix-ui";
import { cn } from "@/lib/utils";

export type PickerOption = { value: string; label: string };

/**
 * Seletor para listas longas (UF, por exemplo). O `<select>` nativo abre uma
 * lista do tamanho do sistema que pode ser cortada pela borda da tela ou
 * coberta pelas barras fixas; aqui a lista é um popover que **mede o espaço
 * disponível** (colisão com a janela), rola por dentro e fica acima das barras.
 *
 * Teclado: Enter/Espaço/seta abre; setas e Home/End movem; letra salta para a
 * próxima opção que começa com ela; Esc fecha e devolve o foco ao botão.
 * Cada opção tem `data-testid="{testId}-option-{value}"`.
 */
export function OptionPicker({
  id,
  value,
  onValueChange,
  options,
  placeholder,
  testId,
  className,
  invalid,
  required,
  disabled,
  "aria-label": ariaLabel,
}: {
  id?: string;
  value: string;
  onValueChange: (value: string) => void;
  options: PickerOption[];
  placeholder: string;
  testId?: string;
  className?: string;
  invalid?: boolean;
  required?: boolean;
  disabled?: boolean;
  "aria-label"?: string;
}) {
  const [open, setOpen] = React.useState(false);
  const listRef = React.useRef<HTMLDivElement>(null);
  const listId = React.useId();
  const selected = options.find((option) => option.value === value);

  function optionButtons(): HTMLButtonElement[] {
    return Array.from(
      listRef.current?.querySelectorAll<HTMLButtonElement>('[role="option"]') ??
        [],
    );
  }

  function handleKeyDown(event: React.KeyboardEvent<HTMLDivElement>) {
    const buttons = optionButtons();
    const index = buttons.findIndex((b) => b === document.activeElement);
    let next = -1;
    if (event.key === "ArrowDown")
      next = Math.min(buttons.length - 1, index + 1);
    else if (event.key === "ArrowUp") next = Math.max(0, index - 1);
    else if (event.key === "Home") next = 0;
    else if (event.key === "End") next = buttons.length - 1;
    else if (event.key.length === 1 && /\S/.test(event.key)) {
      const letter = event.key.toLowerCase();
      const ordered = [
        ...buttons.slice(index + 1),
        ...buttons.slice(0, index + 1),
      ];
      const match = ordered.find((b) =>
        (b.textContent ?? "").trim().toLowerCase().startsWith(letter),
      );
      if (match) {
        event.preventDefault();
        match.focus();
      }
      return;
    } else {
      return;
    }
    event.preventDefault();
    buttons[next]?.focus();
  }

  return (
    <Popover.Root open={open} onOpenChange={setOpen}>
      <Popover.Trigger asChild>
        <button
          id={id}
          type="button"
          role="combobox"
          aria-expanded={open}
          aria-controls={listId}
          aria-haspopup="listbox"
          aria-invalid={invalid || undefined}
          aria-required={required || undefined}
          aria-label={ariaLabel}
          disabled={disabled}
          data-testid={testId}
          data-value={value}
          className={cn(
            "flex h-12 w-full min-w-0 items-center justify-between gap-2 rounded-xl border border-border bg-surface px-4 py-2 text-left text-base text-foreground transition-[border-color,box-shadow,background-color] duration-150 outline-none hover:border-muted-foreground/50 focus-visible:border-ring focus-visible:bg-background focus-visible:ring-3 focus-visible:ring-ring/40 disabled:pointer-events-none disabled:opacity-50 aria-invalid:border-destructive aria-invalid:ring-3 aria-invalid:ring-destructive/20",
            className,
          )}
        >
          <span
            className={cn("truncate", !selected && "text-muted-foreground")}
          >
            {selected ? selected.label : placeholder}
          </span>
          <ChevronDown
            aria-hidden="true"
            className={cn(
              "size-5 shrink-0 text-muted-foreground transition-transform duration-150",
              open && "rotate-180",
            )}
          />
        </button>
      </Popover.Trigger>
      <Popover.Portal>
        <Popover.Content
          align="start"
          side="bottom"
          sideOffset={6}
          collisionPadding={12}
          onOpenAutoFocus={(event) => {
            event.preventDefault();
            const buttons = optionButtons();
            (
              buttons.find((b) => b.dataset.value === value) ?? buttons[0]
            )?.focus();
          }}
          className="z-50 w-(--radix-popover-trigger-width) min-w-56 overflow-hidden rounded-2xl border border-border bg-popover text-popover-foreground shadow-lift outline-none"
        >
          <div
            ref={listRef}
            id={listId}
            role="listbox"
            aria-label={ariaLabel ?? placeholder}
            onKeyDown={handleKeyDown}
            className="max-h-[min(20rem,var(--radix-popover-content-available-height))] overflow-y-auto overscroll-contain p-1.5"
          >
            {options.map((option) => {
              const isSelected = option.value === value;
              return (
                <button
                  key={option.value}
                  type="button"
                  role="option"
                  aria-selected={isSelected}
                  data-value={option.value}
                  data-testid={
                    testId ? `${testId}-option-${option.value}` : undefined
                  }
                  onClick={() => {
                    onValueChange(option.value);
                    setOpen(false);
                  }}
                  className={cn(
                    "flex min-h-11 w-full items-center justify-between gap-2 rounded-xl px-3 text-left text-[15px] outline-none transition-colors hover:bg-muted focus-visible:bg-muted",
                    isSelected && "font-semibold text-primary",
                  )}
                >
                  <span>{option.label}</span>
                  {isSelected && (
                    <Check aria-hidden="true" className="size-4" />
                  )}
                </button>
              );
            })}
          </div>
        </Popover.Content>
      </Popover.Portal>
    </Popover.Root>
  );
}
