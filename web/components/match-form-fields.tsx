"use client";

import { formatPrice, priceFromTyped } from "@/lib/currency-mask";
import { OptionPicker } from "@/components/ui/option-picker";
import { CEP_STATUS_MESSAGES, useCepAutofill } from "@/lib/use-cep-autofill";
import { AlertCircle } from "lucide-react";
import {
  COMPETITION_LEVELS,
  SPORT_CATEGORIES,
} from "@/lib/match-reference-data";
import {
  APPROVAL_MODES,
  BRAZILIAN_STATES,
  type MatchFormFieldErrors,
  type MatchFormValues,
} from "@/lib/match-form";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";

/**
 * Blocos de campos do `Match` compartilhados entre a criação (spec 0006/0013)
 * e a edição da série (spec 0014). São fieldsets separados porque, na
 * criação, o bloco de data/capacidade fica entre "Preço e aprovação" e
 * "Endereço". `testIdPrefix` (ex. `criar-partida`) compõe os `data-testid`.
 */

export const selectClassName =
  "h-12 w-full min-w-0 rounded-xl border border-border bg-surface px-4 py-2 text-base text-foreground transition-[border-color,box-shadow,background-color] duration-150 outline-none hover:border-muted-foreground/50 focus-visible:border-ring focus-visible:bg-background focus-visible:ring-3 focus-visible:ring-ring/40 disabled:pointer-events-none disabled:cursor-not-allowed disabled:opacity-50 aria-invalid:border-destructive aria-invalid:ring-3 aria-invalid:ring-destructive/20";

export const textareaClassName =
  "w-full min-w-0 rounded-xl border border-border bg-surface px-4 py-3 text-base text-foreground transition-[border-color,box-shadow,background-color] duration-150 outline-none placeholder:text-muted-foreground hover:border-muted-foreground/50 focus-visible:border-ring focus-visible:bg-background focus-visible:ring-3 focus-visible:ring-ring/40 disabled:pointer-events-none disabled:cursor-not-allowed disabled:opacity-50 aria-invalid:border-destructive aria-invalid:ring-3 aria-invalid:ring-destructive/20";

/** Classe do bloco de campo (rótulo + controle + erro). */
export const fieldClassName = "flex flex-col gap-2";

/**
 * Seção do formulário: cartão com `fieldset`/`legend` (acessibilidade) e o
 * título no estilo das seções da marca.
 */
export function FormSection({
  legend,
  hint,
  disabled,
  children,
}: {
  legend: string;
  hint?: string;
  disabled?: boolean;
  children: React.ReactNode;
}) {
  return (
    <div className="rounded-xl border border-border bg-card p-5 text-card-foreground md:p-6">
      <fieldset disabled={disabled} className="flex min-w-0 flex-col gap-5">
        <legend className="headline mb-4 p-0 text-2xl">{legend}</legend>
        {hint && (
          <p className="-mt-2 text-sm leading-relaxed text-muted-foreground">
            {hint}
          </p>
        )}
        {children}
      </fieldset>
    </div>
  );
}

export function FieldError({
  testId,
  message,
}: {
  testId: string;
  message?: string;
}) {
  if (!message) {
    return null;
  }

  return (
    <p
      role="alert"
      data-testid={testId}
      className="flex items-start gap-1.5 text-sm font-medium text-danger"
    >
      <AlertCircle aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
      <span>{message}</span>
    </p>
  );
}

type SectionProps = {
  values: MatchFormValues;
  fieldErrors: MatchFormFieldErrors;
  onChange: (patch: Partial<MatchFormValues>) => void;
  testIdPrefix: string;
};

