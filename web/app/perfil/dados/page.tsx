"use client";

import { PersonalDataForm } from "@/components/profile-personal-data-form";
import { ProfileSubpage } from "@/components/profile-subpage";

/** "Dados pessoais" (spec 0037): subtela de `/perfil` com o formulário de dados. */
export default function PerfilDadosPage() {
  return (
    <ProfileSubpage title="Dados pessoais" route="/perfil/dados">
      <PersonalDataForm />
    </ProfileSubpage>
  );
}
