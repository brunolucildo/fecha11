"use client";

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
  "h-8 w-full min-w-0 rounded-lg border border-input bg-transparent px-2.5 py-1 text-base transition-colors outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 disabled:pointer-events-none disabled:cursor-not-allowed disabled:opacity-50 aria-invalid:border-destructive aria-invalid:ring-3 aria-invalid:ring-destructive/20 md:text-sm dark:bg-input/30";

const textareaClassName =
  "w-full min-w-0 rounded-lg border border-input bg-transparent px-2.5 py-2 text-base transition-colors outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 disabled:pointer-events-none disabled:cursor-not-allowed disabled:opacity-50 aria-invalid:border-destructive aria-invalid:ring-3 aria-invalid:ring-destructive/20 md:text-sm dark:bg-input/30";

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
      className="text-sm font-medium text-[var(--color-danger)]"
    >
      {message}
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
    <fieldset className="flex flex-col gap-4">
      <legend className="text-sm font-semibold uppercase tracking-wide text-muted-foreground">
        Informações básicas
      </legend>

      <div className="flex flex-col gap-1.5">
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

      <div className="flex flex-col gap-1.5">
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

      <div className="grid gap-4 sm:grid-cols-2">
        <div className="flex flex-col gap-1.5">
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

        <div className="flex flex-col gap-1.5">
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

      <div className="grid gap-4 sm:grid-cols-2">
        <div className="flex flex-col gap-1.5">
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

        <div className="flex flex-col gap-1.5">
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
    </fieldset>
  );
}

export function MatchPricingFieldset({
  values,
  fieldErrors,
  onChange,
  testIdPrefix,
}: SectionProps) {
  return (
    <fieldset className="flex flex-col gap-4">
      <legend className="text-sm font-semibold uppercase tracking-wide text-muted-foreground">
        Preço e aprovação
      </legend>

      <div className="flex items-center gap-2">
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
          className="h-4 w-4 rounded border-input accent-[var(--color-accent)]"
        />
        <Label htmlFor="isFree">Partida gratuita</Label>
      </div>

      <div className="flex flex-col gap-1.5">
        <Label htmlFor="pricePerParticipant">Preço por participante (R$)</Label>
        <Input
          id="pricePerParticipant"
          name="pricePerParticipant"
          type="number"
          step="0.01"
          min="0.01"
          max="100000"
          disabled={values.isFree}
          required={!values.isFree}
          aria-invalid={Boolean(fieldErrors.pricePerParticipant)}
          value={values.pricePerParticipant}
          onChange={(event) =>
            onChange({ pricePerParticipant: event.target.value })
          }
          data-testid={`${testIdPrefix}-price-input`}
        />
        <FieldError
          testId={`${testIdPrefix}-price-error`}
          message={fieldErrors.pricePerParticipant}
        />
      </div>

      <div className="flex flex-col gap-1.5">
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

      <div className="flex flex-col gap-1.5">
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
    </fieldset>
  );
}

export function MatchAddressFieldset({
  values,
  fieldErrors,
  onChange,
  testIdPrefix,
}: SectionProps) {
  return (
    <fieldset className="flex flex-col gap-4">
      <legend className="text-sm font-semibold uppercase tracking-wide text-muted-foreground">
        Endereço
      </legend>

      <div className="flex flex-col gap-1.5">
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

      <div className="grid gap-4 sm:grid-cols-2">
        <div className="flex flex-col gap-1.5">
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

        <div className="flex flex-col gap-1.5">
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

      <div className="grid gap-4 sm:grid-cols-2">
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="addressState">UF</Label>
          <select
            id="addressState"
            name="addressState"
            required
            aria-invalid={Boolean(fieldErrors.addressState)}
            value={values.addressState}
            onChange={(event) => onChange({ addressState: event.target.value })}
            data-testid={`${testIdPrefix}-address-state-select`}
            className={selectClassName}
          >
            <option value="" disabled>
              Selecione a UF
            </option>
            {BRAZILIAN_STATES.map(([code, name]) => (
              <option key={code} value={code}>
                {code} — {name}
              </option>
            ))}
          </select>
          <FieldError
            testId={`${testIdPrefix}-address-state-error`}
            message={fieldErrors.addressState}
          />
        </div>

        <div className="flex flex-col gap-1.5">
          <Label htmlFor="addressZipCode">CEP</Label>
          <Input
            id="addressZipCode"
            name="addressZipCode"
            type="text"
            inputMode="numeric"
            required
            maxLength={9}
            placeholder="00000000"
            aria-invalid={Boolean(fieldErrors.addressZipCode)}
            value={values.addressZipCode}
            onChange={(event) =>
              onChange({ addressZipCode: event.target.value })
            }
            data-testid={`${testIdPrefix}-address-zip-code-input`}
          />
          <FieldError
            testId={`${testIdPrefix}-address-zip-code-error`}
            message={fieldErrors.addressZipCode}
          />
        </div>
      </div>
    </fieldset>
  );
}
