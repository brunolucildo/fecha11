"use client";

import { useEffect, useRef, useState, type FormEvent } from "react";
import { useRouter } from "next/navigation";
import Link from "next/link";
import { useAuth } from "@/lib/auth-context";
import { logoutAndGoHome } from "@/lib/logout-redirect";
import { apiFetch } from "@/lib/session";
import { Button } from "@/components/ui/button";
import { Badges } from "@/components/badges";
import { SubscriptionLink } from "@/components/subscription-link";
import { PlayerStatistics } from "@/components/player-statistics";
import { ReceivedReviews } from "@/components/received-reviews";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";

/**
 * Página "Perfil" (Fatia 3, `.plans/0005-user-profile-preferences-plan.md`,
 * R1/R2/R3/R4). Mantém a proteção de rota, o cartão de e-mail/ID, o link
 * "Trocar senha" e o botão "Sair" já existentes desde a Fatia 3 da spec 0003
 * (`web/e2e/password-recovery.spec.ts` depende de `perfil-email`,
 * `trocar-senha-link` e `logout-button` continuarem funcionando exatamente
 * como hoje) e acrescenta duas seções novas, cada uma com seu próprio
 * carregamento/estado de formulário/salvamento, independentes entre si:
 *
 * - "Dados pessoais" — `GET`/`PUT /api/v1/me/profile`.
 * - "Preferências esportivas" — `GET`/`PUT /api/v1/me/preferences`.
 *
 * Dados pessoais (telefone, endereço, data de nascimento) são PII
 * (`.docs/SECURITY.md`) — nunca passam por `console.log`/`console.error` em
 * nenhum caminho de erro desta página.
 */

type ProfileData = {
  id: string;
  fullName: string;
  displayName: string;
  photoUrl: string | null;
  birthDate: string | null;
  phone: string | null;
  addressStreet: string | null;
  addressCity: string | null;
  addressState: string | null;
  addressZipCode: string | null;
};

type PreferencesData = {
  id: string;
  preferredSportCategories: string[];
  preferredCompetitionLevels: string[];
  minPreferredAge: number | null;
  maxPreferredAge: number | null;
  maxDistanceKm: number | null;
  availableWeekdays: string[];
  preferredTimesOfDay: string[];
};

type FetchState<T> =
  { kind: "loading" } | { kind: "error" } | { kind: "loaded"; data: T };

type FormSubmitState =
  | { kind: "idle" }
  | { kind: "loading" }
  | { kind: "success" }
  | { kind: "validation-error"; messages: string[] }
  | { kind: "network-error" };

type ValidationProblemDetails = {
  errors?: Record<string, string[]>;
};

type ProfileFormFields = {
  birthDate: string;
  phone: string;
  addressStreet: string;
  addressCity: string;
  addressState: string;
  addressZipCode: string;
};

type PreferencesFormFields = {
  sportCategories: string[];
  competitionLevels: string[];
  weekdays: string[];
  timesOfDay: string[];
  minAge: string;
  maxAge: string;
  maxDistance: string;
};

const NETWORK_ERROR_MESSAGE =
  "Não foi possível falar com o servidor agora. Verifique sua conexão ou tente novamente em instantes.";
const LOAD_ERROR_MESSAGE =
  "Não foi possível carregar essas informações agora. Tente recarregar a página.";
const GENERIC_VALIDATION_MESSAGE =
  "Não foi possível salvar. Confira os dados informados.";

const SPORT_CATEGORIES = ["Futsal", "Society", "Campo"] as const;
const SPORT_CATEGORY_LABELS: Record<string, string> = {
  Futsal: "Futsal",
  Society: "Society (campo society)",
  Campo: "Campo",
};

const COMPETITION_LEVELS = ["Recreativo", "Rachao", "Campeonato"] as const;
const COMPETITION_LEVEL_LABELS: Record<string, string> = {
  Recreativo: "Recreativo",
  Rachao: "Racha",
  Campeonato: "Campeonato",
};