export function MatchBasicsFieldset({
  values,
  fieldErrors,
  onChange,
  testIdPrefix,
}: SectionProps) {
  return (
    <FormSection legend="Sobre a partida">
      <div className={fieldClassName}>
        <Label htmlFor="name">Nome da partida</Label>
        <Input
          id="name"
          name="name"
          type="text"
          required
          maxLength={100}
          aria-invalid={Boolean(fieldErrors.name)}
          value={values.name}
          onChange={(event) => onChange({ name: event.target.value })}
          data-testid={`${testIdPrefix}-name-input`}
        />
        <FieldError
          testId={`${testIdPrefix}-name-error`}
          message={fieldErrors.name}
        />
      </div>

      <div className={fieldClassName}>
        <Label htmlFor="description">Descrição (opcional)</Label>
        <textarea
          id="description"
          name="description"
          maxLength={2000}
          rows={3}
          aria-invalid={Boolean(fieldErrors.description)}
          value={values.description}
          onChange={(event) => onChange({ description: event.target.value })}
          data-testid={`${testIdPrefix}-description-textarea`}
          className={textareaClassName}
        />
        <FieldError
          testId={`${testIdPrefix}-description-error`}
          message={fieldErrors.description}
        />
      </div>

      <div className="grid gap-5 sm:grid-cols-2">
        <div className={fieldClassName}>
          <Label htmlFor="sportCategoryId">Categoria esportiva</Label>
          <select
            id="sportCategoryId"
            name="sportCategoryId"
            required
            aria-invalid={Boolean(fieldErrors.sportCategoryId)}
            value={values.sportCategoryId}
            onChange={(event) =>
              onChange({ sportCategoryId: event.target.value })
            }
            data-testid={`${testIdPrefix}-sport-category-select`}
            className={selectClassName}
          >
            <option value="" disabled>
              Selecione a categoria
            </option>
            {SPORT_CATEGORIES.map((category) => (
              <option key={category.id} value={category.id}>
                {category.label}
              </option>
            ))}
          </select>
          <FieldError
            testId={`${testIdPrefix}-sport-category-error`}
            message={fieldErrors.sportCategoryId}
          />
        </div>

        <div className={fieldClassName}>
          <Label htmlFor="competitionLevelId">Nível de competição</Label>
          <select
            id="competitionLevelId"
            name="competitionLevelId"
            required
            aria-invalid={Boolean(fieldErrors.competitionLevelId)}
            value={values.competitionLevelId}
            onChange={(event) =>
              onChange({ competitionLevelId: event.target.value })
            }
            data-testid={`${testIdPrefix}-competition-level-select`}
            className={selectClassName}
          >
            <option value="" disabled>
              Selecione o nível
            </option>
            {COMPETITION_LEVELS.map((level) => (
              <option key={level.id} value={level.id}>
                {level.label}
              </option>
            ))}
          </select>
          <FieldError
            testId={`${testIdPrefix}-competition-level-error`}
            message={fieldErrors.competitionLevelId}
          />
        </div>
      </div>

      <div className="grid gap-5 sm:grid-cols-2">
        <div className={fieldClassName}>
          <Label htmlFor="minAge">Idade mínima (opcional)</Label>
          <Input
            id="minAge"
            name="minAge"
            type="number"
            min={0}
            max={120}
            aria-invalid={Boolean(fieldErrors.minAge)}
            value={values.minAge}
            onChange={(event) => onChange({ minAge: event.target.value })}
            data-testid={`${testIdPrefix}-min-age-input`}
          />
          <FieldError
            testId={`${testIdPrefix}-min-age-error`}
            message={fieldErrors.minAge}
          />
        </div>

        <div className={fieldClassName}>
          <Label htmlFor="maxAge">Idade máxima (opcional)</Label>
          <Input
            id="maxAge"
            name="maxAge"
            type="number"
            min={0}
            max={120}
            aria-invalid={Boolean(fieldErrors.maxAge)}
            value={values.maxAge}
            onChange={(event) => onChange({ maxAge: event.target.value })}
            data-testid={`${testIdPrefix}-max-age-input`}
          />
          <FieldError
            testId={`${testIdPrefix}-max-age-error`}
            message={fieldErrors.maxAge}
          />
        </div>
      </div>
    </FormSection>
  );
}

export function MatchPricingFieldset({
  values,
  fieldErrors,
  onChange,
  testIdPrefix,
}: SectionProps) {
  return (
    <FormSection legend="Preço e aprovação">
      <div className="flex min-h-12 items-center gap-3 rounded-xl border border-border bg-surface px-4">
        <input
          id="isFree"
          name="isFree"
          type="checkbox"
          checked={values.isFree}
          onChange={(event) =>
            onChange(
              event.target.checked
                ? { isFree: true, pricePerParticipant: "" }
                : { isFree: false },
            )
          }
          data-testid={`${testIdPrefix}-is-free-checkbox`}
          className="size-5 rounded border-input accent-primary"
        />
        <Label htmlFor="isFree" className="flex-1 py-3">
          Partida gratuita
        </Label>
      </div>

      <div className={fieldClassName}>
        <Label htmlFor="pricePerParticipant">Preço por participante (R$)</Label>
        <Input
          id="pricePerParticipant"
          name="pricePerParticipant"
          type="text"
          inputMode="numeric"
          autoComplete="off"
          placeholder="R$ 0,00"
          maxLength={14}
          disabled={values.isFree}
          required={!values.isFree}
          aria-invalid={Boolean(fieldErrors.pricePerParticipant)}
          value={formatPrice(values.pricePerParticipant)}
          onChange={(event) =>
            onChange({
              pricePerParticipant: priceFromTyped(event.target.value),
            })
          }
          data-testid={`${testIdPrefix}-price-input`}
        />
        <FieldError
          testId={`${testIdPrefix}-price-error`}
          message={fieldErrors.pricePerParticipant}
        />
      </div>

      <div className={fieldClassName}>
        <Label htmlFor="approvalMode">Modo de aprovação</Label>
        <select
          id="approvalMode"
          name="approvalMode"
          required
          aria-invalid={Boolean(fieldErrors.approvalMode)}
          value={values.approvalMode}
          onChange={(event) => onChange({ approvalMode: event.target.value })}
          data-testid={`${testIdPrefix}-approval-mode-select`}
          className={selectClassName}
        >
          <option value="" disabled>
            Selecione o modo de aprovação
          </option>
          {APPROVAL_MODES.map((mode) => (
            <option key={mode.id} value={mode.id}>
              {mode.label}
            </option>
          ))}
        </select>
        <FieldError
          testId={`${testIdPrefix}-approval-mode-error`}
          message={fieldErrors.approvalMode}
        />
      </div>

      <div className={fieldClassName}>
        <Label htmlFor="additionalInstructions">
          Instruções adicionais (opcional)
        </Label>
        <textarea
          id="additionalInstructions"
          name="additionalInstructions"
          maxLength={500}
          rows={3}
          aria-invalid={Boolean(fieldErrors.additionalInstructions)}
          value={values.additionalInstructions}
          onChange={(event) =>
            onChange({ additionalInstructions: event.target.value })
          }
          data-testid={`${testIdPrefix}-additional-instructions-textarea`}
          className={textareaClassName}
        />
        <FieldError
          testId={`${testIdPrefix}-additional-instructions-error`}
          message={fieldErrors.additionalInstructions}
        />
      </div>
    </FormSection>
  );
}

