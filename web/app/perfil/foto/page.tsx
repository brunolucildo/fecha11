"use client";

import { FormAlert } from "@/components/auth-kit";
import { ProfilePhotoSection } from "@/components/profile-photo-section";
import { ProfileSubpage } from "@/components/profile-subpage";
import { useAuth } from "@/lib/auth-context";
import { LOAD_ERROR_MESSAGE } from "@/lib/me-profile";
import { useMeProfile } from "@/lib/use-me-profile";

const TITLE_ID = "perfil-subpage-title";

function PhotoContent() {
  const auth = useAuth();
  const { state, setProfile } = useMeProfile();

  if (state.kind === "loading") {
    return <p className="text-sm text-muted-foreground">Carregando…</p>;
  }

  if (state.kind === "error") {
    return (
      <FormAlert data-testid="perfil-foto-load-error">
        {LOAD_ERROR_MESSAGE}
      </FormAlert>
    );
  }

  const name = state.data.fullName ?? auth.user?.email?.split("@")[0] ?? "";

  return (
    <ProfilePhotoSection
      hideTitle
      labelledBy={TITLE_ID}
      name={name}
      photoUrl={state.data.photoUrl}
      onChange={(photoUrl) =>
        setProfile((previous) => ({ ...previous, photoUrl }))
      }
    />
  );
}

/** "Foto de perfil" (spec 0037): subtela de `/perfil` com envio/remoção da foto. */
export default function PerfilFotoPage() {
  return (
    <ProfileSubpage
      title="Foto de perfil"
      route="/perfil/foto"
      titleId={TITLE_ID}
    >
      <PhotoContent />
    </ProfileSubpage>
  );
}