const WEEKDAYS = [
  "Sunday",
  "Monday",
  "Tuesday",
  "Wednesday",
  "Thursday",
  "Friday",
  "Saturday",
] as const;
const WEEKDAY_LABELS: Record<string, string> = {
  Sunday: "Domingo",
  Monday: "Segunda-feira",
  Tuesday: "Terça-feira",
  Wednesday: "Quarta-feira",
  Thursday: "Quinta-feira",
  Friday: "Sexta-feira",
  Saturday: "Sábado",
};

const TIMES_OF_DAY = ["Manha", "Tarde", "Noite"] as const;
const TIME_OF_DAY_LABELS: Record<string, string> = {
  Manha: "Manhã",
  Tarde: "Tarde",
  Noite: "Noite",
};

function toProfileFormFields(data: ProfileData): ProfileFormFields {
  return {
    birthDate: data.birthDate ?? "",
    phone: data.phone ?? "",
    addressStreet: data.addressStreet ?? "",
    addressCity: data.addressCity ?? "",
    addressState: data.addressState ?? "",
    addressZipCode: data.addressZipCode ?? "",
  };
}

function toPreferencesFormFields(data: PreferencesData): PreferencesFormFields {
  return {
    sportCategories: data.preferredSportCategories,
    competitionLevels: data.preferredCompetitionLevels,
    weekdays: data.availableWeekdays,
    timesOfDay: data.preferredTimesOfDay,
    minAge: data.minPreferredAge?.toString() ?? "",
    maxAge: data.maxPreferredAge?.toString() ?? "",
    maxDistance: data.maxDistanceKm?.toString() ?? "",
  };
}

function toggleValue(values: string[], value: string): string[] {
  return values.includes(value)
    ? values.filter((item) => item !== value)
    : [...values, value];
}

function parseOptionalInt(value: string): number | null {
  const trimmed = value.trim();

  if (trimmed === "") {
    return null;
  }

  const parsed = Number.parseInt(trimmed, 10);
  return Number.isNaN(parsed) ? null : parsed;
}

function emptyToNull(value: string): string | null {
  const trimmed = value.trim();
  return trimmed === "" ? null : trimmed;
}

async function extractValidationMessages(
  response: Response,
): Promise<string[]> {
  const problem = (await response
    .json()
    .catch(() => null)) as ValidationProblemDetails | null;
  return Object.values(problem?.errors ?? {}).flat();
}

