"use client";

import { useEffect, useRef, useState } from "react";
import Link from "next/link";
import { apiFetch } from "@/lib/session";
import { readErrorCode } from "@/lib/api-error";
import { Button } from "@/components/ui/button";

/**
 * Barra de ações do organizador na tela de detalhes (spec 0014, Fatia 3b):
 * "Editar" (leva à tela de edição da data/série) e "Cancelar" com confirmação
 * inline. Em partida com várias datas o organizador escolhe "Só esta data"
 * (`POST …/occurrences/{occId}/cancel`) ou "Toda a série"
 * (`POST …/series/cancel`); "Toda a série" consulta antes `?dryRun=true` para
 * mostrar quantas datas futuras serão canceladas. Partida de uma data só tem
 * só "Cancelar partida", sem escolha. O resultado (`matchStatus`) volta para a
 * tela, que recarrega ou mostra "partida cancelada".
 */

type Scope = "occurrence" | "series";

type SummaryState =
  | { kind: "idle" }
  | { kind: "loading" }
  | { kind: "ready"; count: number }
  | { kind: "error" };

type CancelResponse = { matchStatus: string };

type DryRunResponse = { cancelled: unknown[] };

const GENERIC_ERROR = "Não deu pra cancelar agora. Tente de novo.";
const GENERIC_SUMMARY_ERROR =
  "Não deu pra calcular quantas datas serão canceladas. Tente de novo.";

function buildCancelErrorMessage(status: number, code: string | null): string {
  if (status === 403) {
    return code === "not-organizer"
      ? "Só quem organiza a partida pode cancelar."
      : "Confirme seu e-mail para gerenciar a partida.";
  }
  if (status === 404) {
    return "Partida não encontrada. Atualizamos a tela.";
  }
  if (status === 409) {
    return "Essa partida mudou enquanto você decidia. Atualizamos a tela; confira e tente de novo.";
  }
  return GENERIC_ERROR;
}

function formatSummary(count: number): string {
  if (count === 0) {
    return "Nenhuma data futura para cancelar; datas já realizadas não mudam.";
  }
  return count === 1
    ? "1 data futura será cancelada; datas já realizadas não mudam."
    : `${count} datas futuras serão canceladas; datas já realizadas não mudam.`;
}

