"use client";

import { useEffect, useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useAuth } from "@/lib/auth-context";
import { apiFetch } from "@/lib/session";
import { fetchGroups, type GroupSummary } from "@/lib/groups";
import {
  groupInviteErrorMessage,
  inviteGroupToMatch,
  notInvitedReason,
  type GroupInviteResult,
} from "@/lib/group-invites";
import { GroupInvitePicker } from "@/components/group-invite-picker";
import {
  MAX_RECURRENCE_COUNT,
  MIN_RECURRENCE_COUNT,
  RECURRENCE_TYPES,
  buildRecurrencePreview,
  recurrenceExceedsMax,
  type RecurrenceInput,
  formatOccurrenceWithWeekday,
  type RecurrenceType,
} from "@/lib/recurrence";
import {
  buildMatchFormBody,
  extractFieldErrors,
  initialMatchFormValues,
  type MatchFormValues,
} from "@/lib/match-form";
import {
  FieldError,
  MatchAddressFieldset,
  MatchBasicsFieldset,
  MatchPricingFieldset,
  selectClassName,
} from "@/components/match-form-fields";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { NotificationBell } from "@/components/notification-bell";
import { CoverImagePicker } from "@/components/cover-image-picker";
import type { CoverImageSource } from "@/lib/match-cover";

/**
 * Tela de criação de partida (spec 0006, Fatia 3,
 * `.plans/0006-match-creation-plan.md`, R2–R7, R11). Formulário protegido —
 * mesmo padrão de `/perfil`/`/perfil/senha` (ADR 0009, item 6): se, depois de
 * resolvida a renovação silenciosa, o estado virar `"anonymous"`, redireciona
 * para `/login?redirect=/partidas/criar` a partir do cliente.
 *
 * Consome `POST /api/v1/matches` via `apiFetch` (`lib/session.ts`, caminho
 * relativo, encaminhado pelo rewrite de `next.config.ts`) — anexa
 * `Authorization: Bearer` automaticamente. `sportCategoryId`/
 * `competitionLevelId`/`approvalMode` são `select`s com valores fixos
 * conhecidos de antemão (plano, "Decisões e premissas": não existe endpoint
 * de listagem) — `approvalMode` começa sem opção selecionada (R6, sem
 * default silencioso). Endereço nunca é pré-preenchido a partir do perfil do
 * organizador (plano, "Contratos de dados" — `SECURITY.md`).
 *
 * Sucesso: a partir do `201` devolvido pelo back, troca o formulário por uma
 * confirmação (nome da partida + `coverImageUrl`) — não navega para uma tela
 * de detalhes, que não existe nesta spec (0009 é quem cria isso).
 *
 * Erros de campo (`ValidationProblemDetails.errors`) são mapeados para
 * debaixo de cada input por sufixo, case-insensitive (`extractFieldErrors`
 * abaixo): tanto uma falha de validação de negócio (chave adicionada via
 * `ModelState.AddModelError`, PascalCase, ex. `"Name"`) quanto uma falha de
 * desserialização por propriedade `required` ausente (chave de path JSON, ex.
 * `"$.approvalMode"`) terminam com o mesmo sufixo do nome do campo. `400`
 * `address-not-geocoded`/`503` `geocoding-unavailable` (R11) e `400`
 * `invalid-sport-category`/`invalid-competition-level` viram mensagens
 * específicas, não genéricas.
 */

type FormFields = MatchFormValues & {
  startsAt: string;
  endsAt: string;
  recurrenceType: RecurrenceType;
  recurrenceLimitKind: "endDate" | "count";
  recurrenceEndDate: string;
  recurrenceCount: string;
  totalCapacity: string;
  minimumPlayers: string;
};

const initialFields: FormFields = {
  ...initialMatchFormValues,
  startsAt: "",
  endsAt: "",
  recurrenceType: "Single",
  recurrenceLimitKind: "endDate",
  recurrenceEndDate: "",
  recurrenceCount: "",
  totalCapacity: "",
  minimumPlayers: "",
};

