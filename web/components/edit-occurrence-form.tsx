"use client";

import { useRef, useState, type FormEvent } from "react";
import Link from "next/link";
import { apiFetch } from "@/lib/session";
import { readProblem } from "@/lib/api-error";
import { extractFieldErrors } from "@/lib/match-form";
import { isoToSaoPauloInput, saoPauloInputToIso } from "@/lib/match-schedule";
import type { EditableMatchDetails } from "@/lib/match-series-edit";
import { FieldError } from "@/components/match-form-fields";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";

/**
 * Aba "Esta data" da edição (spec 0014, Fatia 3c): `PATCH
 * /api/v1/matches/{id}/occurrences/{occId}` com início, término, capacidade e
 * mínimo (os quatro obrigatórios; nada além disso muda, nem outra data).
 * Horários lidos/escritos em Brasília (`lib/match-schedule.ts`).
 */

type OccurrenceFields = {
  startsAt: string;
  endsAt: string;
  totalCapacity: string;
  minimumPlayers: string;
};

type OccurrenceFieldErrors = Partial<Record<keyof OccurrenceFields, string>>;

const FIELD_NAMES: readonly (keyof OccurrenceFields)[] = [
  "startsAt",
  "endsAt",
  "totalCapacity",
  "minimumPlayers",
];

const GENERIC_ERROR = "Não deu pra salvar agora. Tente de novo.";
const VALIDATION_ERROR = "Confira os campos destacados e tente de novo.";

function buildConflictMessage(code: string | null): string {
  switch (code) {
    case "capacity-below-confirmed":
      return "A capacidade não pode ser menor que o número de jogadores já confirmados.";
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
  const [fields, setFields] = useState<OccurrenceFields>({
    startsAt: isoToSaoPauloInput(match.startsAt),
    endsAt: isoToSaoPauloInput(match.endsAt),
    totalCapacity: String(match.totalCapacity),
    minimumPlayers: String(match.minimumPlayers),
  });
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

    const startsAtIso = saoPauloInputToIso(fields.startsAt);
    const endsAtIso = saoPauloInputToIso(fields.endsAt);
    if (startsAtIso === null || endsAtIso === null) {
      showFailure(VALIDATION_ERROR, {
        ...(startsAtIso === null && {
          startsAt: "Informe a data/hora de início.",
        }),
        ...(endsAtIso === null && {
          endsAt: "Informe a data/hora de término.",
        }),
      });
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
        showFailure(buildConflictMessage(problem.code));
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
      <fieldset
        disabled={blocked !== null || saved}
        className="flex flex-col gap-4"
      >
        <legend className="text-sm font-semibold uppercase tracking-wide text-muted-foreground">
          {isSingle ? "Data e capacidade" : "Esta data"}
        </legend>

        {!isSingle && (
          <p className="text-sm text-muted-foreground">
            Só esta data muda. Nome, preço, endereço e o resto ficam na aba
            &quot;Toda a série&quot;.
          </p>
        )}

        {match.confirmedCount > 1 && (
          <p
            data-testid="editar-partida-confirmed-notice"
            className="rounded-md bg-[var(--color-warning-bg)] px-3 py-2 text-sm font-medium text-[var(--color-warning)]"
          >
            Já há jogadores confirmados: só a capacidade pode mudar
            {match.confirmedCount === 2
              ? " (1 confirmado além de você)."
              : ` (${match.confirmedCount - 1} confirmados além de você).`}
          </p>
        )}

        <div className="grid gap-4 sm:grid-cols-2">
          <div className="flex flex-col gap-1.5">
            <Label htmlFor="occurrenceStartsAt">Início</Label>
            <Input
              id="occurrenceStartsAt"
              name="startsAt"
              type="datetime-local"
              required
              aria-invalid={Boolean(fieldErrors.startsAt)}
              value={fields.startsAt}
              onChange={(event) => update({ startsAt: event.target.value })}
              data-testid="editar-partida-starts-at-input"
            />
            <FieldError
              testId="editar-partida-starts-at-error"
              message={fieldErrors.startsAt}
            />
          </div>

          <div className="flex flex-col gap-1.5">
            <Label htmlFor="occurrenceEndsAt">Término</Label>
            <Input
              id="occurrenceEndsAt"
              name="endsAt"
              type="datetime-local"
              required
              aria-invalid={Boolean(fieldErrors.endsAt)}
              value={fields.endsAt}
              onChange={(event) => update({ endsAt: event.target.value })}
              data-testid="editar-partida-ends-at-input"
            />
            <FieldError
              testId="editar-partida-ends-at-error"
              message={fieldErrors.endsAt}
            />
          </div>
        </div>

        <div className="grid gap-4 sm:grid-cols-2">
          <div className="flex flex-col gap-1.5">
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

          <div className="flex flex-col gap-1.5">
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
      </fieldset>

      {blocked !== null && (
        <p
          role="alert"
          data-testid="editar-partida-blocked"
          className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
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
            className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
          >
            {message}
          </p>
        )}
        {saved && (
          <p
            data-testid="editar-partida-success"
            className="rounded-md bg-[var(--color-success-bg)] px-4 py-3 text-sm font-medium text-[var(--color-success)]"
          >
            Pronto! Data atualizada.
          </p>
        )}
      </div>

      <div className="flex flex-wrap items-center gap-3">
        <Button
          type="submit"
          disabled={submitting || saved || blocked !== null}
          aria-busy={submitting}
          data-testid="editar-partida-submit"
        >
          {submitting ? "Salvando…" : "Salvar"}
        </Button>
        <Link
          href={detailsHref}
          data-testid="editar-partida-back"
          className="inline-flex h-8 items-center rounded-lg border border-border px-2.5 text-sm font-medium outline-none hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50"
        >
          {saved ? "Voltar para a partida" : "Cancelar"}
        </Link>
      </div>
    </form>
  );
}