export function OrganizerMatchActions({
  matchId,
  occurrenceId,
  occurrenceCount,
  isPast,
  onCancelled,
  onUnauthorized,
  onStale,
}: {
  matchId: string;
  occurrenceId: string;
  occurrenceCount: number;
  /** A data exibida já começou: só dá para cancelar a série. */
  isPast: boolean;
  onCancelled: (matchStatus: string) => void;
  onUnauthorized: () => void;
  onStale: () => void;
}) {
  const isSeries = occurrenceCount > 1;
  // Decisão de UI: data já iniciada não oferece "Cancelar" a não ser que haja
  // série (cancelar a série). O back permite cancelar data iniciada (P-4), mas
  // a UI não expõe isso nem para partida de 1 data.
  const canCancelOccurrence = !isPast;
  const canCancel = canCancelOccurrence || isSeries;
  const defaultScope: Scope = canCancelOccurrence ? "occurrence" : "series";

  const [open, setOpen] = useState(false);
  const [scope, setScope] = useState<Scope>(defaultScope);
  const [summary, setSummary] = useState<SummaryState>({ kind: "idle" });
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const submittingRef = useRef(false);
  const summaryRequestRef = useRef(0);
  const panelRef = useRef<HTMLDivElement>(null);
  const cancelButtonRef = useRef<HTMLButtonElement>(null);
  const wasOpenRef = useRef(false);

  useEffect(() => {
    if (open) {
      panelRef.current?.focus();
    } else if (wasOpenRef.current) {
      cancelButtonRef.current?.focus();
    }
    wasOpenRef.current = open;
  }, [open]);

  const basePath = `/api/v1/matches/${encodeURIComponent(matchId)}`;

  async function loadSummary() {
    const requestId = ++summaryRequestRef.current;
    setSummary({ kind: "loading" });
    try {
      const response = await apiFetch(`${basePath}/series/cancel?dryRun=true`, {
        method: "POST",
      });
      if (requestId !== summaryRequestRef.current) {
        return;
      }
      if (response.status === 401) {
        onUnauthorized();
        return;
      }
      if (!response.ok) {
        const code = await readErrorCode(response);
        if (requestId !== summaryRequestRef.current) {
          return;
        }
        setSummary({ kind: "error" });
        setError(
          response.status === 403 ||
            response.status === 404 ||
            response.status === 409
            ? buildCancelErrorMessage(response.status, code)
            : GENERIC_SUMMARY_ERROR,
        );
        if (response.status === 404 || response.status === 409) {
          onStale();
        }
        return;
      }
      const body = (await response.json()) as DryRunResponse;
      if (requestId === summaryRequestRef.current) {
        setSummary({ kind: "ready", count: body.cancelled.length });
      }
    } catch {
      if (requestId === summaryRequestRef.current) {
        setSummary({ kind: "error" });
        setError(GENERIC_SUMMARY_ERROR);
      }
    }
  }

  function openFlow() {
    setError(null);
    setScope(defaultScope);
    setSummary({ kind: "idle" });
    setOpen(true);
    if (defaultScope === "series" && isSeries) {
      void loadSummary();
    }
  }

  function closeFlow() {
    summaryRequestRef.current += 1;
    setOpen(false);
    setError(null);
    setSummary({ kind: "idle" });
  }

  function chooseScope(next: Scope) {
    setScope(next);
    setError(null);
    if (next === "series") {
      void loadSummary();
    } else {
      summaryRequestRef.current += 1;
      setSummary({ kind: "idle" });
    }
  }

  async function confirm() {
    if (submittingRef.current) {
      return;
    }
    submittingRef.current = true;
    setSubmitting(true);
    setError(null);

    const effectiveScope: Scope = isSeries ? scope : "occurrence";
    const path =
      effectiveScope === "series"
        ? `${basePath}/series/cancel?dryRun=false`
        : `${basePath}/occurrences/${encodeURIComponent(occurrenceId)}/cancel`;

    try {
      const response = await apiFetch(path, { method: "POST" });

      if (response.status === 401) {
        onUnauthorized();
        return;
      }

      if (response.ok) {
        const body = (await response.json()) as CancelResponse;
        setOpen(false);
        onCancelled(body.matchStatus);
        return;
      }

      const code = await readErrorCode(response);
      setError(buildCancelErrorMessage(response.status, code));
      if (response.status === 404 || response.status === 409) {
        onStale();
      }
    } catch {
      setError(GENERIC_ERROR);
    } finally {
      submittingRef.current = false;
      setSubmitting(false);
    }
  }

  const confirmLabel = !isSeries
    ? "Cancelar partida"
    : scope === "series"
      ? "Cancelar a série"
      : "Cancelar esta data";
  const confirmDisabled =
    submitting ||
    (isSeries &&
      scope === "series" &&
      (summary.kind !== "ready" || summary.count === 0));

  return (
    <div
      data-testid="organizer-actions"
      className="flex flex-col gap-3 rounded-2xl border border-border bg-card px-4 py-3"
    >
      <div className="flex flex-wrap items-center gap-2">
        <Link
          href={`/matches/${encodeURIComponent(matchId)}/editar?occurrenceId=${encodeURIComponent(occurrenceId)}`}
          data-testid="organizer-edit-link"
          className="inline-flex h-8 items-center rounded-lg border border-border px-2.5 text-sm font-medium outline-none hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50"
        >
          Editar
        </Link>
        {canCancel && !open && (
          <Button
            ref={cancelButtonRef}
            type="button"
            variant="outline"
            onClick={openFlow}
            data-testid="organizer-cancel-button"
          >
            Cancelar
          </Button>
        )}
      </div>

      {open && (
        <div
          ref={panelRef}
          tabIndex={-1}
          role="group"
          aria-labelledby="organizer-cancel-title"
          className="flex flex-col gap-3 text-sm outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
        >
          <p id="organizer-cancel-title" className="font-semibold">
            {isSeries ? "O que você quer cancelar?" : "Cancelar esta partida?"}
          </p>

          {isSeries ? (
            <fieldset className="flex flex-col gap-2">
              <legend className="sr-only">Abrangência do cancelamento</legend>
              {canCancelOccurrence && (
                <label className="flex items-center gap-2">
                  <input
                    type="radio"
                    name="organizer-cancel-scope"
                    checked={scope === "occurrence"}
                    disabled={submitting}
                    onChange={() => chooseScope("occurrence")}
                    data-testid="organizer-cancel-scope-occurrence"
                    className="size-4 accent-[var(--color-accent)]"
                  />
                  Só esta data
                </label>
              )}
              <label className="flex items-center gap-2">
                <input
                  type="radio"
                  name="organizer-cancel-scope"
                  checked={scope === "series"}
                  disabled={submitting}
                  onChange={() => chooseScope("series")}
                  data-testid="organizer-cancel-scope-series"
                  className="size-4 accent-[var(--color-accent)]"
                />
                Toda a série
              </label>
            </fieldset>
          ) : (
            <p className="text-muted-foreground">
              Tem certeza? A partida sai da busca e ninguém mais consegue pedir
              vaga.
            </p>
          )}

          {isSeries && scope === "occurrence" && (
            <p className="text-muted-foreground">
              As outras datas da série continuam valendo.
            </p>
          )}

          {isSeries && scope === "series" && (
            <p
              role="status"
              data-testid="organizer-cancel-summary"
              className="text-muted-foreground"
            >
              {summary.kind === "loading" && "Contando as datas…"}
              {summary.kind === "ready" && formatSummary(summary.count)}
            </p>
          )}

          {error !== null && (
            <p
              role="alert"
              data-testid="organizer-cancel-error"
              className="rounded-md bg-[var(--color-danger-bg)] px-3 py-2 font-medium text-[var(--color-danger)]"
            >
              {error}
            </p>
          )}

          <div className="flex flex-wrap items-center gap-2">
            <Button
              type="button"
              disabled={confirmDisabled}
              aria-busy={submitting}
              onClick={() => void confirm()}
              data-testid="organizer-cancel-confirm"
            >
              {submitting ? "Cancelando…" : confirmLabel}
            </Button>
            <Button
              type="button"
              variant="outline"
              disabled={submitting}
              onClick={closeFlow}
              data-testid="organizer-cancel-back"
            >
              Voltar
            </Button>
          </div>
        </div>
      )}
    </div>
  );
}
