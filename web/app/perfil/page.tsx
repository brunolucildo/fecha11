"use client";

import { formatPhone, phoneDigits } from "@/lib/phone-mask";
import { cepDigits, formatCep } from "@/lib/cep";
import { CEP_STATUS_MESSAGES, useCepAutofill } from "@/lib/use-cep-autofill";
import * as React from "react";
import { useEffect, useRef, useState, type FormEvent } from "react";
import { useRouter } from "next/navigation";
import Link from "next/link";
import { useAuth } from "@/lib/auth-context";
import { logoutAndGoHome } from "@/lib/logout-redirect";
import { apiFetch } from "@/lib/session";
import { fetchSubscription } from "@/lib/subscription";
import {
  ChevronRight,
  CalendarDays,
  Crown,
  KeyRound,
  LogOut,
  MessageCircle,
  PlusCircle,
  Search,
  Users,
  type LucideIcon,
} from "lucide-react";
import { Button } from "@/components/ui/button";
import { Badges } from "@/components/badges";
import { PlayerStatistics } from "@/components/player-statistics";
import { ReceivedReviews } from "@/components/received-reviews";
import {
  FormAlert,
  FormField,
  FormNotice,
  MessageList,
} from "@/components/auth-kit";
import { PageShell, SectionTitle } from "@/components/ui/page";
import { initialsOf } from "@/components/ui/slot-dot";
import { UserAvatar } from "@/components/ui/user-avatar";
import { ProfilePhotoSection } from "@/components/profile-photo-section";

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
    phone: formatPhone(data.phone ?? ""),
    addressStreet: data.addressStreet ?? "",
    addressCity: data.addressCity ?? "",
    addressState: data.addressState ?? "",
    addressZipCode: formatCep(data.addressZipCode ?? ""),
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

/** Atalho da conta: linha de toque grande com ícone, texto e chevron. */
function Shortcut({
  href,
  icon: Icon,
  testId,
  children,
}: {
  href: string;
  icon: LucideIcon;
  testId: string;
  children: React.ReactNode;
}) {
  return (
    <Link
      href={href}
      data-testid={testId}
      className="flex min-h-14 items-center gap-3 rounded-xl border border-border bg-card px-4 py-2 text-[15px] font-semibold outline-none transition-[background-color,border-color] duration-150 hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50"
    >
      <span
        aria-hidden="true"
        className="flex size-9 shrink-0 items-center justify-center rounded-full bg-muted text-primary"
      >
        <Icon className="size-[18px]" />
      </span>
      <span className="min-w-0 flex-1">{children}</span>
      <ChevronRight
        aria-hidden="true"
        className="size-5 shrink-0 text-muted-foreground"
      />
    </Link>
  );
}

/** Atalho "Assinatura de organizador": só aparece com a cobrança ligada (spec 0029). */
function SubscriptionShortcut() {
  const [enabled, setEnabled] = useState(false);

  useEffect(() => {
    let active = true;
    void (async () => {
      const result = await fetchSubscription();
      if (active && result.kind === "ok") {
        setEnabled(result.value.enabled);
      }
    })();
    return () => {
      active = false;
    };
  }, []);

  if (!enabled) {
    return null;
  }

  return (
    <Shortcut href="/assinatura" icon={Crown} testId="assinatura-link">
      Assinatura de organizador
    </Shortcut>
  );
}

/** Grupo de opções marcáveis, em pílulas de 44 px (a caixa nativa segue visível). */
function OptionGroup({
  legend,
  children,
}: {
  legend: string;
  children: React.ReactNode;
}) {
  return (
    <fieldset className="flex flex-col gap-3">
      <legend className="mb-3 text-sm font-semibold">{legend}</legend>
      <div className="flex flex-wrap gap-2">{children}</div>
    </fieldset>
  );
}