// Nomes (camelCase) dos campos editáveis de `CreateMatchRequest` (back) —
// usados só para mapear erro de campo -> input local (`extractFieldErrors`).
// Comparação por sufixo: ver comentário no topo do arquivo.
const FIELD_NAMES: (keyof FormFields)[] = [
  "name",
  "description",
  "sportCategoryId",
  "competitionLevelId",
  "minAge",
  "maxAge",
  "isFree",
  "pricePerParticipant",
  "approvalMode",
  "additionalInstructions",
  "startsAt",
  "endsAt",
  "recurrenceType",
  "recurrenceEndDate",
  "recurrenceCount",
  "totalCapacity",
  "minimumPlayers",
  "addressStreet",
  "addressNeighborhood",
  "addressCity",
  "addressState",
  "addressZipCode",
];

type MatchResponse = {
  id: string;
  name: string;
  description: string | null;
  sportCategoryId: string;
  competitionLevelId: string;
  minAge: number | null;
  maxAge: number | null;
  isFree: boolean;
  pricePerParticipant: number | null;
  approvalMode: string;
  additionalInstructions: string | null;
  status: string;
  startsAt: string;
  endsAt: string;
  totalCapacity: number;
  minimumPlayers: number;
  addressStreet: string;
  addressNeighborhood: string;
  addressCity: string;
  addressState: string;
  addressZipCode: string;
  coverImageUrl: string;
  coverImageSource?: CoverImageSource;
  occurrenceCount: number;
  occurrences: { occurrenceId: string; startsAt: string; endsAt: string }[];
};

type ProblemDetails = { type?: string; title?: string; detail?: string };
type ValidationProblemDetails = { errors?: Record<string, string[]> };

/** Resultado do convite de um grupo logo depois de criar a partida (spec 0025). */
type GroupInviteOutcome = {
  groupId: string;
  groupName: string;
  result: GroupInviteResult | null;
  error: string | null;
};

type SubmitState =
  | { kind: "idle" }
  | { kind: "loading" }
  | {
      kind: "success";
      match: MatchResponse;
      groupInvites: GroupInviteOutcome[];
    }
  | { kind: "address-not-geocoded" }
  | { kind: "geocoding-unavailable" }
  | { kind: "match-limit-reached"; message: string }
  | { kind: "invalid-reference"; message: string }
  | {
      kind: "validation-error";
      fieldErrors: Partial<Record<keyof FormFields, string>>;
      general: string[];
    }
  | { kind: "rate-limited" }
  | { kind: "network-error" };

const ADDRESS_NOT_GEOCODED_TYPE =
  "https://fecha11.app/errors/address-not-geocoded";
const MATCH_LIMIT_REACHED_TYPE =
  "https://fecha11.app/errors/match-limit-reached";
const MATCH_LIMIT_FALLBACK_MESSAGE =
  "Você atingiu o limite de partidas ativas do plano gratuito.";
const INVALID_SPORT_CATEGORY_TYPE =
  "https://fecha11.app/errors/invalid-sport-category";
const INVALID_COMPETITION_LEVEL_TYPE =
  "https://fecha11.app/errors/invalid-competition-level";

const NETWORK_ERROR_MESSAGE =
  "Não foi possível falar com o servidor agora. Verifique sua conexão ou tente novamente em instantes.";
const RATE_LIMITED_MESSAGE =
  "Muitas tentativas em sequência. Aguarde um instante e tente novamente.";
const ADDRESS_NOT_GEOCODED_MESSAGE =
  "Não foi possível localizar o endereço informado. Revise rua, bairro, cidade, UF e CEP e tente novamente.";
const GEOCODING_UNAVAILABLE_MESSAGE =
  "Não foi possível verificar o endereço no momento (serviço de localização indisponível). Tente novamente em instantes.";
