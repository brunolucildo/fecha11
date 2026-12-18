"use client";

import {
  computeEnd,
  DEFAULT_DURATION_MINUTES,
  DURATION_OPTIONS,
} from "@/lib/match-duration";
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
  openSlotsText,
  parseWholeNumber,
  PREFILLED_SLOTS_HELP,
  validatePrefilledSlots,
} from "@/lib/prefilled-slots";
import {
  FieldError,
  FormSection,
  MatchAddressFieldset,
  MatchBasicsFieldset,
  MatchPricingFieldset,
  selectClassName,
} from "@/components/match-form-fields";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { PageShell, PageTitle } from "@/components/ui/page";
import { AlertCircle, CircleCheck, Info } from "lucide-react";
import { CoverImagePicker } from "@/components/cover-image-picker";
import { PromoteMatch } from "@/components/promote-match";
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
  // Data, hora de início e duração são o que a pessoa digita; `startsAt`/`endsAt`
  // (hora local) são derivados por `updateSchedule` e seguem para o back.
  startDate: string;
  startTime: string;
  durationMinutes: string;
  startsAt: string;
  endsAt: string;
  recurrenceType: RecurrenceType;
  recurrenceLimitKind: "endDate" | "count";
  recurrenceEndDate: string;
  recurrenceCount: string;
  totalCapacity: string;
  minimumPlayers: string;
  prefilledSlots: string;
};