export function MatchAddressFieldset({
  values,
  fieldErrors,
  onChange,
  testIdPrefix,
}: SectionProps) {
  const cep = useCepAutofill({
    values: {
      addressStreet: values.addressStreet,
      addressNeighborhood: values.addressNeighborhood,
      addressCity: values.addressCity,
      addressState: values.addressState,
    },
    fields: {
      street: "addressStreet",
      neighborhood: "addressNeighborhood",
      city: "addressCity",
      state: "addressState",
    },
    onFill: onChange,
  });

  return (
    <FormSection legend="Local">
      <div className={fieldClassName}>
        <Label htmlFor="addressZipCode">CEP</Label>
        <Input
          id="addressZipCode"
          name="addressZipCode"
          type="text"
          inputMode="numeric"
          autoComplete="postal-code"
          required
          maxLength={9}
          placeholder="00000-000"
          aria-invalid={Boolean(fieldErrors.addressZipCode)}
          aria-describedby="addressZipCode-status"
          value={values.addressZipCode}
          onChange={(event) =>
            onChange({ addressZipCode: cep.onZipChange(event.target.value) })
          }
          data-testid={`${testIdPrefix}-address-zip-code-input`}
        />
        <p
          id="addressZipCode-status"
          role="status"
          data-testid={`${testIdPrefix}-address-cep-status`}
          className="min-h-5 text-sm text-muted-foreground empty:hidden"
        >
          {CEP_STATUS_MESSAGES[cep.status]}
        </p>
        <FieldError
          testId={`${testIdPrefix}-address-zip-code-error`}
          message={fieldErrors.addressZipCode}
        />
      </div>

      <div className={fieldClassName}>
        <Label htmlFor="addressStreet">Rua e número</Label>
        <Input
          id="addressStreet"
          name="addressStreet"
          type="text"
          required
          maxLength={200}
          aria-invalid={Boolean(fieldErrors.addressStreet)}
          value={values.addressStreet}
          onChange={(event) => onChange({ addressStreet: event.target.value })}
          data-testid={`${testIdPrefix}-address-street-input`}
        />
        <FieldError
          testId={`${testIdPrefix}-address-street-error`}
          message={fieldErrors.addressStreet}
        />
      </div>

      <div className="grid gap-5 sm:grid-cols-2">
        <div className={fieldClassName}>
          <Label htmlFor="addressNeighborhood">Bairro</Label>
          <Input
            id="addressNeighborhood"
            name="addressNeighborhood"
            type="text"
            required
            maxLength={100}
            aria-invalid={Boolean(fieldErrors.addressNeighborhood)}
            value={values.addressNeighborhood}
            onChange={(event) =>
              onChange({ addressNeighborhood: event.target.value })
            }
            data-testid={`${testIdPrefix}-address-neighborhood-input`}
          />
          <FieldError
            testId={`${testIdPrefix}-address-neighborhood-error`}
            message={fieldErrors.addressNeighborhood}
          />
        </div>

        <div className={fieldClassName}>
          <Label htmlFor="addressCity">Cidade</Label>
          <Input
            id="addressCity"
            name="addressCity"
            type="text"
            required
            maxLength={100}
            aria-invalid={Boolean(fieldErrors.addressCity)}
            value={values.addressCity}
            onChange={(event) => onChange({ addressCity: event.target.value })}
            data-testid={`${testIdPrefix}-address-city-input`}
          />
          <FieldError
            testId={`${testIdPrefix}-address-city-error`}
            message={fieldErrors.addressCity}
          />
        </div>
      </div>

      <div className="grid gap-5 sm:grid-cols-2">
        <div className={fieldClassName}>
          <Label htmlFor="addressState">UF</Label>
          <OptionPicker
            id="addressState"
            required
            invalid={Boolean(fieldErrors.addressState)}
            value={values.addressState}
            onValueChange={(code) => onChange({ addressState: code })}
            options={BRAZILIAN_STATES.map(([code, name]) => ({
              value: code,
              label: `${code} — ${name}`,
            }))}
            placeholder="Selecione a UF"
            testId={`${testIdPrefix}-address-state-select`}
          />
          <FieldError
            testId={`${testIdPrefix}-address-state-error`}
            message={fieldErrors.addressState}
          />
        </div>
      </div>
    </FormSection>
  );
}