const GENERIC_VALIDATION_MESSAGE =
  "Não foi possível criar a partida. Confira os dados informados.";

/** Converte o valor de um `<input type="datetime-local">` (hora local, sem
 * timezone) para ISO 8601 em UTC — `Date` interpreta esse valor como hora
 * local do navegador, então `toISOString()` já normaliza para UTC (R4). */
function toIsoString(datetimeLocalValue: string): string | null {
  if (!datetimeLocalValue) {
    return null;
  }

  const date = new Date(datetimeLocalValue);

  if (Number.isNaN(date.getTime())) {
    return null;
  }

  return date.toISOString();
}

export default function CriarPartidaPage() {
  const router = useRouter();
  const auth = useAuth();
  const [fields, setFields] = useState<FormFields>(initialFields);
  const [state, setState] = useState<SubmitState>({ kind: "idle" });
  const [groups, setGroups] = useState<GroupSummary[]>([]);
  const [selectedGroupIds, setSelectedGroupIds] = useState<string[]>([]);

  useEffect(() => {
    if (auth.status !== "authenticated") {
      return;
    }
    let active = true;
    void (async () => {
      const loaded = await fetchGroups();
      if (active && loaded.kind === "ok") {
        setGroups(loaded.value);
      }
    })();
    return () => {
      active = false;
    };
  }, [auth.status]);

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace("/login?redirect=/partidas/criar");
    }
  }, [auth.status, router]);

  function updateFields(patch: Partial<FormFields>) {
    setFields((previous) => ({ ...previous, ...patch }));
  }

  function updateField<K extends keyof FormFields>(
    key: K,
    value: FormFields[K],
  ) {
    updateFields({ [key]: value } as Partial<FormFields>);
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();

    const startsAtIso = toIsoString(fields.startsAt);
    const endsAtIso = toIsoString(fields.endsAt);

    if (!startsAtIso || !endsAtIso) {
      setState({
        kind: "validation-error",
        fieldErrors: {
          ...(!startsAtIso && {
            startsAt: "Informe a data/hora de início.",
          }),
          ...(!endsAtIso && { endsAt: "Informe a data/hora de término." }),
        },
        general: [],
      });
      return;
    }

    setState({ kind: "loading" });

    const isRecurring = fields.recurrenceType !== "Single";

    const body = {
      ...buildMatchFormBody(fields),
      startsAt: startsAtIso,
      endsAt: endsAtIso,
      ...(isRecurring && {
        recurrenceType: fields.recurrenceType,
        // `YYYY-MM-DD` cru (data local): nunca passa por `toISOString()`.
        ...(fields.recurrenceLimitKind === "endDate"
          ? { recurrenceEndDate: fields.recurrenceEndDate }
          : { recurrenceCount: Number(fields.recurrenceCount) }),
      }),
      totalCapacity: Number(fields.totalCapacity),
      minimumPlayers: Number(fields.minimumPlayers),
    };

    try {
      const response = await apiFetch("/api/v1/matches", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(body),
      });

      if (response.status === 201) {
        const match = (await response.json()) as MatchResponse;
        // Convite de grupo (spec 0025): depois de criar; uma falha aqui nunca desfaz a partida.
        const groupInvites: GroupInviteOutcome[] = [];
        for (const groupId of selectedGroupIds) {
          const groupName =
            groups.find((group) => group.id === groupId)?.name ?? "Turma";
          const invite = await inviteGroupToMatch(match.id, groupId);
          groupInvites.push(
            invite.kind === "ok"
              ? { groupId, groupName, result: invite.value, error: null }
              : {
                  groupId,
                  groupName,
                  result: null,
                  error: groupInviteErrorMessage(
                    invite.kind === "failed" ? invite.code : null,
                  ),
                },
          );
        }
        setState({ kind: "success", match, groupInvites });
        return;
      }

      if (response.status === 400) {
        const problem = (await response.json().catch(() => null)) as
          (ProblemDetails & ValidationProblemDetails) | null;

        if (problem?.type === ADDRESS_NOT_GEOCODED_TYPE) {
          setState({ kind: "address-not-geocoded" });
          return;
        }

        if (
          problem?.type === INVALID_SPORT_CATEGORY_TYPE ||
          problem?.type === INVALID_COMPETITION_LEVEL_TYPE
        ) {
          setState({
            kind: "invalid-reference",
            message: problem.title ?? GENERIC_VALIDATION_MESSAGE,
          });
          return;
        }

        const { fieldErrors, general } = extractFieldErrors(
          problem?.errors ?? {},
          FIELD_NAMES,
          GENERIC_VALIDATION_MESSAGE,
        );
        setState({
          kind: "validation-error",
          fieldErrors,
          general:
            general.length > 0 || Object.keys(fieldErrors).length > 0
              ? general
              : [GENERIC_VALIDATION_MESSAGE],
        });
        return;
      }

      if (response.status === 409) {
        // Limite de partidas ativas sem assinatura (spec 0029, R1).
        const problem = (await response
          .json()
          .catch(() => null)) as ProblemDetails | null;
        if (problem?.type === MATCH_LIMIT_REACHED_TYPE) {
          setState({
            kind: "match-limit-reached",
            message: problem.detail ?? MATCH_LIMIT_FALLBACK_MESSAGE,
          });
          return;
        }
      }

      if (response.status === 503) {
        setState({ kind: "geocoding-unavailable" });
        return;
      }

      if (response.status === 401) {
        // Não deveria acontecer (a página já exige sessão válida) — defesa
        // em profundidade: trata como sessão expirada e manda logar de novo.
        router.push("/login?redirect=/partidas/criar");
        return;
      }

      if (response.status === 429) {
        setState({ kind: "rate-limited" });
        return;
      }

      setState({ kind: "network-error" });
    } catch {
      setState({ kind: "network-error" });
    }
  }

  const isLoading = state.kind === "loading";
  const isRecurring = fields.recurrenceType !== "Single";
  const recurrenceInput: RecurrenceInput = {
    type: fields.recurrenceType,
    startsAt: new Date(fields.startsAt),
    endDate:
      fields.recurrenceLimitKind === "endDate" &&
      fields.recurrenceEndDate !== ""
        ? fields.recurrenceEndDate
        : null,
    count:
      fields.recurrenceLimitKind === "count" && fields.recurrenceCount !== ""
        ? Number(fields.recurrenceCount)
        : null,
  };
  const recurrencePreview = isRecurring
    ? buildRecurrencePreview(recurrenceInput)
    : null;
  const recurrenceTooLong =
    isRecurring &&
    recurrencePreview === null &&
    recurrenceExceedsMax(recurrenceInput);
  const fieldErrors =
    state.kind === "validation-error" ? state.fieldErrors : {};
  const generalMessages =
    state.kind === "validation-error" ? state.general : [];

  const topLevelMessage =
    state.kind === "address-not-geocoded"
      ? ADDRESS_NOT_GEOCODED_MESSAGE
      : state.kind === "geocoding-unavailable"
        ? GEOCODING_UNAVAILABLE_MESSAGE
        : state.kind === "invalid-reference"
          ? state.message
          : state.kind === "rate-limited"
            ? RATE_LIMITED_MESSAGE
            : state.kind === "network-error"
              ? NETWORK_ERROR_MESSAGE
              : null;

  const matchSectionProps = {
    values: fields,
    fieldErrors,
    onChange: updateFields,
    testIdPrefix: "criar-partida",
  };

  if (auth.status !== "authenticated") {
    return (
      <main className="flex flex-1 flex-col items-center justify-center gap-6 bg-background px-6 py-16 text-foreground">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </main>
    );
  }

  if (state.kind === "success") {
    const match = state.match;
    const isSeries = match.occurrenceCount > 1;

    return (
      <main className="flex flex-1 flex-col items-center justify-center gap-6 bg-background px-6 py-16 text-foreground">
        <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
          Criar partida
        </h1>

        <div
          role="status"
          aria-live="polite"
          data-testid="criar-partida-success"
          className="flex w-full max-w-sm flex-col items-center gap-4 rounded-lg border border-border bg-card p-6 text-center text-card-foreground"
        >
          <p className="text-sm font-medium text-[var(--color-success)]">
            {isSeries
              ? `Série criada com ${match.occurrenceCount} datas`
              : "Partida criada com sucesso!"}
          </p>

          <p
            data-testid="criar-partida-success-name"
            className="text-lg font-semibold"
          >
            {match.name}
          </p>

          <p className="text-sm text-muted-foreground">
            {match.addressStreet}, {match.addressNeighborhood} —{" "}
            {match.addressCity}/{match.addressState}
          </p>

          {isSeries && (
            <ul
              data-testid="criar-partida-success-occurrences"
              className="flex w-full flex-col gap-1 text-sm"
            >
              {match.occurrences.map((occurrence) => (
                <li key={occurrence.occurrenceId}>
                  <Link
                    href={`/matches/${match.id}?occurrenceId=${occurrence.occurrenceId}`}
                    data-testid={`criar-partida-success-occurrence-${occurrence.occurrenceId}`}
                    className="font-semibold text-primary underline-offset-4 hover:underline"
                  >
                    {formatOccurrenceWithWeekday(new Date(occurrence.startsAt))}
                  </Link>
                </li>
              ))}
            </ul>
          )}

          {state.groupInvites.length > 0 && (
            <ul
              data-testid="criar-partida-group-results"
              className="flex w-full flex-col gap-3 text-left text-sm"
            >
              {state.groupInvites.map((outcome) => (
                <li
                  key={outcome.groupId}
                  data-testid={`criar-partida-group-result-${outcome.groupId}`}
                  className="flex flex-col gap-1"
                >
                  <span className="font-semibold">{outcome.groupName}</span>
                  {outcome.error ? (
                    <span className="text-[var(--color-danger)]">
                      {outcome.error}
                    </span>
                  ) : (
                    <>
                      <span>
                        {outcome.result?.invited.length ?? 0} convidado(s)
                        {outcome.result?.invited.some(
                          (member) => member.status === "Pending",
                        )
                          ? ", aguardando sua aprovação"
                          : ""}
                        .
                      </span>
                      {(outcome.result?.notInvited ?? []).map((member) => (
                        <span
                          key={member.memberId}
                          className="text-muted-foreground"
                        >
                          {member.name}: {notInvitedReason(member.reason)}
                        </span>
                      ))}
                    </>
                  )}
                </li>
              ))}
            </ul>
          )}

          <CoverImagePicker
            matchId={match.id}
            cover={{
              coverImageUrl: match.coverImageUrl,
              coverImageSource: match.coverImageSource ?? "None",
            }}
            onChange={(cover) =>
              setState({
                kind: "success",
                match: { ...match, ...cover },
                groupInvites: state.groupInvites,
              })
            }
            testIdPrefix="criar-partida-capa"
            previewTestId="criar-partida-success-cover-image"
          />

          <Button
            type="button"
            variant="outline"
            data-testid="criar-partida-nova-button"
            onClick={() => {
              setFields(initialFields);
              setSelectedGroupIds([]);
              setState({ kind: "idle" });
            }}
          >
            Criar outra partida
          </Button>
        </div>
      </main>
    );
  }

  return (
    <main className="flex flex-1 flex-col items-center justify-center gap-6 bg-background px-6 py-16 text-foreground">
      <div className="flex items-center gap-4">
        <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
          Criar partida
        </h1>
        <NotificationBell />
      </div>

      <form
        onSubmit={handleSubmit}
        data-testid="criar-partida-form"
        className="flex w-full max-w-2xl flex-col gap-6 rounded-lg border border-border bg-card p-6 text-card-foreground"
      >
        <MatchBasicsFieldset {...matchSectionProps} />

        <MatchPricingFieldset {...matchSectionProps} />

        <fieldset className="flex flex-col gap-4">
          <legend className="text-sm font-semibold uppercase tracking-wide text-muted-foreground">
            Data, horário e capacidade
          </legend>

          <div className="grid gap-4 sm:grid-cols-2">
            <div className="flex flex-col gap-1.5">
              <Label htmlFor="startsAt">Início</Label>
              <Input
                id="startsAt"
                name="startsAt"
                type="datetime-local"
                required
                aria-invalid={Boolean(fieldErrors.startsAt)}
                value={fields.startsAt}
                onChange={(event) =>
                  updateField("startsAt", event.target.value)
                }
                data-testid="criar-partida-starts-at-input"
              />
              <FieldError
                testId="criar-partida-starts-at-error"
                message={fieldErrors.startsAt}
              />
            </div>

            <div className="flex flex-col gap-1.5">
              <Label htmlFor="endsAt">Término</Label>
              <Input
                id="endsAt"
                name="endsAt"
                type="datetime-local"
                required
                aria-invalid={Boolean(fieldErrors.endsAt)}
                value={fields.endsAt}
                onChange={(event) => updateField("endsAt", event.target.value)}
                data-testid="criar-partida-ends-at-input"
              />
              <FieldError
                testId="criar-partida-ends-at-error"
                message={fieldErrors.endsAt}
              />
            </div>
          </div>

          <div className="flex flex-col gap-1.5">
            <Label htmlFor="recurrenceType">Repetição</Label>
            <select
              id="recurrenceType"
              name="recurrenceType"
              aria-invalid={Boolean(fieldErrors.recurrenceType)}
              value={fields.recurrenceType}
              onChange={(event) =>
                updateField(
                  "recurrenceType",
                  event.target.value as RecurrenceType,
                )
              }
              data-testid="criar-partida-recurrence-type"
              className={selectClassName}
            >
              {RECURRENCE_TYPES.map((type) => (
                <option key={type.id} value={type.id}>
                  {type.label}
                </option>
              ))}
            </select>
            <FieldError
              testId="criar-partida-recurrence-type-error"
              message={fieldErrors.recurrenceType}
            />
          </div>

          {isRecurring && (
            <div className="grid gap-4 sm:grid-cols-2">
              <div className="flex flex-col gap-1.5">
                <Label htmlFor="recurrenceLimitKind">Terminar por</Label>
                <select
                  id="recurrenceLimitKind"
                  name="recurrenceLimitKind"
                  value={fields.recurrenceLimitKind}
                  onChange={(event) =>
                    updateField(
                      "recurrenceLimitKind",
                      event.target.value === "count" ? "count" : "endDate",
                    )
                  }
                  data-testid="criar-partida-recurrence-limit-kind"
                  className={selectClassName}
                >
                  <option value="endDate">Data final</option>
                  <option value="count">Quantidade de datas</option>
                </select>
              </div>

              {fields.recurrenceLimitKind === "endDate" ? (
                <div className="flex flex-col gap-1.5">
                  <Label htmlFor="recurrenceEndDate">Data final</Label>
                  <Input
                    id="recurrenceEndDate"
                    name="recurrenceEndDate"
                    type="date"
                    required
                    aria-invalid={Boolean(fieldErrors.recurrenceEndDate)}
                    value={fields.recurrenceEndDate}
                    onChange={(event) =>
                      updateField("recurrenceEndDate", event.target.value)
                    }
                    data-testid="criar-partida-recurrence-end-date"
                  />
                  <FieldError
                    testId="criar-partida-recurrence-end-date-error"
                    message={fieldErrors.recurrenceEndDate}
                  />
                </div>
              ) : (
                <div className="flex flex-col gap-1.5">
                  <Label htmlFor="recurrenceCount">Quantidade de datas</Label>
                  <Input
                    id="recurrenceCount"
                    name="recurrenceCount"
                    type="number"
                    min={MIN_RECURRENCE_COUNT}
                    max={MAX_RECURRENCE_COUNT}
                    required
                    aria-invalid={Boolean(fieldErrors.recurrenceCount)}
                    value={fields.recurrenceCount}
                    onChange={(event) =>
                      updateField("recurrenceCount", event.target.value)
                    }
                    data-testid="criar-partida-recurrence-count"
                  />
                  <FieldError
                    testId="criar-partida-recurrence-count-error"
                    message={fieldErrors.recurrenceCount}
                  />
                </div>
              )}
            </div>
          )}

          <div aria-live="polite">
            {recurrencePreview !== null && (
              <p
                data-testid="criar-partida-recurrence-preview"
                className="text-sm text-muted-foreground"
              >
                {recurrencePreview}
              </p>
            )}
            {recurrenceTooLong && (
              <p
                data-testid="criar-partida-recurrence-too-long"
                className="text-sm text-destructive"
              >
                A série passa de 52 datas; escolha uma data final mais próxima.
              </p>
            )}
          </div>

          <div className="grid gap-4 sm:grid-cols-2">
            <div className="flex flex-col gap-1.5">
              <Label htmlFor="totalCapacity">Capacidade total</Label>
              <Input
                id="totalCapacity"
                name="totalCapacity"
                type="number"
                min={1}
                max={1000}
                required
                aria-invalid={Boolean(fieldErrors.totalCapacity)}
                value={fields.totalCapacity}
                onChange={(event) =>
                  updateField("totalCapacity", event.target.value)
                }
                data-testid="criar-partida-total-capacity-input"
              />
              <FieldError
                testId="criar-partida-total-capacity-error"
                message={fieldErrors.totalCapacity}
              />
            </div>

            <div className="flex flex-col gap-1.5">
              <Label htmlFor="minimumPlayers">Mínimo de jogadores</Label>
              <Input
                id="minimumPlayers"
                name="minimumPlayers"
                type="number"
                min={1}
                required
                aria-invalid={Boolean(fieldErrors.minimumPlayers)}
                value={fields.minimumPlayers}
                onChange={(event) =>
                  updateField("minimumPlayers", event.target.value)
                }
                data-testid="criar-partida-minimum-players-input"
              />
              <FieldError
                testId="criar-partida-minimum-players-error"
                message={fieldErrors.minimumPlayers}
              />
            </div>
          </div>
        </fieldset>

        <MatchAddressFieldset {...matchSectionProps} />

        <GroupInvitePicker
          groups={groups}
          selected={selectedGroupIds}
          onChange={setSelectedGroupIds}
          disabled={isLoading}
        />

        {topLevelMessage && (
          <p
            role="alert"
            data-testid="criar-partida-error"
            className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
          >
            {topLevelMessage}
          </p>
        )}

        {state.kind === "match-limit-reached" && (
          <div
            role="alert"
            data-testid="criar-partida-limit"
            className="flex flex-col gap-2 rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
          >
            <p>{state.message}</p>
            <Link
              href="/assinatura"
              data-testid="criar-partida-limit-assinar"
              className="underline underline-offset-4"
            >
              Ver a assinatura de organizador
            </Link>
          </div>
        )}

        {generalMessages.length > 0 && (
          <ul
            role="alert"
            data-testid="criar-partida-error"
            className="list-disc space-y-1 rounded-md bg-[var(--color-danger-bg)] px-4 py-3 pl-8 text-sm font-medium text-[var(--color-danger)]"
          >
            {generalMessages.map((message) => (
              <li key={message}>{message}</li>
            ))}
          </ul>
        )}

        <Button
          type="submit"
          disabled={isLoading}
          data-testid="criar-partida-submit"
        >
          {isLoading ? "Criando…" : "Criar partida"}
        </Button>
      </form>
    </main>
  );
}