const initialFields: FormFields = {
  ...initialMatchFormValues,
  startDate: "",
  startTime: "",
  durationMinutes: String(DEFAULT_DURATION_MINUTES),
  startsAt: "",
  endsAt: "",
  recurrenceType: "Single",
  recurrenceLimitKind: "endDate",
  recurrenceEndDate: "",
  recurrenceCount: "",
  totalCapacity: "",
  minimumPlayers: "",
  prefilledSlots: "",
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
  "prefilledSlots",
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
  shareCode: string;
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

  function updateSchedule(
    patch: Partial<
      Pick<FormFields, "startDate" | "startTime" | "durationMinutes">
    >,
  ) {
    setFields((previous) => {
      const next = { ...previous, ...patch };
      const { endsAt } = computeEnd(
        next.startDate,
        next.startTime,
        next.durationMinutes,
      );
      return {
        ...next,
        startsAt:
          next.startDate && next.startTime
            ? `${next.startDate}T${next.startTime}`
            : "",
        endsAt,
      };
    });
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
            startsAt: "Informe a data e a hora de início.",
          }),
          ...(!endsAtIso && { endsAt: "Informe a duração da partida." }),
        },
        general: [],
      });
      return;
    }

    const prefilledError = validatePrefilledSlots(
      fields.prefilledSlots,
      parseWholeNumber(fields.totalCapacity),
    );
    if (prefilledError !== null) {
      setState({
        kind: "validation-error",
        fieldErrors: { prefilledSlots: prefilledError },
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
      ...(fields.prefilledSlots.trim() !== "" && {
        prefilledSlots: Number(fields.prefilledSlots),
      }),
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

  const computedEnd = computeEnd(
    fields.startDate,
    fields.startTime,
    fields.durationMinutes,
  );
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
      <PageShell className="items-center justify-center">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </PageShell>
    );
  }

  if (state.kind === "success") {
    const match = state.match;
    const isSeries = match.occurrenceCount > 1;

    return (
      <PageShell>
        <PageTitle title="Criar partida" />

        <div
          role="status"
          aria-live="polite"
          data-testid="criar-partida-success"
          className="flex w-full flex-col gap-4 rounded-xl border border-border bg-card p-5 text-card-foreground shadow-card md:p-6"
        >
          <p className="inline-flex w-fit items-center gap-2 rounded-full bg-success-bg px-4 py-2 text-sm font-semibold text-success">
            <CircleCheck aria-hidden="true" className="size-4" />
            {isSeries
              ? `Série criada com ${match.occurrenceCount} datas`
              : "Partida criada com sucesso!"}
          </p>

          <p
            data-testid="criar-partida-success-name"
            className="headline text-3xl"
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
              className="flex w-full flex-col gap-2 text-sm"
            >
              {match.occurrences.map((occurrence) => (
                <li
                  key={occurrence.occurrenceId}
                  className="rounded-xl border border-border px-4 py-3"
                >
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
                  className="flex flex-col gap-1 rounded-xl bg-muted px-4 py-3"
                >
                  <span className="font-semibold">{outcome.groupName}</span>
                  {outcome.error ? (
                    <span className="text-danger">{outcome.error}</span>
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

          <PromoteMatch
            matchId={match.id}
            shareCode={match.shareCode}
            name={match.name}
            startsAt={match.startsAt}
            neighborhood={match.addressNeighborhood}
            city={match.addressCity}
          />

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
      </PageShell>
    );
  }

  return (
    <PageShell>
      <PageTitle
        title="Criar partida"
        description="Conte o essencial e chame a galera. Dá para ajustar tudo depois."
      />

      <form
        onSubmit={handleSubmit}
        data-testid="criar-partida-form"
        className="flex w-full flex-col gap-5"
      >
        <MatchBasicsFieldset {...matchSectionProps} />

        <MatchPricingFieldset {...matchSectionProps} />

        <FormSection legend="Data, horário e capacidade">
          <div className="grid gap-5 sm:grid-cols-3">
            <div className="flex flex-col gap-2">
              <Label htmlFor="startDate">Data</Label>
              <Input
                id="startDate"
                name="startDate"
                type="date"
                required
                aria-invalid={Boolean(fieldErrors.startsAt)}
                value={fields.startDate}
                onChange={(event) =>
                  updateSchedule({ startDate: event.target.value })
                }
                data-testid="criar-partida-start-date-input"
              />
            </div>

            <div className="flex flex-col gap-2">
              <Label htmlFor="startTime">Hora de início</Label>
              <Input
                id="startTime"
                name="startTime"
                type="time"
                required
                aria-invalid={Boolean(fieldErrors.startsAt)}
                value={fields.startTime}
                onChange={(event) =>
                  updateSchedule({ startTime: event.target.value })
                }
                data-testid="criar-partida-start-time-input"
              />
            </div>

            <div className="flex flex-col gap-2">
              <Label htmlFor="durationMinutes">Duração (h:mm)</Label>
              <select
                id="durationMinutes"
                name="durationMinutes"
                aria-invalid={Boolean(fieldErrors.endsAt)}
                value={fields.durationMinutes}
                onChange={(event) =>
                  updateSchedule({ durationMinutes: event.target.value })
                }
                data-testid="criar-partida-duration-select"
                className={selectClassName}
              >
                {DURATION_OPTIONS.map((option) => (
                  <option key={option.value} value={option.value}>
                    {option.label}
                  </option>
                ))}
              </select>
            </div>
          </div>

          <FieldError
            testId="criar-partida-starts-at-error"
            message={fieldErrors.startsAt}
          />
          <FieldError
            testId="criar-partida-ends-at-error"
            message={fieldErrors.endsAt}
          />

          {computedEnd.endTime && (
            <p
              role="status"
              data-testid="criar-partida-end-time"
              className="-mt-2 text-sm text-muted-foreground"
            >
              Termina às{" "}
              <span className="score text-base text-foreground">
                {computedEnd.endTime}
              </span>
              {computedEnd.nextDay ? " do dia seguinte" : ""}.
            </p>
          )}

          <div className="flex flex-col gap-2">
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
            <div className="grid gap-5 sm:grid-cols-2">
              <div className="flex flex-col gap-2">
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
                <div className="flex flex-col gap-2">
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
                <div className="flex flex-col gap-2">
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
                className="flex items-start gap-2 rounded-xl bg-muted px-4 py-3 text-sm text-foreground"
              >
                <Info
                  aria-hidden="true"
                  className="mt-0.5 size-4 shrink-0 text-primary"
                />
                {recurrencePreview}
              </p>
            )}
            {recurrenceTooLong && (
              <p
                data-testid="criar-partida-recurrence-too-long"
                className="flex items-start gap-2 text-sm font-medium text-danger"
              >
                <AlertCircle
                  aria-hidden="true"
                  className="mt-0.5 size-4 shrink-0"
                />
                A série passa de 52 datas; escolha uma data final mais próxima.
              </p>
            )}
          </div>

          <div className="grid gap-5 sm:grid-cols-2">
            <div className="flex flex-col gap-2">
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

            <div className="flex flex-col gap-2">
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

          <div className="flex flex-col gap-2">
            <Label htmlFor="prefilledSlots">
              Já confirmados (incluindo você)
            </Label>
            <Input
              id="prefilledSlots"
              name="prefilledSlots"
              type="text"
              inputMode="numeric"
              aria-invalid={Boolean(fieldErrors.prefilledSlots)}
              aria-describedby="prefilledSlots-help prefilledSlots-open"
              value={fields.prefilledSlots}
              onChange={(event) =>
                updateField("prefilledSlots", event.target.value)
              }
              data-testid="criar-partida-prefilled-slots-input"
            />
            <p
              id="prefilledSlots-help"
              className="text-sm text-muted-foreground"
            >
              {PREFILLED_SLOTS_HELP}
            </p>
            <p
              id="prefilledSlots-open"
              role="status"
              className="text-sm font-medium"
              data-testid="criar-partida-open-slots"
            >
              {openSlotsText(
                fields.prefilledSlots,
                parseWholeNumber(fields.totalCapacity),
              )}
            </p>
            <FieldError
              testId="criar-partida-prefilled-slots-error"
              message={fieldErrors.prefilledSlots}
            />
          </div>
        </FormSection>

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
            className="rounded-md bg-danger-bg px-4 py-3 text-sm font-medium text-danger"
          >
            {topLevelMessage}
          </p>
        )}

        {state.kind === "match-limit-reached" && (
          <div
            role="alert"
            data-testid="criar-partida-limit"
            className="flex flex-col gap-2 rounded-md bg-danger-bg px-4 py-3 text-sm font-medium text-danger"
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
            className="list-disc space-y-1 rounded-md bg-danger-bg px-4 py-3 pl-8 text-sm font-medium text-danger"
          >
            {generalMessages.map((message) => (
              <li key={message}>{message}</li>
            ))}
          </ul>
        )}

        <div className="sticky bottom-(--app-bottom-nav-h) z-10 -mx-5 bg-background px-5 py-3 shadow-bar md:static md:mx-0 md:bg-transparent md:p-0 md:shadow-none">
          <Button
            type="submit"
            size="lg"
            disabled={isLoading}
            data-testid="criar-partida-submit"
            className="w-full"
          >
            {isLoading ? "Criando…" : "Criar partida"}
          </Button>
        </div>
      </form>
    </PageShell>
  );
}
