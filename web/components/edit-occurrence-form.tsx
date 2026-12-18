"use client";

import { useRef, useState, type FormEvent } from "react";
import Link from "next/link";
import { apiFetch } from "@/lib/session";
import { readProblem } from "@/lib/api-error";
import { extractFieldErrors } from "@/lib/match-form";
import {
  openSlotsText,
  parseWholeNumber,
  PREFILLED_SLOTS_HELP,
  validatePrefilledSlots,
} from "@/lib/prefilled-slots";
import { isoToSaoPauloInput, saoPauloInputToIso } from "@/lib/match-schedule";
import type { EditableMatchDetails } from "@/lib/match-series-edit";
import {
  computeEndFromInstant,
  durationBetween,
  durationOptionsWith,
} from "@/lib/match-duration";
import {
  FieldError,
  FormSection,
  selectClassName,
} from "@/components/match-form-fields";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";

/**
 * Aba "Esta data" da edição (spec 0014, Fatia 3c): `PATCH
 * /api/v1/matches/{id}/occurrences/{occId}` com início, término, capacidade e
 * mínimo (os quatro obrigatórios; nada além disso muda, nem outra data).
 * O formulário pede data, hora de início e duração (como na criação, spec
 * 0035); o término é calculado. Horários lidos/escritos em Brasília
 * (`lib/match-schedule.ts`).
 */

type OccurrenceFields = {
  startDate: string;
  startTime: string;
  durationMinutes: string;
  totalCapacity: string;
  minimumPlayers: string;
  prefilledSlots: string;
};

type ErrorFieldName =
  "startsAt" | "endsAt" | "totalCapacity" | "minimumPlayers" | "prefilledSlots";

type OccurrenceFieldErrors = Partial<Record<ErrorFieldName, string>>;

const FIELD_NAMES: readonly ErrorFieldName[] = [
  "startsAt",
  "endsAt",
  "totalCapacity",
  "minimumPlayers",
  "prefilledSlots",
];

const GENERIC_ERROR = "Não deu pra salvar agora. Tente de novo.";
const VALIDATION_ERROR = "Confira os campos destacados e tente de novo.";

function buildConflictMessage(
  code: string | null,
  detail: string | null = null,
): string {
  switch (code) {
    case "capacity-below-confirmed":
      return (
        detail ??
        "A capacidade não pode ser menor que o número de jogadores já confirmados."
      );
    case "match-frozen":
      return "Já há jogadores confirmados: só a capacidade pode mudar.";
    case "occurrence-already-started":
      return "Essa data já começou e não pode mais ser editada.";
    case "occurrence-cancelled":
      return "Essa data foi cancelada e não pode ser editada.";
    case "match-cancelled":
      return "Essa partida foi cancelada e não pode ser editada.";
    default:
      return "Essa data mudou enquanto você editava. Volte à partida e tente de novo.";
  }
}