function OptionPill({
  id,
  label,
  checked,
  onChange,
  testId,
}: {
  id: string;
  label: string;
  checked: boolean;
  onChange: () => void;
  testId: string;
}) {
  return (
    <label
      htmlFor={id}
      className="flex h-11 cursor-pointer items-center gap-2 rounded-full border border-border bg-card px-4 text-sm font-medium transition-[background-color,border-color] duration-150 has-[:checked]:border-primary has-[:checked]:bg-primary/10 has-[:focus-visible]:ring-3 has-[:focus-visible]:ring-ring/50"
    >
      <input
        id={id}
        type="checkbox"
        className="size-4 accent-primary"
        checked={checked}
        onChange={onChange}
        data-testid={testId}
      />
      {label}
    </label>
  );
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

  const cep = useCepAutofill({
    values: profileFields ?? {},
    fields: {
      street: "addressStreet",
      city: "addressCity",
      state: "addressState",
    },
    onFill: (patch) =>
      setProfileFields((previous) =>
        previous ? { ...previous, ...patch } : previous,
      ),
  });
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
          phone: emptyToNull(phoneDigits(profileFields.phone)),
          addressStreet: emptyToNull(profileFields.addressStreet),
          addressCity: emptyToNull(profileFields.addressCity),
          addressState:
            emptyToNull(profileFields.addressState)?.toUpperCase() ?? null,
          addressZipCode: emptyToNull(cepDigits(profileFields.addressZipCode)),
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
      <PageShell width="wide" className="max-w-4xl">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </PageShell>
    );
  }

  const profileIsLoading = profileSubmit.kind === "loading";
  const preferencesIsLoading = preferencesSubmit.kind === "loading";
  const profileDirty =
    profileFetch.kind === "loaded" &&
    profileFields !== null &&
    JSON.stringify(profileFields) !==
      JSON.stringify(toProfileFormFields(profileFetch.data));
  const preferencesDirty =
    preferencesFetch.kind === "loaded" &&
    preferencesFields !== null &&
    JSON.stringify(preferencesFields) !==
      JSON.stringify(toPreferencesFormFields(preferencesFetch.data));

  const loadedProfile =
    profileFetch.kind === "loaded" ? profileFetch.data : null;
  const headerName =
    loadedProfile?.fullName ?? auth.user?.email?.split("@")[0] ?? "";

  return (
    <PageShell width="wide" className="max-w-4xl gap-8">
      <header
        data-testid="perfil-card"
        className="flex items-center gap-4 md:gap-5"
      >
        <UserAvatar
          photoUrl={loadedProfile?.photoUrl}
          name={headerName}
          className="size-20 md:size-24"
          data-testid="perfil-header-avatar"
          fallback={
            <span
              aria-hidden="true"
              className="score flex size-20 shrink-0 items-center justify-center rounded-full bg-primary text-[32px] text-primary-foreground md:size-24 md:text-[38px]"
            >
              {initialsOf(headerName)}
            </span>
          }
        />

        <div className="flex min-w-0 flex-col gap-1">
          <h1 className="headline truncate text-[32px] md:text-5xl">
            {loadedProfile?.fullName ?? "Perfil"}
          </h1>
          {loadedProfile && (
            <p className="text-[15px] text-muted-foreground">
              Nome de exibição:{" "}
              <span
                data-testid="perfil-display-name"
                className="font-semibold text-foreground"
              >
                {loadedProfile.displayName}
              </span>
            </p>
          )}
          <p
            data-testid="perfil-email"
            className="truncate text-[15px] text-muted-foreground"
          >
            {auth.user?.email}
          </p>
        </div>
      </header>

      <nav aria-label="Atalhos da conta">
        <ul className="grid gap-3 sm:grid-cols-2">
          <li>
            <Shortcut
              href="/minhas-partidas"
              icon={CalendarDays}
              testId="minhas-partidas-link"
            >
              Minhas partidas
            </Shortcut>
          </li>
          <li>
            <Shortcut
              href="/partidas/criar"
              icon={PlusCircle}
              testId="criar-partida-link"
            >
              Criar partida
            </Shortcut>
          </li>
          <li>
            <Shortcut href="/grupos" icon={Users} testId="grupos-link">
              Meus grupos
            </Shortcut>
          </li>
          <li>
            <Shortcut
              href="/mensagens"
              icon={MessageCircle}
              testId="mensagens-link"
            >
              Mensagens
            </Shortcut>
          </li>
          <li>
            <Shortcut href="/explorar" icon={Search} testId="explorar-link">
              Explorar partidas
            </Shortcut>
          </li>
          <li className="empty:hidden">
            <SubscriptionShortcut />
          </li>
          <li>
            <Shortcut
              href="/perfil/senha"
              icon={KeyRound}
              testId="trocar-senha-link"
            >
              Trocar senha
            </Shortcut>
          </li>
        </ul>
      </nav>

      <div className="grid gap-10 md:grid-cols-2 md:items-start md:gap-8">
        <div className="flex min-w-0 flex-col gap-10">
          {loadedProfile && (
            <ProfilePhotoSection
              name={headerName}
              photoUrl={loadedProfile.photoUrl}
              onChange={(photoUrl) =>
                setProfileFetch((previous) =>
                  previous.kind === "loaded"
                    ? { kind: "loaded", data: { ...previous.data, photoUrl } }
                    : previous,
                )
              }
            />
          )}
          <section className="flex flex-col gap-5">
            <SectionTitle>Dados pessoais</SectionTitle>

            {profileFetch.kind === "loading" && (
              <p className="text-sm text-muted-foreground">Carregando…</p>
            )}

            {profileFetch.kind === "error" && (
              <FormAlert data-testid="perfil-dados-error">
                {LOAD_ERROR_MESSAGE}
              </FormAlert>
            )}

            {profileFetch.kind === "loaded" && profileFields && (
              <form
                onSubmit={handleProfileSubmit}
                data-testid="perfil-dados-form"
                className="flex flex-col gap-5"
              >
                <FormField
                  id="birthDate"
                  label="Data de nascimento"
                  name="birthDate"
                  type="date"
                  value={profileFields.birthDate}
                  onChange={(event) =>
                    updateProfileField("birthDate", event.target.value)
                  }
                  data-testid="perfil-dados-birthdate-input"
                />

                <FormField
                  id="phone"
                  label="Telefone"
                  name="phone"
                  type="tel"
                  inputMode="tel"
                  autoComplete="tel-national"
                  placeholder="(11) 99999-8888"
                  maxLength={15}
                  value={profileFields.phone}
                  onChange={(event) =>
                    updateProfileField("phone", formatPhone(event.target.value))
                  }
                  data-testid="perfil-dados-phone-input"
                />

                <FormField
                  id="addressStreet"
                  label="Endereço"
                  name="addressStreet"
                  type="text"
                  value={profileFields.addressStreet}
                  onChange={(event) =>
                    updateProfileField("addressStreet", event.target.value)
                  }
                  data-testid="perfil-dados-street-input"
                />

                <FormField
                  id="addressCity"
                  label="Cidade"
                  name="addressCity"
                  type="text"
                  value={profileFields.addressCity}
                  onChange={(event) =>
                    updateProfileField("addressCity", event.target.value)
                  }
                  data-testid="perfil-dados-city-input"
                />

                <div className="flex gap-4">
                  <FormField
                    id="addressState"
                    label="Estado"
                    name="addressState"
                    type="text"
                    maxLength={2}
                    style={{ textTransform: "uppercase" }}
                    value={profileFields.addressState}
                    onChange={(event) =>
                      updateProfileField("addressState", event.target.value)
                    }
                    data-testid="perfil-dados-state-input"
                    className="w-24"
                  />

                  <FormField
                    id="addressZipCode"
                    label="CEP"
                    name="addressZipCode"
                    type="text"
                    value={profileFields.addressZipCode}
                    inputMode="numeric"
                    autoComplete="postal-code"
                    placeholder="00000-000"
                    maxLength={9}
                    onChange={(event) =>
                      updateProfileField(
                        "addressZipCode",
                        cep.onZipChange(event.target.value),
                      )
                    }
                    data-testid="perfil-dados-zipcode-input"
                    className="flex-1"
                  />
                </div>

                <p
                  role="status"
                  data-testid="perfil-dados-cep-status"
                  className="-mt-2 min-h-5 text-sm text-muted-foreground empty:hidden"
                >
                  {CEP_STATUS_MESSAGES[cep.status]}
                </p>

                {profileSubmit.kind === "success" && (
                  <FormNotice data-testid="perfil-dados-status">
                    Dados pessoais salvos com sucesso!
                  </FormNotice>
                )}

                {profileSubmit.kind === "validation-error" && (
                  <FormAlert data-testid="perfil-dados-error">
                    <MessageList messages={profileSubmit.messages} />
                  </FormAlert>
                )}

                {profileSubmit.kind === "network-error" && (
                  <FormAlert data-testid="perfil-dados-error">
                    {NETWORK_ERROR_MESSAGE}
                  </FormAlert>
                )}

                <div className="flex gap-3">
                  <Button
                    type="submit"
                    disabled={profileIsLoading || !profileDirty}
                    data-testid="perfil-dados-save"
                    className="flex-1"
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
            )}
          </section>

          <section className="flex flex-col gap-5">
            <SectionTitle>Preferências esportivas</SectionTitle>

            {preferencesFetch.kind === "loading" && (
              <p className="text-sm text-muted-foreground">Carregando…</p>
            )}

            {preferencesFetch.kind === "error" && (
              <FormAlert data-testid="perfil-preferencias-error">
                {LOAD_ERROR_MESSAGE}
              </FormAlert>
            )}

            {preferencesFetch.kind === "loaded" && preferencesFields && (
              <form
                onSubmit={handlePreferencesSubmit}
                data-testid="perfil-preferencias-form"
                className="flex flex-col gap-6"
              >
                <OptionGroup legend="Categorias esportivas preferidas">
                  {SPORT_CATEGORIES.map((value) => (
                    <OptionPill
                      key={value}
                      id={`sport-${value}`}
                      label={SPORT_CATEGORY_LABELS[value]}
                      checked={preferencesFields.sportCategories.includes(
                        value,
                      )}
                      onChange={() =>
                        togglePreference("sportCategories", value)
                      }
                      testId={`preferencias-sport-${value.toLowerCase()}`}
                    />
                  ))}
                </OptionGroup>

                <OptionGroup legend="Níveis de competição preferidos">
                  {COMPETITION_LEVELS.map((value) => (
                    <OptionPill
                      key={value}
                      id={`level-${value}`}
                      label={COMPETITION_LEVEL_LABELS[value]}
                      checked={preferencesFields.competitionLevels.includes(
                        value,
                      )}
                      onChange={() =>
                        togglePreference("competitionLevels", value)
                      }
                      testId={`preferencias-level-${value.toLowerCase()}`}
                    />
                  ))}
                </OptionGroup>

                <OptionGroup legend="Dias da semana disponíveis">
                  {WEEKDAYS.map((value) => (
                    <OptionPill
                      key={value}
                      id={`weekday-${value}`}
                      label={WEEKDAY_LABELS[value]}
                      checked={preferencesFields.weekdays.includes(value)}
                      onChange={() => togglePreference("weekdays", value)}
                      testId={`preferencias-weekday-${value.toLowerCase()}`}
                    />
                  ))}
                </OptionGroup>

                <OptionGroup legend="Horários preferidos">
                  {TIMES_OF_DAY.map((value) => (
                    <OptionPill
                      key={value}
                      id={`time-${value}`}
                      label={TIME_OF_DAY_LABELS[value]}
                      checked={preferencesFields.timesOfDay.includes(value)}
                      onChange={() => togglePreference("timesOfDay", value)}
                      testId={`preferencias-time-${value.toLowerCase()}`}
                    />
                  ))}
                </OptionGroup>

                <div className="grid grid-cols-2 gap-4">
                  <FormField
                    id="minAge"
                    label="Idade mínima"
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

                  <FormField
                    id="maxAge"
                    label="Idade máxima"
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

                  <FormField
                    id="maxDistance"
                    label="Distância máxima (km)"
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
                    className="col-span-2"
                  />
                </div>

                {preferencesSubmit.kind === "success" && (
                  <FormNotice data-testid="perfil-preferencias-status">
                    Preferências salvas com sucesso!
                  </FormNotice>
                )}

                {preferencesSubmit.kind === "validation-error" && (
                  <FormAlert data-testid="perfil-preferencias-error">
                    <MessageList messages={preferencesSubmit.messages} />
                  </FormAlert>
                )}

                {preferencesSubmit.kind === "network-error" && (
                  <FormAlert data-testid="perfil-preferencias-error">
                    {NETWORK_ERROR_MESSAGE}
                  </FormAlert>
                )}

                <div className="flex gap-3">
                  <Button
                    type="submit"
                    disabled={preferencesIsLoading || !preferencesDirty}
                    data-testid="perfil-preferencias-save"
                    className="flex-1"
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
        </div>

        <div className="flex min-w-0 flex-col gap-10">
          {auth.user && <PlayerStatistics userId={auth.user.id} />}

          {auth.user && <Badges />}

          <ReceivedReviews />
        </div>
      </div>

      <div className="flex flex-col gap-4 border-t border-border pt-6">
        <Button
          type="button"
          variant="destructive"
          size="lg"
          onClick={handleLogout}
          disabled={loggingOut}
          data-testid="logout-button"
          className="w-full md:w-auto md:self-start"
        >
          <LogOut aria-hidden="true" />
          Sair
        </Button>

        <details className="text-xs text-muted-foreground">
          <summary className="inline-flex min-h-11 cursor-pointer items-center">
            Detalhes da conta
          </summary>
          <p className="break-all">
            ID da conta:{" "}
            <span data-testid="perfil-id" className="font-mono">
              {auth.user?.id}
            </span>
          </p>
        </details>
      </div>
    </PageShell>
  );
}
