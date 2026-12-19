"use client";

import { useEffect, useRef, useState, type ChangeEvent } from "react";
import { Button } from "@/components/ui/button";
import { FormAlert, FormNotice } from "@/components/auth-kit";
import { SectionTitle } from "@/components/ui/page";
import { UserAvatar } from "@/components/ui/user-avatar";
import { initialsOf } from "@/components/ui/slot-dot";
import {
  ACCEPTED_PHOTO_TYPES,
  removeProfilePhoto,
  uploadProfilePhoto,
  validatePhotoFile,
} from "@/lib/profile-photo";

type Busy = "upload" | "remove" | null;

/**
 * Seção "Foto de perfil" de `/perfil` (spec 0034, R9). Envia ao escolher o
 * arquivo; o avatar atual fica até o sucesso. O aviso de exposição fica sempre
 * visível, inclusive antes do primeiro envio. A foto é dado pessoal: nenhuma
 * mensagem ou log inclui URL, chave ou nome do arquivo.
 */
export function ProfilePhotoSection({
  name,
  photoUrl,
  onChange,
  hideTitle = false,
  labelledBy,
}: {
  name: string;
  photoUrl: string | null;
  onChange: (photoUrl: string | null) => void;
} & (
  | {
      /** Omite o `<h2>` visível (a tela já tem um `<h1>` com o mesmo nome). */
      hideTitle: true;
      /** Id do elemento que nomeia a região quando `hideTitle` está ligado. */
      labelledBy: string;
    }
  | { hideTitle?: false; labelledBy?: never }
)) {
  const [busy, setBusy] = useState<Busy>(null);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const inputRef = useRef<HTMLInputElement | null>(null);
  const triggerRef = useRef<HTMLButtonElement | null>(null);
  const wasBusy = useRef(false);

  // Os botões ficam desabilitados durante a operação (sem duplo envio) e o de
  // remover some depois de remover: ao terminar, o foco volta ao botão de
  // adicionar/trocar, que sempre existe.
  useEffect(() => {
    if (busy !== null) {
      wasBusy.current = true;
    } else if (wasBusy.current) {
      wasBusy.current = false;
      triggerRef.current?.focus();
    }
  }, [busy]);

  async function handleFile(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0];
    event.target.value = "";
    if (!file) {
      return;
    }
    setNotice(null);
    const invalid = validatePhotoFile(file);
    if (invalid) {
      setError(invalid);
      return;
    }
    setError(null);
    setBusy("upload");
    const result = await uploadProfilePhoto(file);
    setBusy(null);
    if (result.ok) {
      onChange(result.value.photoUrl);
      setNotice("Foto atualizada.");
    } else {
      setError(result.message);
    }
  }

  async function handleRemove() {
    setNotice(null);
    setError(null);
    setBusy("remove");
    const result = await removeProfilePhoto();
    setBusy(null);
    if (result.ok) {
      onChange(null);
      setNotice("Foto removida.");
    } else {
      setError(result.message);
    }
  }

  const disabled = busy !== null;
  const hasPhoto = photoUrl !== null;

  return (
    <section
      aria-labelledby={hideTitle ? labelledBy : "perfil-foto-title"}
      data-testid="perfil-foto-section"
      className="flex flex-col gap-5"
    >
      {!hideTitle && (
        <SectionTitle id="perfil-foto-title">Foto de perfil</SectionTitle>
      )}

      <div className="flex items-center gap-4">
        <UserAvatar
          photoUrl={photoUrl}
          name={name}
          alt="Sua foto de perfil"
          data-testid="perfil-foto-avatar"
          className="size-24"
          fallback={
            <span
              data-testid="perfil-foto-avatar"
              aria-hidden="true"
              className="score flex size-24 shrink-0 items-center justify-center rounded-full bg-primary text-[38px] text-primary-foreground"
            >
              {initialsOf(name)}
            </span>
          }
        />
        <div className="flex flex-wrap gap-3">
          <input
            ref={inputRef}
            type="file"
            accept={ACCEPTED_PHOTO_TYPES.join(",")}
            hidden
            aria-label="Escolher foto de perfil"
            data-testid="perfil-foto-input"
            onChange={handleFile}
          />
          <Button
            ref={triggerRef}
            type="button"
            variant="outline"
            disabled={disabled}
            data-testid="perfil-foto-trocar"
            className="min-h-11"
            onClick={() => inputRef.current?.click()}
          >
            {busy === "upload"
              ? "Enviando…"
              : hasPhoto
                ? "Trocar foto"
                : "Adicionar foto"}
          </Button>
          {hasPhoto && (
            <Button
              type="button"
              variant="ghost"
              disabled={disabled}
              data-testid="perfil-foto-remover"
              className="min-h-11"
              onClick={handleRemove}
            >
              {busy === "remove" ? "Removendo…" : "Remover foto"}
            </Button>
          )}
        </div>
      </div>

      <p
        data-testid="perfil-foto-aviso"
        className="text-sm text-muted-foreground"
      >
        Sua foto aparece para quem vê a escalação das partidas e para
        organizadores. Você pode removê-la quando quiser.
      </p>

      {notice && (
        <FormNotice role="status" data-testid="perfil-foto-status">
          {notice}
        </FormNotice>
      )}
      {error && <FormAlert data-testid="perfil-foto-error">{error}</FormAlert>}
    </section>
  );
}
