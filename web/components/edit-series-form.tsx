"use client";

import { useRef, useState, type FormEvent } from "react";
import Link from "next/link";
import { apiFetch } from "@/lib/session";
import { readProblem, type ProblemBody } from "@/lib/api-error";
import { extractFieldErrors } from "@/lib/match-form";
import { formatOccurrenceWithWeekday } from "@/lib/recurrence";
import {
  SERIES_FIELD_NAMES,
  buildSeriesBody,
  formatSeriesSummary,
  pluralizeDates,
  summarizeSeriesResults,
  toSeriesFormValues,
  translateSkippedFields,
  translateSkipReason,
  validateSeriesSchedule,
  type EditableMatchDetails,
  type SeriesFormFieldErrors,
  type SeriesFormValues,
  type SeriesOccurrenceResult,
  type SeriesUpdateResponse,
} from "@/lib/match-series-edit";
import {
  FieldError,
  FormSection,
  MatchAddressFieldset,
  MatchBasicsFieldset,
  MatchPricingFieldset,
  selectClassName,
} from "@/components/match-form-fields";
import { DURATION_OPTIONS } from "@/lib/match-duration";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";

/**
 * Aba "Toda a série" da edição (spec 0014, Fatia 3d): `PATCH
 * /api/v1/matches/{id}/series`. Antes de gravar, roda `?dryRun=true` com o
 * mesmo corpo e mostra o resumo (quantas datas mudam, quais ficam de fora e
 * por quê); só "Confirmar" envia o PATCH real. `409 match-frozen` (campo
 * travado com jogador confirmado) não aplica nada e lista as datas que
 * bloqueiam; `description` e instruções seguem livres (opção A da B1).
 */

type Phase = "edit" | "checking" | "review" | "applying" | "done";

type Failure = {
  message: string;
  frozen: ProblemBody["blockingOccurrences"] | null;
};

const GENERIC_ERROR = "Não deu pra salvar agora. Tente de novo.";
const VALIDATION_ERROR = "Confira os campos destacados e tente de novo.";
const ADDRESS_NOT_GEOCODED_MESSAGE =
  "Não foi possível localizar o endereço informado. Revise rua, bairro, cidade, UF e CEP e tente novamente.";
const GEOCODING_UNAVAILABLE_MESSAGE =
  "Não foi possível verificar o endereço agora (serviço de localização indisponível). Tente de novo em instantes.";

function buildFailure(status: number, problem: ProblemBody): Failure {
  const plain = (message: string): Failure => ({ message, frozen: null });

  if (status === 400) {
    if (problem.code === "address-not-geocoded") {
      return plain(ADDRESS_NOT_GEOCODED_MESSAGE);
    }
    if (
      problem.code === "invalid-sport-category" ||
      problem.code === "invalid-competition-level"
    ) {
      return plain(problem.title ?? VALIDATION_ERROR);
    }
    return plain(VALIDATION_ERROR);
  }
  if (status === 403) {
    return plain(
      problem.code === "not-organizer"
        ? "Só quem organiza a partida pode editar."
        : "Confirme seu e-mail para editar a partida.",
    );
  }
  if (status === 404) {
    return plain("Partida não encontrada.");
  }
  if (status === 409) {
    switch (problem.code) {
      case "match-frozen":
        return {
          message: `Há jogadores confirmados em ${pluralizeDates(problem.blockingOccurrences.length)}: não dá para mudar nome, categoria, nível, idades, preço, aprovação ou endereço da série. A descrição e as instruções adicionais podem ser editadas.`,
          frozen: problem.blockingOccurrences,
        };
      case "no-future-occurrences":
        return plain(
          "Essa série não tem mais datas futuras para editar. Para mudar uma data já realizada, não há o que fazer por aqui.",
        );
      case "match-cancelled":
        return plain("Essa partida foi cancelada e não pode ser editada.");
      case "concurrent-modification":
        return plain(
          "A partida mudou enquanto você editava. Revise e tente de novo.",
        );
      default:
        return plain(GENERIC_ERROR);
    }
  }
  if (status === 429) {
    return plain(
      "Muitas tentativas em sequência. Aguarde um instante e tente de novo.",
    );
  }
  if (status === 503) {
    return plain(GEOCODING_UNAVAILABLE_MESSAGE);
  }
  return plain(GENERIC_ERROR);
}