export function EditOccurrenceForm({
  match,
  detailsHref,
  isSingle,
  onUnauthorized,
}: {
  match: EditableMatchDetails;
  detailsHref: string;
  isSingle: boolean;
  onUnauthorized: () => void;
}) {
  const initialPrefilledSlots = String(match.prefilledSlots ?? 1);
  const savedStart = isoToSaoPauloInput(match.startsAt);
  const savedDuration = durationBetween(
    savedStart,
    isoToSaoPauloInput(match.endsAt),
  );
  const initialFields: OccurrenceFields = {
    startDate: savedStart.slice(0, 10),
    startTime: savedStart.slice(11, 16),
    // Término salvo inválido (0): seletor vazio, sem assumir uma duração.
    durationMinutes: savedDuration > 0 ? String(savedDuration) : "",
    totalCapacity: String(match.totalCapacity),
    minimumPlayers: String(match.minimumPlayers),
    prefilledSlots: initialPrefilledSlots,
  };
  const [fields, setFields] = useState<OccurrenceFields>(initialFields);
  const dirty = JSON.stringify(fields) !== JSON.stringify(initialFields);
  const currentStartIso = saoPauloInputToIso(
    `${fields.startDate}T${fields.startTime}`,
  );
  const computedEnd = computeEndFromInstant(
    currentStartIso,
    fields.durationMinutes,
  );
  const durationOptions = durationOptionsWith(
    Number(initialFields.durationMinutes),
  );
  const [fieldErrors, setFieldErrors] = useState<OccurrenceFieldErrors>({});
  const [message, setMessage] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const submittingRef = useRef(false);
  const resultRef = useRef<HTMLDivElement>(null);

  const [loadedAt] = useState(() => Date.now());
  const blocked =
    match.occurrenceStatus === "Cancelled"
      ? "Essa data foi cancelada e não pode ser editada."
      : new Date(match.startsAt).getTime() <= loadedAt
        ? "Essa data já começou e não pode mais ser editada."
        : null;

  function update(patch: Partial<OccurrenceFields>) {
    setFields((previous) => ({ ...previous, ...patch }));
  }

  function showFailure(text: string, errors: OccurrenceFieldErrors = {}) {
    setFieldErrors(errors);
    setMessage(text);
    queueMicrotask(() => resultRef.current?.focus());
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (submittingRef.current || blocked !== null) {
      return;
    }

    const scheduleUnchanged =
      fields.durationMinutes !== "" &&
      fields.startDate === initialFields.startDate &&
      fields.startTime === initialFields.startTime &&
      fields.durationMinutes === initialFields.durationMinutes;
    // Sem mexer em data, hora e duração, reenvia o par salvo exatamente.
    const startsAtIso = scheduleUnchanged ? match.startsAt : currentStartIso;
    const endsAtIso = scheduleUnchanged
      ? match.endsAt
      : (computedEnd?.endsAtIso ?? null);
    if (startsAtIso === null || endsAtIso === null) {
      showFailure(VALIDATION_ERROR, {
        ...(startsAtIso === null && {
          startsAt: "Informe a data e a hora de início.",
        }),
        ...(startsAtIso !== null && {
          endsAt: "Informe a duração da partida.",
        }),
      });
      return;
    }

    const prefilledError = validatePrefilledSlots(
      fields.prefilledSlots,
      parseWholeNumber(fields.totalCapacity),
    );
    if (prefilledError !== null) {
      showFailure(VALIDATION_ERROR, { prefilledSlots: prefilledError });
      return;
    }

    submittingRef.current = true;
    setSubmitting(true);
    setSaved(false);
    setMessage(null);
    setFieldErrors({});

    try {
      const response = await apiFetch(
        `/api/v1/matches/${encodeURIComponent(match.matchId)}/occurrences/${encodeURIComponent(match.occurrenceId)}`,
        {
          method: "PATCH",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            startsAt: startsAtIso,
            endsAt: endsAtIso,
            totalCapacity: Number(fields.totalCapacity),
            minimumPlayers: Number(fields.minimumPlayers),
            ...(fields.prefilledSlots.trim() !== "" &&
              fields.prefilledSlots !== initialPrefilledSlots && {
                prefilledSlots: Number(fields.prefilledSlots),
              }),
          }),
        },
      );

      if (response.status === 401) {
        onUnauthorized();
        return;
      }

      if (response.ok) {
        setSaved(true);
        queueMicrotask(() => resultRef.current?.focus());
        return;
      }

      const problem = await readProblem(response);

      if (response.status === 400) {
        const extracted = extractFieldErrors(
          problem.errors,
          FIELD_NAMES,
          VALIDATION_ERROR,
        );
        showFailure(
          extracted.general[0] ?? VALIDATION_ERROR,
          extracted.fieldErrors,
        );
        return;
      }
      if (response.status === 403) {
        showFailure(
          problem.code === "not-organizer"
            ? "Só quem organiza a partida pode editar."
            : "Confirme seu e-mail para editar a partida.",
        );
        return;
      }
      if (response.status === 404) {
        showFailure("Partida ou data não encontrada.");
        return;
      }
      if (response.status === 409) {
        if (problem.code === "prefilled-slots-exceed-capacity") {
          showFailure(VALIDATION_ERROR, {
            prefilledSlots:
              problem.maxPrefilledSlots !== null
                ? `O máximo agora é ${problem.maxPrefilledSlots}, porque já há jogadores confirmados pela plataforma.`
                : "Esse valor passa da capacidade, porque já há jogadores confirmados pela plataforma.",
          });
          return;
        }
        showFailure(buildConflictMessage(problem.code, problem.detail));
        return;
      }
      if (response.status === 429) {
        showFailure(
          "Muitas tentativas em sequência. Aguarde um instante e tente de novo.",
        );
        return;
      }
      showFailure(GENERIC_ERROR);
    } catch {
      showFailure(GENERIC_ERROR);
    } finally {
      submittingRef.current = false;
      setSubmitting(false);
    }
  }

  return (
    <form
      onSubmit={(event) => void handleSubmit(event)}
      data-testid="editar-partida-occurrence-form"
      className="flex flex-col gap-6"
    >
      <FormSection
        legend={isSingle ? "Data e capacidade" : "Esta data"}
        disabled={blocked !== null || saved}
      >
        {!isSingle && (
          <p className="text-sm text-muted-foreground">
            Só esta data muda. Nome, preço, endereço e o resto ficam na aba
            &quot;Toda a série&quot;.
          </p>
        )}

        {match.confirmedCount > 1 && (
          <p
            data-testid="editar-partida-confirmed-notice"
            className="rounded-xl bg-warning-bg px-4 py-3 text-sm font-medium text-warning"
          >
            Já há jogadores confirmados: só a capacidade pode mudar
            {match.confirmedCount === 2
              ? " (1 confirmado além de você)."
              : ` (${match.confirmedCount - 1} confirmados além de você).`}
          </p>
        )}

        <div className="grid gap-5 sm:grid-cols-3">
          <div className="flex flex-col gap-2">
            <Label htmlFor="occurrenceStartDate">Data</Label>
            <Input
              id="occurrenceStartDate"
              name="startDate"
              type="date"
              required
              aria-invalid={Boolean(fieldErrors.startsAt)}
              value={fields.startDate}
              onChange={(event) => update({ startDate: event.target.value })}
              data-testid="editar-partida-start-date-input"
            />
          </div>

          <div className="flex flex-col gap-2">
            <Label htmlFor="occurrenceStartTime">Hora de início</Label>
            <Input
              id="occurrenceStartTime"
              name="startTime"
              type="time"
              required
              aria-invalid={Boolean(fieldErrors.startsAt)}
              value={fields.startTime}
              onChange={(event) => update({ startTime: event.target.value })}
              data-testid="editar-partida-occurrence-start-time-input"
            />
          </div>

          <div className="flex flex-col gap-2">
            <Label htmlFor="occurrenceDuration">Duração (h:mm)</Label>
            <select
              id="occurrenceDuration"
              name="durationMinutes"
              aria-invalid={Boolean(fieldErrors.endsAt)}
              value={fields.durationMinutes}
              onChange={(event) =>
                update({ durationMinutes: event.target.value })
              }
              data-testid="editar-partida-occurrence-duration-select"
              className={selectClassName}
            >
              {fields.durationMinutes === "" && (
                <option value="" disabled>
                  Selecione
                </option>
              )}
              {durationOptions.map((option) => (
                <option key={option.value} value={option.value}>
                  {option.label}
                </option>
              ))}
            </select>
          </div>
        </div>

        <FieldError
          testId="editar-partida-starts-at-error"
          message={fieldErrors.startsAt}
        />
        <FieldError
          testId="editar-partida-ends-at-error"
          message={fieldErrors.endsAt}
        />

        {computedEnd !== null && (
          <p
            role="status"
            data-testid="editar-partida-end-time"
            className="-mt-2 text-sm text-muted-foreground"
          >
            Termina às{" "}
            <span className="score text-base text-foreground">
              {computedEnd.endTime}
            </span>
            {computedEnd.nextDay ? " do dia seguinte" : ""}.
          </p>
        )}

        <div className="grid gap-5 sm:grid-cols-2">
          <div className="flex flex-col gap-2">
            <Label htmlFor="occurrenceTotalCapacity">Capacidade total</Label>
            <Input
              id="occurrenceTotalCapacity"
              name="totalCapacity"
              type="number"
              min={1}
              max={1000}
              required
              aria-invalid={Boolean(fieldErrors.totalCapacity)}
              value={fields.totalCapacity}
              onChange={(event) =>
                update({ totalCapacity: event.target.value })
              }
              data-testid="editar-partida-total-capacity-input"
            />
            <FieldError
              testId="editar-partida-total-capacity-error"
              message={fieldErrors.totalCapacity}
            />
          </div>

          <div className="flex flex-col gap-2">
            <Label htmlFor="occurrenceMinimumPlayers">
              Mínimo de jogadores
            </Label>
            <Input
              id="occurrenceMinimumPlayers"
              name="minimumPlayers"
              type="number"
              min={1}
              required
              aria-invalid={Boolean(fieldErrors.minimumPlayers)}
              value={fields.minimumPlayers}
              onChange={(event) =>
                update({ minimumPlayers: event.target.value })
              }
              data-testid="editar-partida-minimum-players-input"
            />
            <FieldError
              testId="editar-partida-minimum-players-error"
              message={fieldErrors.minimumPlayers}
            />
          </div>
        </div>

        <div className="flex flex-col gap-2">
          <Label htmlFor="occurrencePrefilledSlots">
            Já confirmados (incluindo você)
          </Label>
          <Input
            id="occurrencePrefilledSlots"
            name="prefilledSlots"
            type="text"
            inputMode="numeric"
            aria-invalid={Boolean(fieldErrors.prefilledSlots)}
            aria-describedby="occurrencePrefilledSlots-help occurrencePrefilledSlots-open"
            value={fields.prefilledSlots}
            onChange={(event) => update({ prefilledSlots: event.target.value })}
            data-testid="editar-partida-prefilled-slots-input"
          />
          <p
            id="occurrencePrefilledSlots-help"
            className="text-sm text-muted-foreground"
          >
            {PREFILLED_SLOTS_HELP}
          </p>
          <p
            id="occurrencePrefilledSlots-open"
            role="status"
            className="text-sm font-medium"
            data-testid="editar-partida-open-slots"
          >
            {openSlotsText(
              fields.prefilledSlots,
              parseWholeNumber(fields.totalCapacity),
              Math.max(0, match.confirmedCount - 1),
              initialPrefilledSlots,
            )}
          </p>
          <FieldError
            testId="editar-partida-prefilled-slots-error"
            message={fieldErrors.prefilledSlots}
          />
        </div>
      </FormSection>

      {blocked !== null && (
        <p
          role="alert"
          data-testid="editar-partida-blocked"
          className="rounded-xl bg-danger-bg px-4 py-3 text-sm font-medium text-danger"
        >
          {blocked}
        </p>
      )}

      <div
        ref={resultRef}
        tabIndex={-1}
        role={message !== null ? "alert" : "status"}
        aria-live="polite"
        className="outline-none empty:hidden"
      >
        {message !== null && (
          <p
            data-testid="editar-partida-error"
            className="rounded-xl bg-danger-bg px-4 py-3 text-sm font-medium text-danger"
          >
            {message}
          </p>
        )}
        {saved && (
          <p
            data-testid="editar-partida-success"
            className="rounded-xl bg-success-bg px-4 py-3 text-sm font-medium text-success"
          >
            Pronto! Data atualizada.
          </p>
        )}
      </div>

      <div className="flex flex-col gap-3 sm:flex-row sm:flex-wrap sm:items-center">
        <Button
          type="submit"
          size="lg"
          disabled={submitting || saved || blocked !== null || !dirty}
          aria-busy={submitting}
          data-testid="editar-partida-submit"
        >
          {submitting ? "Salvando…" : "Salvar"}
        </Button>
        <Link
          href={detailsHref}
          data-testid="editar-partida-back"
          className="inline-flex h-12 items-center justify-center rounded-full border border-border bg-card px-6 text-[15px] font-semibold transition-colors outline-none hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50"
        >
          {saved ? "Voltar para a partida" : "Cancelar"}
        </Link>
      </div>
    </form>
  );
}
