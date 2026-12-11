"use client";

import { useEffect, useState, type ChangeEvent, type FormEvent } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import Image from "next/image";
import { useAuth } from "@/lib/auth-context";
import { apiFetch } from "@/lib/session";
import {
  COMPETITION_LEVELS,
  SPORT_CATEGORIES,
} from "@/lib/match-reference-data";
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
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";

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

const APPROVAL_MODES = [
  { id: "Manual", label: "Manual" },
  { id: "Automatic", label: "Automática" },
] as const;

const BRAZILIAN_STATES = [
  ["AC", "Acre"],
  ["AL", "Alagoas"],
  ["AP", "Amapá"],
  ["AM", "Amazonas"],
  ["BA", "Bahia"],
  ["CE", "Ceará"],
  ["DF", "Distrito Federal"],
  ["ES", "Espírito Santo"],
  ["GO", "Goiás"],
  ["MA", "Maranhão"],
  ["MT", "Mato Grosso"],
  ["MS", "Mato Grosso do Sul"],
  ["MG", "Minas Gerais"],
  ["PA", "Pará"],
  ["PB", "Paraíba"],
  ["PR", "Paraná"],
  ["PE", "Pernambuco"],
  ["PI", "Piauí"],
  ["RJ", "Rio de Janeiro"],
  ["RN", "Rio Grande do Norte"],
  ["RS", "Rio Grande do Sul"],
  ["RO", "Rondônia"],
  ["RR", "Roraima"],
  ["SC", "Santa Catarina"],
  ["SP", "São Paulo"],
  ["SE", "Sergipe"],
  ["TO", "Tocantins"],
] as const;

type FormFields = {
  name: string;
  description: string;
  sportCategoryId: string;
  competitionLevelId: string;
  minAge: string;
  maxAge: string;
  isFree: boolean;
  pricePerParticipant: string;
  approvalMode: string;
  additionalInstructions: string;
  startsAt: string;
  endsAt: string;
  recurrenceType: RecurrenceType;
  recurrenceLimitKind: "endDate" | "count";
  recurrenceEndDate: string;
  recurrenceCount: string;
  totalCapacity: string;
  minimumPlayers: string;
  addressStreet: string;
  addressNeighborhood: string;
  addressCity: string;
  addressState: string;
  addressZipCode: string;
};

const initialFields: FormFields = {
  name: "",
  description: "",
  sportCategoryId: "",
  competitionLevelId: "",
  minAge: "",
  maxAge: "",
  isFree: false,
  pricePerParticipant: "",
  approvalMode: "",
  additionalInstructions: "",
  startsAt: "",
  endsAt: "",
  recurrenceType: "Single",
  recurrenceLimitKind: "endDate",
  recurrenceEndDate: "",
  recurrenceCount: "",
  totalCapacity: "",
  minimumPlayers: "",
  addressStreet: "",
  addressNeighborhood: "",
  addressCity: "",
  addressState: "",
  addressZipCode: "",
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
  occurrenceCount: number;
  occurrences: { occurrenceId: string; startsAt: string; endsAt: string }[];
};

type ProblemDetails = { type?: string; title?: string };
type ValidationProblemDetails = { errors?: Record<string, string[]> };

type SubmitState =
  | { kind: "idle" }
  | { kind: "loading" }
  | { kind: "success"; match: MatchResponse }
  | { kind: "address-not-geocoded" }
  | { kind: "geocoding-unavailable" }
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

/**
 * Mapeia `ValidationProblemDetails.errors` para o campo local correspondente
 * por sufixo, case-insensitive — ver comentário no topo do arquivo. Chaves
 * sem campo correspondente (não deveria acontecer, mas é tratado em
 * segurança) caem em `general`, mostradas num alerta genérico.
 */
function extractFieldErrors(errors: Record<string, string[]>): {
  fieldErrors: Partial<Record<keyof FormFields, string>>;
  general: string[];
} {
  const fieldErrors: Partial<Record<keyof FormFields, string>> = {};
  const general: string[] = [];

  for (const [key, messages] of Object.entries(errors)) {
    const matchedField = FIELD_NAMES.find((field) =>
      key.toLowerCase().endsWith(field.toLowerCase()),
    );

    if (matchedField) {
      fieldErrors[matchedField] = messages[0] ?? GENERIC_VALIDATION_MESSAGE;
    } else {
      general.push(...messages);
    }
  }

  return { fieldErrors, general };
}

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

