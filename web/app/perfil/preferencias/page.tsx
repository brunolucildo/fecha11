"use client";

import { PreferencesForm } from "@/components/profile-preferences-form";
import { ProfileSubpage } from "@/components/profile-subpage";

/** "Preferências esportivas" (spec 0037): subtela de `/perfil` com o formulário de preferências. */
export default function PerfilPreferenciasPage() {
  return (
    <ProfileSubpage
      title="Preferências esportivas"
      route="/perfil/preferencias"
    >
      <PreferencesForm />
    </ProfileSubpage>
  );
}
