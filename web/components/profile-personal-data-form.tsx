"use client";

import { useState, type FormEvent } from "react";
import { formatPhone, phoneDigits } from "@/lib/phone-mask";
import { cepDigits, formatCep } from "@/lib/cep";
import { CEP_STATUS_MESSAGES, useCepAutofill } from "@/lib/use-cep-autofill";
import { apiFetch } from "@/lib/session";
import {
  extractValidationMessages,
  GENERIC_VALIDATION_MESSAGE,
  LOAD_ERROR_MESSAGE,
  NETWORK_ERROR_MESSAGE,
  type FormSubmitState,
  type ProfileData,
} from "@/lib/me-profile";
import { useMeProfile } from "@/lib/use-me-profile";
import { Button } from "@/components/ui/button";
import {
  FormAlert,
  FormField,
  FormNotice,
  MessageList,
} from "@/components/auth-kit";

/**
 * Formulário "Dados pessoais" (`GET`/`PUT /api/v1/me/profile`), movido de
 * `/perfil` para `/perfil/dados` (spec 0037). Dados pessoais (telefone,
 * endereço, data de nascimento) são PII (`.docs/SECURITY.md`) — nunca passam
 * por `console.log`/`console.error` em nenhum caminho de erro.
 */

type ProfileFormFields = {
  birthDate: string;
  phone: string;
  addressStreet: string;
  addressCity: string;
  addressState: string;
  addressZipCode: string;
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

function emptyToNull(value: string): string | null {
  const trimmed = value.trim();
  return trimmed === "" ? null : trimmed;
}

export function PersonalDataForm() {
  const { state, setProfile } = useMeProfile();

  if (state.kind === "loading") {
    return <p className="text-sm text-muted-foreground">Carregando…</p>;
  }

  if (state.kind === "error") {
    return (
      <FormAlert data-testid="perfil-dados-error">
        {LOAD_ERROR_MESSAGE}
      </FormAlert>
    );
  }

  return <PersonalDataFormBody data={state.data} setProfile={setProfile} />;
}

function PersonalDataFormBody({
  data,
  setProfile,
}: {
  data: ProfileData;
  setProfile: (profile: ProfileData) => void;
}) {
  const [profileFields, setProfileFields] = useState<ProfileFormFields>(() =>
    toProfileFormFields(data),
  );
  const [profileSubmit, setProfileSubmit] = useState<FormSubmitState>({
    kind: "idle",
  });

  const cep = useCepAutofill({
    values: profileFields,
    fields: {
      street: "addressStreet",
      city: "addressCity",
      state: "addressState",
    },
    onFill: (patch) =>
      setProfileFields((previous) => ({ ...previous, ...patch })),
  });

  function updateProfileField<K extends keyof ProfileFormFields>(
    key: K,
    value: string,
  ) {
    setProfileFields((previous) => ({ ...previous, [key]: value }));
  }

  function handleProfileCancel() {
    setProfileFields(toProfileFormFields(data));
    setProfileSubmit({ kind: "idle" });
  }

  async function handleProfileSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();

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
        const saved = (await response.json()) as ProfileData;
        setProfile(saved);
        setProfileFields(toProfileFormFields(saved));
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

  const profileIsLoading = profileSubmit.kind === "loading";
  const profileDirty =
    JSON.stringify(profileFields) !== JSON.stringify(toProfileFormFields(data));

  return (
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
  );
}