const selectClassName =
  "h-8 w-full min-w-0 rounded-lg border border-input bg-transparent px-2.5 py-1 text-base transition-colors outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 disabled:pointer-events-none disabled:cursor-not-allowed disabled:opacity-50 aria-invalid:border-destructive aria-invalid:ring-3 aria-invalid:ring-destructive/20 md:text-sm dark:bg-input/30";

const textareaClassName =
  "w-full min-w-0 rounded-lg border border-input bg-transparent px-2.5 py-2 text-base transition-colors outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 disabled:pointer-events-none disabled:cursor-not-allowed disabled:opacity-50 aria-invalid:border-destructive aria-invalid:ring-3 aria-invalid:ring-destructive/20 md:text-sm dark:bg-input/30";

function FieldError({ testId, message }: { testId: string; message?: string }) {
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

export default function CriarPartidaPage() {
  const router = useRouter();
  const auth = useAuth();
  const [fields, setFields] = useState<FormFields>(initialFields);
  const [state, setState] = useState<SubmitState>({ kind: "idle" });

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace("/login?redirect=/partidas/criar");
    }
  }, [auth.status, router]);

  function updateField<K extends keyof FormFields>(
    key: K,
    value: FormFields[K],
  ) {
    setFields((previous) => ({ ...previous, [key]: value }));
  }

  function handleIsFreeChange(event: ChangeEvent<HTMLInputElement>) {
    const checked = event.target.checked;
    setFields((previous) => ({
      ...previous,
      isFree: checked,
      pricePerParticipant: checked ? "" : previous.pricePerParticipant,
    }));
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
      name: fields.name,
      description: fields.description.trim() === "" ? null : fields.description,
      sportCategoryId: fields.sportCategoryId,
      competitionLevelId: fields.competitionLevelId,
      minAge: fields.minAge === "" ? null : Number(fields.minAge),
      maxAge: fields.maxAge === "" ? null : Number(fields.maxAge),
      isFree: fields.isFree,
      pricePerParticipant:
        fields.isFree || fields.pricePerParticipant === ""
          ? null
          : Number(fields.pricePerParticipant),
      approvalMode: fields.approvalMode,
      additionalInstructions:
        fields.additionalInstructions.trim() === ""
          ? null
          : fields.additionalInstructions,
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
      addressStreet: fields.addressStreet,
      addressNeighborhood: fields.addressNeighborhood,
      addressCity: fields.addressCity,
      addressState: fields.addressState,
      addressZipCode: fields.addressZipCode.replace(/\D/g, ""),
    };

    try {
      const response = await apiFetch("/api/v1/matches", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(body),
      });

      if (response.status === 201) {
        const match = (await response.json()) as MatchResponse;
        setState({ kind: "success", match });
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
          <Image
            src={match.coverImageUrl}
            alt=""
            width={640}
            height={240}
            data-testid="criar-partida-success-cover-image"
            className="h-32 w-full rounded-md object-cover"
          />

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

          <Button
            type="button"
            variant="outline"
            data-testid="criar-partida-nova-button"
            onClick={() => {
              setFields(initialFields);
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
      <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
        Criar partida
      </h1>

      <form
        onSubmit={handleSubmit}
        data-testid="criar-partida-form"
        className="flex w-full max-w-2xl flex-col gap-6 rounded-lg border border-border bg-card p-6 text-card-foreground"
      >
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
              value={fields.name}
              onChange={(event) => updateField("name", event.target.value)}
              data-testid="criar-partida-name-input"
            />
            <FieldError
              testId="criar-partida-name-error"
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
              value={fields.description}
              onChange={(event) =>
                updateField("description", event.target.value)
              }
              data-testid="criar-partida-description-textarea"
              className={textareaClassName}
            />
            <FieldError
              testId="criar-partida-description-error"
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
                value={fields.sportCategoryId}
                onChange={(event) =>
                  updateField("sportCategoryId", event.target.value)
                }
                data-testid="criar-partida-sport-category-select"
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
                testId="criar-partida-sport-category-error"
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
                value={fields.competitionLevelId}
                onChange={(event) =>
                  updateField("competitionLevelId", event.target.value)
                }
                data-testid="criar-partida-competition-level-select"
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
                testId="criar-partida-competition-level-error"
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
                value={fields.minAge}
                onChange={(event) => updateField("minAge", event.target.value)}
                data-testid="criar-partida-min-age-input"
              />
              <FieldError
                testId="criar-partida-min-age-error"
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
                value={fields.maxAge}
                onChange={(event) => updateField("maxAge", event.target.value)}
                data-testid="criar-partida-max-age-input"
              />
              <FieldError
                testId="criar-partida-max-age-error"
                message={fieldErrors.maxAge}
              />
            </div>
          </div>
        </fieldset>

        <fieldset className="flex flex-col gap-4">
          <legend className="text-sm font-semibold uppercase tracking-wide text-muted-foreground">
            Preço e aprovação
          </legend>

          <div className="flex items-center gap-2">
            <input
              id="isFree"
              name="isFree"
              type="checkbox"
              checked={fields.isFree}
              onChange={handleIsFreeChange}
              data-testid="criar-partida-is-free-checkbox"
              className="h-4 w-4 rounded border-input accent-[var(--color-accent)]"
            />
            <Label htmlFor="isFree">Partida gratuita</Label>
          </div>

          <div className="flex flex-col gap-1.5">
            <Label htmlFor="pricePerParticipant">
              Preço por participante (R$)
            </Label>
            <Input
              id="pricePerParticipant"
              name="pricePerParticipant"
              type="number"
              step="0.01"
              min="0.01"
              max="100000"
              disabled={fields.isFree}
              required={!fields.isFree}
              aria-invalid={Boolean(fieldErrors.pricePerParticipant)}
              value={fields.pricePerParticipant}
              onChange={(event) =>
                updateField("pricePerParticipant", event.target.value)
              }
              data-testid="criar-partida-price-input"
            />
            <FieldError
              testId="criar-partida-price-error"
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
              value={fields.approvalMode}
              onChange={(event) =>
                updateField("approvalMode", event.target.value)
              }
              data-testid="criar-partida-approval-mode-select"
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
              testId="criar-partida-approval-mode-error"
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
              value={fields.additionalInstructions}
              onChange={(event) =>
                updateField("additionalInstructions", event.target.value)
              }
              data-testid="criar-partida-additional-instructions-textarea"
              className={textareaClassName}
            />
            <FieldError
              testId="criar-partida-additional-instructions-error"
              message={fieldErrors.additionalInstructions}
            />
          </div>
        </fieldset>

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
              value={fields.addressStreet}
              onChange={(event) =>
                updateField("addressStreet", event.target.value)
              }
              data-testid="criar-partida-address-street-input"
            />
            <FieldError
              testId="criar-partida-address-street-error"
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
                value={fields.addressNeighborhood}
                onChange={(event) =>
                  updateField("addressNeighborhood", event.target.value)
                }
                data-testid="criar-partida-address-neighborhood-input"
              />
              <FieldError
                testId="criar-partida-address-neighborhood-error"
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
                value={fields.addressCity}
                onChange={(event) =>
                  updateField("addressCity", event.target.value)
                }
                data-testid="criar-partida-address-city-input"
              />
              <FieldError
                testId="criar-partida-address-city-error"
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
                value={fields.addressState}
                onChange={(event) =>
                  updateField("addressState", event.target.value)
                }
                data-testid="criar-partida-address-state-select"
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
                testId="criar-partida-address-state-error"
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
                value={fields.addressZipCode}
                onChange={(event) =>
                  updateField("addressZipCode", event.target.value)
                }
                data-testid="criar-partida-address-zip-code-input"
              />
              <FieldError
                testId="criar-partida-address-zip-code-error"
                message={fieldErrors.addressZipCode}
              />
            </div>
          </div>
        </fieldset>

        {topLevelMessage && (
          <p
            role="alert"
            data-testid="criar-partida-error"
            className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
          >
            {topLevelMessage}
          </p>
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