function OccurrenceResultList({
  idPrefix,
  items,
}: {
  idPrefix: string;
  items: SeriesOccurrenceResult[];
}) {
  return (
    <ul className="flex flex-col gap-2 text-sm">
      {items.map((item) => (
        <li
          key={item.occurrenceId}
          data-testid={`${idPrefix}-${item.occurrenceId}`}
        >
          <strong>
            {formatOccurrenceWithWeekday(new Date(item.startsAt))}
          </strong>
          {item.skipped.map((skip) => (
            <span key={skip.reason + skip.fields.join()} className="block">
              {translateSkippedFields(skip.fields)} não mudou:{" "}
              {translateSkipReason(skip.reason)}.
            </span>
          ))}
          {item.appliedFields.length > 0 && (
            <span className="block text-muted-foreground">
              O resto desta data foi atualizado.
            </span>
          )}
        </li>
      ))}
    </ul>
  );
}

export function EditSeriesForm({
  match,
  address,
  detailsHref,
  isSingle,
  onUnauthorized,
}: {
  match: EditableMatchDetails;
  address: { street: string; zipCode: string };
  detailsHref: string;
  isSingle: boolean;
  onUnauthorized: () => void;
}) {
  const [values, setValues] = useState<SeriesFormValues>(() =>
    toSeriesFormValues(match, address),
  );
  const dirty =
    JSON.stringify(values) !==
    JSON.stringify(toSeriesFormValues(match, address));
  const [fieldErrors, setFieldErrors] = useState<SeriesFormFieldErrors>({});
  const [phase, setPhase] = useState<Phase>("edit");
  const [failure, setFailure] = useState<Failure | null>(null);
  const [result, setResult] = useState<SeriesUpdateResponse | null>(null);
  const busyRef = useRef(false);
  const feedbackRef = useRef<HTMLDivElement>(null);

  const busy = phase === "checking" || phase === "applying";
  const formLocked = phase !== "edit";

  function update(patch: Partial<SeriesFormValues>) {
    setValues((previous) => ({ ...previous, ...patch }));
  }

  function focusFeedback() {
    queueMicrotask(() => feedbackRef.current?.focus());
  }

  async function send(dryRun: boolean): Promise<void> {
    if (busyRef.current) {
      return;
    }
    busyRef.current = true;
    setPhase(dryRun ? "checking" : "applying");
    setFailure(null);
    setFieldErrors({});

    try {
      const response = await apiFetch(
        `/api/v1/matches/${encodeURIComponent(match.matchId)}/series?dryRun=${dryRun}`,
        {
          method: "PATCH",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify(buildSeriesBody(values)),
        },
      );

      if (response.status === 401) {
        onUnauthorized();
        return;
      }

      if (response.ok) {
        setResult((await response.json()) as SeriesUpdateResponse);
        setPhase(dryRun ? "review" : "done");
        focusFeedback();
        return;
      }

      const problem = await readProblem(response);
      if (response.status === 400) {
        setFieldErrors(
          extractFieldErrors(
            problem.errors,
            SERIES_FIELD_NAMES,
            VALIDATION_ERROR,
          ).fieldErrors,
        );
      }
      setFailure(buildFailure(response.status, problem));
      setPhase("edit");
      focusFeedback();
    } catch {
      setFailure({ message: GENERIC_ERROR, frozen: null });
      setPhase("edit");
      focusFeedback();
    } finally {
      busyRef.current = false;
    }
  }

  function handleReview(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const scheduleErrors = validateSeriesSchedule(values);
    if (Object.keys(scheduleErrors).length > 0) {
      setFieldErrors(scheduleErrors);
      setFailure({ message: VALIDATION_ERROR, frozen: null });
      focusFeedback();
      return;
    }
    void send(true);
  }

  const summary =
    result !== null ? summarizeSeriesResults(result.results) : null;

  return (
    <form
      onSubmit={handleReview}
      data-testid="editar-partida-series-form"
      className="flex flex-col gap-6"
    >
      <p
        data-testid="editar-partida-series-notice"
        className="rounded-xl bg-warning-bg px-4 py-3 text-sm font-medium text-warning"
      >
        Mudanças nos dados da série aparecem também nas datas já realizadas.
      </p>

      <fieldset disabled={formLocked} className="flex min-w-0 flex-col gap-5">
        <legend className="sr-only">
          {isSingle ? "Dados da partida" : "Toda a série"}
        </legend>

        <MatchBasicsFieldset
          values={values}
          fieldErrors={fieldErrors}
          onChange={update}
          testIdPrefix="editar-partida"
        />

        <MatchPricingFieldset
          values={values}
          fieldErrors={fieldErrors}
          onChange={update}
          testIdPrefix="editar-partida"
        />

        <FormSection legend="Horário e capacidade das datas futuras">
          <p className="-mt-3 text-sm text-muted-foreground">
            Opcional: deixe em branco para manter como está. Vale só para as
            datas que ainda não aconteceram e não têm jogadores confirmados; a
            data de cada uma não muda.
          </p>

          <div className="grid gap-5 sm:grid-cols-2">
            <div className="flex flex-col gap-2">
              <Label htmlFor="seriesStartTime">Novo horário de início</Label>
              <Input
                id="seriesStartTime"
                name="startTime"
                type="time"
                aria-invalid={Boolean(fieldErrors.startTime)}
                value={values.startTime}
                onChange={(event) => update({ startTime: event.target.value })}
                data-testid="editar-partida-start-time-input"
              />
              <FieldError
                testId="editar-partida-start-time-error"
                message={fieldErrors.startTime}
              />
            </div>

            <div className="flex flex-col gap-2">
              <Label htmlFor="seriesDurationMinutes">Duração (h:mm)</Label>
              <select
                id="seriesDurationMinutes"
                name="durationMinutes"
                aria-invalid={Boolean(fieldErrors.durationMinutes)}
                value={values.durationMinutes}
                onChange={(event) =>
                  update({ durationMinutes: event.target.value })
                }
                data-testid="editar-partida-duration-input"
                className={selectClassName}
              >
                <option value="">Manter a duração atual</option>
                {DURATION_OPTIONS.map((option) => (
                  <option key={option.value} value={option.value}>
                    {option.label}
                  </option>
                ))}
              </select>
              <FieldError
                testId="editar-partida-duration-error"
                message={fieldErrors.durationMinutes}
              />
            </div>
          </div>

          <div className="grid gap-5 sm:grid-cols-2">
            <div className="flex flex-col gap-2">
              <Label htmlFor="seriesTotalCapacity">Nova capacidade total</Label>
              <Input
                id="seriesTotalCapacity"
                name="totalCapacity"
                type="number"
                min={1}
                max={1000}
                aria-invalid={Boolean(fieldErrors.totalCapacity)}
                value={values.totalCapacity}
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
              <Label htmlFor="seriesMinimumPlayers">
                Novo mínimo de jogadores
              </Label>
              <Input
                id="seriesMinimumPlayers"
                name="minimumPlayers"
                type="number"
                min={1}
                aria-invalid={Boolean(fieldErrors.minimumPlayers)}
                value={values.minimumPlayers}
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
        </FormSection>

        <MatchAddressFieldset
          values={values}
          fieldErrors={fieldErrors}
          onChange={update}
          testIdPrefix="editar-partida"
        />
      </fieldset>

      <div
        ref={feedbackRef}
        tabIndex={-1}
        role={failure !== null ? "alert" : "status"}
        aria-live="polite"
        className={`flex flex-col gap-4 outline-none empty:hidden`}
      >
        {failure !== null && (
          <div
            data-testid={
              failure.frozen !== null
                ? "editar-partida-frozen-error"
                : "editar-partida-error"
            }
            className="flex flex-col gap-2 rounded-xl bg-danger-bg px-4 py-3 text-sm font-medium text-danger"
          >
            <p>{failure.message}</p>
            {failure.frozen !== null && failure.frozen.length > 0 && (
              <ul
                data-testid="editar-partida-frozen-dates"
                className="list-disc pl-5"
              >
                {failure.frozen.map((blocking) => (
                  <li
                    key={blocking.occurrenceId}
                    data-testid={`editar-partida-frozen-date-${blocking.occurrenceId}`}
                  >
                    {formatOccurrenceWithWeekday(new Date(blocking.startsAt))}
                  </li>
                ))}
              </ul>
            )}
          </div>
        )}

        {phase === "review" && summary !== null && (
          <div
            data-testid="editar-partida-series-dryrun-summary"
            className="flex flex-col gap-2 rounded-xl border border-border bg-card px-4 py-3 text-sm"
          >
            <p className="font-semibold">
              {formatSeriesSummary(summary, "preview")}
            </p>
            {summary.leftOut.length > 0 && (
              <OccurrenceResultList
                idPrefix="editar-partida-series-skipped"
                items={summary.leftOut}
              />
            )}
            <p className="text-muted-foreground">
              Confira e confirme para aplicar.
            </p>
          </div>
        )}

        {phase === "done" && summary !== null && (
          <div
            data-testid="editar-partida-series-result"
            className="flex flex-col gap-2 rounded-xl bg-success-bg px-4 py-3 text-sm text-success"
          >
            <p className="font-semibold">
              Pronto! {formatSeriesSummary(summary, "done")}
            </p>
            {summary.leftOut.length > 0 && (
              <OccurrenceResultList
                idPrefix="editar-partida-series-left-out"
                items={summary.leftOut}
              />
            )}
          </div>
        )}
      </div>

      <div className="flex flex-col gap-3 sm:flex-row sm:flex-wrap sm:items-center">
        {(phase === "edit" || phase === "checking") && (
          <Button
            type="submit"
            size="lg"
            disabled={busy || !dirty}
            aria-busy={busy}
            data-testid="editar-partida-submit"
          >
            {phase === "checking" ? "Conferindo…" : "Revisar mudanças"}
          </Button>
        )}

        {(phase === "review" || phase === "applying") && (
          <>
            <Button
              type="button"
              size="lg"
              disabled={busy}
              aria-busy={busy}
              onClick={() => void send(false)}
              data-testid="editar-partida-series-confirm"
            >
              {phase === "applying" ? "Salvando…" : "Confirmar e aplicar"}
            </Button>
            <Button
              type="button"
              variant="outline"
              disabled={busy}
              onClick={() => {
                setPhase("edit");
                setResult(null);
              }}
              data-testid="editar-partida-series-edit-again"
            >
              Voltar a editar
            </Button>
          </>
        )}

        {phase === "done" && (
          <Button
            type="button"
            variant="outline"
            onClick={() => {
              setPhase("edit");
              setResult(null);
            }}
            data-testid="editar-partida-series-edit-again"
          >
            Editar de novo
          </Button>
        )}

        <Link
          href={detailsHref}
          data-testid="editar-partida-back"
          className="inline-flex h-12 items-center justify-center rounded-full border border-border bg-card px-6 text-[15px] font-semibold transition-colors outline-none hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50"
        >
          {phase === "done" ? "Voltar para a partida" : "Cancelar"}
        </Link>
      </div>
    </form>
  );
}