export default function PerfilPage() {
  const router = useRouter();
  const auth = useAuth();

  // Marca um logout explícito (clique no botão) para que o efeito abaixo não
  // o confunda com o caso de a renovação silenciosa falhar (cookie presente
  // mas inválido/expirado) — só este último deve preservar
  // `?redirect=/perfil`; um logout explícito vai para a home (`/`).
  const isLoggingOutRef = useRef(false);
  const [loggingOut, setLoggingOut] = useState(false);

  const [profileFetch, setProfileFetch] = useState<FetchState<ProfileData>>({
    kind: "loading",
  });
  const [preferencesFetch, setPreferencesFetch] = useState<
    FetchState<PreferencesData>
  >({ kind: "loading" });

  const [profileFields, setProfileFields] = useState<ProfileFormFields | null>(
    null,
  );
  const [profileSubmit, setProfileSubmit] = useState<FormSubmitState>({
    kind: "idle",
  });

  const [preferencesFields, setPreferencesFields] =
    useState<PreferencesFormFields | null>(null);
  const [preferencesSubmit, setPreferencesSubmit] = useState<FormSubmitState>({
    kind: "idle",
  });

  useEffect(() => {
    if (auth.status === "anonymous" && !isLoggingOutRef.current) {
      router.replace("/login?redirect=/perfil");
    }
  }, [auth.status, router]);

  useEffect(() => {
    if (auth.status !== "authenticated") {
      return;
    }

    let cancelled = false;

    apiFetch("/api/v1/me/profile")
      .then(async (response) => {
        if (cancelled) {
          return;
        }

        if (!response.ok) {
          setProfileFetch({ kind: "error" });
          return;
        }

        const data = (await response.json()) as ProfileData;
        setProfileFetch({ kind: "loaded", data });
        setProfileFields(toProfileFormFields(data));
      })
      .catch(() => {
        if (!cancelled) {
          setProfileFetch({ kind: "error" });
        }
      });

    apiFetch("/api/v1/me/preferences")
      .then(async (response) => {
        if (cancelled) {
          return;
        }

        if (!response.ok) {
          setPreferencesFetch({ kind: "error" });
          return;
        }

        const data = (await response.json()) as PreferencesData;
        setPreferencesFetch({ kind: "loaded", data });
        setPreferencesFields(toPreferencesFormFields(data));
      })
      .catch(() => {
        if (!cancelled) {
          setPreferencesFetch({ kind: "error" });
        }
      });

    return () => {
      cancelled = true;
    };
  }, [auth.status]);

  async function handleLogout() {
    isLoggingOutRef.current = true;
    setLoggingOut(true);
    try {
      await logoutAndGoHome(auth.logout);
    } finally {
      setLoggingOut(false);
    }
  }

  function updateProfileField<K extends keyof ProfileFormFields>(
    key: K,
    value: string,
  ) {
    setProfileFields((previous) =>
      previous ? { ...previous, [key]: value } : previous,
    );
  }

  function handleProfileCancel() {
    if (profileFetch.kind === "loaded") {
      setProfileFields(toProfileFormFields(profileFetch.data));
    }
    setProfileSubmit({ kind: "idle" });
  }

  async function handleProfileSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();

    if (!profileFields) {
      return;
    }

    setProfileSubmit({ kind: "loading" });

    try {
      const response = await apiFetch("/api/v1/me/profile", {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          birthDate: emptyToNull(profileFields.birthDate),
          phone: emptyToNull(profileFields.phone),
          addressStreet: emptyToNull(profileFields.addressStreet),
          addressCity: emptyToNull(profileFields.addressCity),
          addressState:
            emptyToNull(profileFields.addressState)?.toUpperCase() ?? null,
          addressZipCode: emptyToNull(profileFields.addressZipCode),
        }),
      });

      if (response.ok) {
        const data = (await response.json()) as ProfileData;
        setProfileFetch({ kind: "loaded", data });
        setProfileFields(toProfileFormFields(data));
        setProfileSubmit({ kind: "success" });
        return;
      }

      if (response.status === 400) {
        const messages = await extractValidationMessages(response);
        setProfileSubmit({
          kind: "validation-error",
          messages:
            messages.length > 0 ? messages : [GENERIC_VALIDATION_MESSAGE],
        });
        return;
      }

      setProfileSubmit({ kind: "network-error" });
    } catch {
      setProfileSubmit({ kind: "network-error" });
    }
  }

  function togglePreference(
    group: "sportCategories" | "competitionLevels" | "weekdays" | "timesOfDay",
    value: string,
  ) {
    setPreferencesFields((previous) =>
      previous
        ? { ...previous, [group]: toggleValue(previous[group], value) }
        : previous,
    );
  }

  function updatePreferencesNumberField(
    key: "minAge" | "maxAge" | "maxDistance",
    value: string,
  ) {
    setPreferencesFields((previous) =>
      previous ? { ...previous, [key]: value } : previous,
    );
  }

  function handlePreferencesCancel() {
    if (preferencesFetch.kind === "loaded") {
      setPreferencesFields(toPreferencesFormFields(preferencesFetch.data));
    }
    setPreferencesSubmit({ kind: "idle" });
  }

  async function handlePreferencesSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();

    if (!preferencesFields) {
      return;
    }

    setPreferencesSubmit({ kind: "loading" });

    try {
      const response = await apiFetch("/api/v1/me/preferences", {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          preferredSportCategories: preferencesFields.sportCategories,
          preferredCompetitionLevels: preferencesFields.competitionLevels,
          minPreferredAge: parseOptionalInt(preferencesFields.minAge),
          maxPreferredAge: parseOptionalInt(preferencesFields.maxAge),
          maxDistanceKm: parseOptionalInt(preferencesFields.maxDistance),
          availableWeekdays: preferencesFields.weekdays,
          preferredTimesOfDay: preferencesFields.timesOfDay,
        }),
      });

      if (response.ok) {
        const data = (await response.json()) as PreferencesData;
        setPreferencesFetch({ kind: "loaded", data });
        setPreferencesFields(toPreferencesFormFields(data));
        setPreferencesSubmit({ kind: "success" });
        return;
      }

      if (response.status === 400) {
        const messages = await extractValidationMessages(response);
        setPreferencesSubmit({
          kind: "validation-error",
          messages:
            messages.length > 0 ? messages : [GENERIC_VALIDATION_MESSAGE],
        });
        return;
      }

      setPreferencesSubmit({ kind: "network-error" });
    } catch {
      setPreferencesSubmit({ kind: "network-error" });
    }
  }

  if (auth.status !== "authenticated") {
    return (
      <main className="flex flex-1 flex-col items-center justify-center gap-6 bg-background px-6 py-16 text-foreground">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </main>
    );
  }

  const profileIsLoading = profileSubmit.kind === "loading";
  const preferencesIsLoading = preferencesSubmit.kind === "loading";

  return (
    <main className="flex flex-1 flex-col items-center gap-10 bg-background px-6 py-16 text-foreground">
      <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
        Perfil
      </h1>

      <div className="flex w-full max-w-2xl flex-col gap-8">
        <div
          data-testid="perfil-card"
          className="flex w-full flex-col gap-4 rounded-lg border border-border bg-card p-6 text-card-foreground"
        >
          <div className="flex flex-col gap-1">
            <p className="text-sm text-muted-foreground">E-mail</p>
            <p data-testid="perfil-email" className="font-medium">
              {auth.user?.email}
            </p>
          </div>

          <div className="flex flex-col gap-1">
            <p className="text-sm text-muted-foreground">ID</p>
            <p data-testid="perfil-id" className="break-all font-mono text-xs">
              {auth.user?.id}
            </p>
          </div>

          <Link
            href="/perfil/senha"
            data-testid="trocar-senha-link"
            className="text-sm font-medium text-foreground underline underline-offset-4"
          >
            Trocar senha
          </Link>

          <SubscriptionLink />

          <Link
            href="/partidas/criar"
            data-testid="criar-partida-link"
            className="text-sm font-medium text-foreground underline underline-offset-4"
          >
            Criar partida
          </Link>

          <Link
            href="/minhas-partidas"
            data-testid="minhas-partidas-link"
            className="text-sm font-medium text-foreground underline underline-offset-4"
          >
            Minhas partidas
          </Link>

          <Link
            href="/grupos"
            data-testid="grupos-link"
            className="text-sm font-medium text-foreground underline underline-offset-4"
          >
            Meus grupos
          </Link>

          <Link
            href="/mensagens"
            data-testid="mensagens-link"
            className="text-sm font-medium text-foreground underline underline-offset-4"
          >
            Mensagens
          </Link>

          <Link
            href="/explorar"
            data-testid="explorar-link"
            className="text-sm font-medium text-foreground underline underline-offset-4"
          >
            Explorar partidas
          </Link>

          <Button
            type="button"
            variant="outline"
            onClick={handleLogout}
            disabled={loggingOut}
            data-testid="logout-button"
          >
            Sair
          </Button>
        </div>

        <section className="flex w-full flex-col gap-4 rounded-lg border border-border bg-card p-6 text-card-foreground">
          <h2 className="font-display text-lg font-semibold uppercase tracking-tight">
            Dados pessoais
          </h2>

          {profileFetch.kind === "loading" && (
            <p className="text-sm text-muted-foreground">Carregando…</p>
          )}

          {profileFetch.kind === "error" && (
            <p
              role="alert"
              data-testid="perfil-dados-error"
              className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
            >
              {LOAD_ERROR_MESSAGE}
            </p>
          )}

          {profileFetch.kind === "loaded" && profileFields && (
            <>
              <div className="flex items-center gap-4">
                <div className="flex size-12 shrink-0 items-center justify-center rounded-full bg-muted text-lg font-semibold text-muted-foreground">
                  {(profileFetch.data.displayName || profileFetch.data.fullName)
                    .trim()
                    .charAt(0)
                    .toUpperCase() || "?"}
                </div>

                <div className="flex flex-col gap-1">
                  <p className="font-medium">{profileFetch.data.fullName}</p>
                  <p className="text-sm text-muted-foreground">
                    Nome de exibição:{" "}
                    <span data-testid="perfil-display-name">
                      {profileFetch.data.displayName}
                    </span>
                  </p>
                </div>
              </div>

              <form
                onSubmit={handleProfileSubmit}
                data-testid="perfil-dados-form"
                className="flex flex-col gap-4"
              >
                <div className="flex flex-col gap-1.5">
                  <Label htmlFor="birthDate">Data de nascimento</Label>
                  <Input
                    id="birthDate"
                    name="birthDate"
                    type="date"
                    value={profileFields.birthDate}
                    onChange={(event) =>
                      updateProfileField("birthDate", event.target.value)
                    }
                    data-testid="perfil-dados-birthdate-input"
                  />
                </div>

                <div className="flex flex-col gap-1.5">
                  <Label htmlFor="phone">Telefone</Label>
                  <Input
                    id="phone"
                    name="phone"
                    type="tel"
                    value={profileFields.phone}
                    onChange={(event) =>
                      updateProfileField("phone", event.target.value)
                    }
                    data-testid="perfil-dados-phone-input"
                  />
                </div>

                <div className="flex flex-col gap-1.5">
                  <Label htmlFor="addressStreet">Endereço</Label>
                  <Input
                    id="addressStreet"
                    name="addressStreet"
                    type="text"
                    value={profileFields.addressStreet}
                    onChange={(event) =>
                      updateProfileField("addressStreet", event.target.value)
                    }
                    data-testid="perfil-dados-street-input"
                  />
                </div>

                <div className="flex flex-col gap-1.5">
                  <Label htmlFor="addressCity">Cidade</Label>
                  <Input
                    id="addressCity"
                    name="addressCity"
                    type="text"
                    value={profileFields.addressCity}
                    onChange={(event) =>
                      updateProfileField("addressCity", event.target.value)
                    }
                    data-testid="perfil-dados-city-input"
                  />
                </div>

                <div className="flex gap-4">
                  <div className="flex w-20 flex-col gap-1.5">
                    <Label htmlFor="addressState">Estado</Label>
                    <Input
                      id="addressState"
                      name="addressState"
                      type="text"
                      maxLength={2}
                      style={{ textTransform: "uppercase" }}
                      value={profileFields.addressState}
                      onChange={(event) =>
                        updateProfileField("addressState", event.target.value)
                      }
                      data-testid="perfil-dados-state-input"
                    />
                  </div>

                  <div className="flex flex-1 flex-col gap-1.5">
                    <Label htmlFor="addressZipCode">CEP</Label>
                    <Input
                      id="addressZipCode"
                      name="addressZipCode"
                      type="text"
                      value={profileFields.addressZipCode}
                      onChange={(event) =>
                        updateProfileField("addressZipCode", event.target.value)
                      }
                      data-testid="perfil-dados-zipcode-input"
                    />
                  </div>
                </div>

                {profileSubmit.kind === "success" && (
                  <p
                    role="status"
                    aria-live="polite"
                    data-testid="perfil-dados-status"
                    className="text-sm font-medium text-[var(--color-success)]"
                  >
                    Dados pessoais salvos com sucesso!
                  </p>
                )}

                {profileSubmit.kind === "validation-error" && (
                  <ul
                    role="alert"
                    data-testid="perfil-dados-error"
                    className="list-disc space-y-1 rounded-md bg-[var(--color-danger-bg)] px-4 py-3 pl-8 text-sm font-medium text-[var(--color-danger)]"
                  >
                    {profileSubmit.messages.map((message) => (
                      <li key={message}>{message}</li>
                    ))}
                  </ul>
                )}

                {profileSubmit.kind === "network-error" && (
                  <p
                    role="alert"
                    data-testid="perfil-dados-error"
                    className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
                  >
                    {NETWORK_ERROR_MESSAGE}
                  </p>
                )}

                <div className="flex gap-2">
                  <Button
                    type="submit"
                    disabled={profileIsLoading}
                    data-testid="perfil-dados-save"
                  >
                    {profileIsLoading ? "Salvando…" : "Salvar"}
                  </Button>
                  <Button
                    type="button"
                    variant="outline"
                    disabled={profileIsLoading}
                    onClick={handleProfileCancel}
                    data-testid="perfil-dados-cancel"
                  >
                    Cancelar
                  </Button>
                </div>
              </form>
            </>
          )}
        </section>

        <section className="flex w-full flex-col gap-4 rounded-lg border border-border bg-card p-6 text-card-foreground">
          <h2 className="font-display text-lg font-semibold uppercase tracking-tight">
            Preferências esportivas
          </h2>

          {preferencesFetch.kind === "loading" && (
            <p className="text-sm text-muted-foreground">Carregando…</p>
          )}

          {preferencesFetch.kind === "error" && (
            <p
              role="alert"
              data-testid="perfil-preferencias-error"
              className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
            >
              {LOAD_ERROR_MESSAGE}
            </p>
          )}

          {preferencesFetch.kind === "loaded" && preferencesFields && (
            <form
              onSubmit={handlePreferencesSubmit}
              data-testid="perfil-preferencias-form"
              className="flex flex-col gap-5"
            >
              <fieldset className="flex flex-col gap-2">
                <legend className="text-sm text-muted-foreground">
                  Categorias esportivas preferidas
                </legend>
                <div className="flex flex-wrap gap-4">
                  {SPORT_CATEGORIES.map((value) => (
                    <label
                      key={value}
                      htmlFor={`sport-${value}`}
                      className="flex items-center gap-2 text-sm font-medium"
                    >
                      <input
                        id={`sport-${value}`}
                        type="checkbox"
                        className="size-4 rounded border-input"
                        checked={preferencesFields.sportCategories.includes(
                          value,
                        )}
                        onChange={() =>
                          togglePreference("sportCategories", value)
                        }
                        data-testid={`preferencias-sport-${value.toLowerCase()}`}
                      />
                      {SPORT_CATEGORY_LABELS[value]}
                    </label>
                  ))}
                </div>
              </fieldset>

              <fieldset className="flex flex-col gap-2">
                <legend className="text-sm text-muted-foreground">
                  Níveis de competição preferidos
                </legend>
                <div className="flex flex-wrap gap-4">
                  {COMPETITION_LEVELS.map((value) => (
                    <label
                      key={value}
                      htmlFor={`level-${value}`}
                      className="flex items-center gap-2 text-sm font-medium"
                    >
                      <input
                        id={`level-${value}`}
                        type="checkbox"
                        className="size-4 rounded border-input"
                        checked={preferencesFields.competitionLevels.includes(
                          value,
                        )}
                        onChange={() =>
                          togglePreference("competitionLevels", value)
                        }
                        data-testid={`preferencias-level-${value.toLowerCase()}`}
                      />
                      {COMPETITION_LEVEL_LABELS[value]}
                    </label>
                  ))}
                </div>
              </fieldset>

              <fieldset className="flex flex-col gap-2">
                <legend className="text-sm text-muted-foreground">
                  Dias da semana disponíveis
                </legend>
                <div className="flex flex-wrap gap-4">
                  {WEEKDAYS.map((value) => (
                    <label
                      key={value}
                      htmlFor={`weekday-${value}`}
                      className="flex items-center gap-2 text-sm font-medium"
                    >
                      <input
                        id={`weekday-${value}`}
                        type="checkbox"
                        className="size-4 rounded border-input"
                        checked={preferencesFields.weekdays.includes(value)}
                        onChange={() => togglePreference("weekdays", value)}
                        data-testid={`preferencias-weekday-${value.toLowerCase()}`}
                      />
                      {WEEKDAY_LABELS[value]}
                    </label>
                  ))}
                </div>
              </fieldset>

              <fieldset className="flex flex-col gap-2">
                <legend className="text-sm text-muted-foreground">
                  Horários preferidos
                </legend>
                <div className="flex flex-wrap gap-4">
                  {TIMES_OF_DAY.map((value) => (
                    <label
                      key={value}
                      htmlFor={`time-${value}`}
                      className="flex items-center gap-2 text-sm font-medium"
                    >
                      <input
                        id={`time-${value}`}
                        type="checkbox"
                        className="size-4 rounded border-input"
                        checked={preferencesFields.timesOfDay.includes(value)}
                        onChange={() => togglePreference("timesOfDay", value)}
                        data-testid={`preferencias-time-${value.toLowerCase()}`}
                      />
                      {TIME_OF_DAY_LABELS[value]}
                    </label>
                  ))}
                </div>
              </fieldset>

              <div className="flex flex-wrap gap-4">
                <div className="flex w-32 flex-col gap-1.5">
                  <Label htmlFor="minAge">Idade mínima</Label>
                  <Input
                    id="minAge"
                    name="minAge"
                    type="number"
                    min={0}
                    max={120}
                    value={preferencesFields.minAge}
                    onChange={(event) =>
                      updatePreferencesNumberField("minAge", event.target.value)
                    }
                    data-testid="perfil-preferencias-min-age-input"
                  />
                </div>

                <div className="flex w-32 flex-col gap-1.5">
                  <Label htmlFor="maxAge">Idade máxima</Label>
                  <Input
                    id="maxAge"
                    name="maxAge"
                    type="number"
                    min={0}
                    max={120}
                    value={preferencesFields.maxAge}
                    onChange={(event) =>
                      updatePreferencesNumberField("maxAge", event.target.value)
                    }
                    data-testid="perfil-preferencias-max-age-input"
                  />
                </div>

                <div className="flex w-40 flex-col gap-1.5">
                  <Label htmlFor="maxDistance">Distância máxima (km)</Label>
                  <Input
                    id="maxDistance"
                    name="maxDistance"
                    type="number"
                    min={1}
                    max={500}
                    value={preferencesFields.maxDistance}
                    onChange={(event) =>
                      updatePreferencesNumberField(
                        "maxDistance",
                        event.target.value,
                      )
                    }
                    data-testid="perfil-preferencias-max-distance-input"
                  />
                </div>
              </div>

              {preferencesSubmit.kind === "success" && (
                <p
                  role="status"
                  aria-live="polite"
                  data-testid="perfil-preferencias-status"
                  className="text-sm font-medium text-[var(--color-success)]"
                >
                  Preferências salvas com sucesso!
                </p>
              )}

              {preferencesSubmit.kind === "validation-error" && (
                <ul
                  role="alert"
                  data-testid="perfil-preferencias-error"
                  className="list-disc space-y-1 rounded-md bg-[var(--color-danger-bg)] px-4 py-3 pl-8 text-sm font-medium text-[var(--color-danger)]"
                >
                  {preferencesSubmit.messages.map((message) => (
                    <li key={message}>{message}</li>
                  ))}
                </ul>
              )}

              {preferencesSubmit.kind === "network-error" && (
                <p
                  role="alert"
                  data-testid="perfil-preferencias-error"
                  className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
                >
                  {NETWORK_ERROR_MESSAGE}
                </p>
              )}

              <div className="flex gap-2">
                <Button
                  type="submit"
                  disabled={preferencesIsLoading}
                  data-testid="perfil-preferencias-save"
                >
                  {preferencesIsLoading ? "Salvando…" : "Salvar"}
                </Button>
                <Button
                  type="button"
                  variant="outline"
                  disabled={preferencesIsLoading}
                  onClick={handlePreferencesCancel}
                  data-testid="perfil-preferencias-cancel"
                >
                  Cancelar
                </Button>
              </div>
            </form>
          )}
        </section>

        {auth.user && <PlayerStatistics userId={auth.user.id} />}

        {auth.user && <Badges />}

        <ReceivedReviews />
      </div>
    </main>
  );
}
