"use client";

import { useRef, useState } from "react";
import { CoverImage } from "@/components/cover-image";
import { Button } from "@/components/ui/button";
import {
  removeCover,
  uploadCover,
  validateCoverFile,
  type CoverResult,
  type CoverState,
} from "@/lib/match-cover";

type Busy = "upload" | "remove" | null;

/**
 * Escolha da capa da partida (spec 0015): enviar foto própria (JPEG/PNG/WebP,
 * até 5 MB) ou remover e voltar ao fallback da marca. É independente do
 * formulário da partida: uma falha aqui nunca perde dados já salvos nem
 * desfaz a criação.
 */
export function CoverImagePicker({
  matchId,
  cover,
  onChange,
  testIdPrefix,
  previewTestId,
}: {
  matchId: string;
  cover: CoverState;
  onChange: (cover: CoverState) => void;
  testIdPrefix: string;
  previewTestId?: string;
}) {
  const [busy, setBusy] = useState<Busy>(null);
  const [error, setError] = useState<string | null>(null);
  const retryRef = useRef<(() => Promise<void>) | null>(null);
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  async function run<T>(
    kind: Exclude<Busy, null>,
    action: () => Promise<CoverResult<T>>,
    onSuccess: (value: T) => void,
    retry: () => Promise<void>,
  ) {
    setBusy(kind);
    setError(null);
    retryRef.current = retry;
    const result = await action();
    setBusy(null);
    if (result.ok) {
      retryRef.current = null;
      onSuccess(result.value);
    } else {
      setError(result.message);
    }
  }

  async function upload(file: File) {
    const invalid = validateCoverFile(file);
    if (invalid) {
      retryRef.current = null;
      setError(invalid);
      return;
    }
    await run(
      "upload",
      () => uploadCover(matchId, file),
      (value) => onChange(value),
      () => upload(file),
    );
  }

  async function remove() {
    await run(
      "remove",
      () => removeCover(matchId),
      () =>
        onChange({
          coverImageUrl: FALLBACK_COVER,
          coverImageSource: "None",
        }),
      remove,
    );
  }

  const disabled = busy !== null;
  const hasCover = cover.coverImageSource !== "None";

  return (
    <section
      aria-labelledby={`${testIdPrefix}-title`}
      data-testid={`${testIdPrefix}-picker`}
      className="flex w-full flex-col gap-4 text-left"
    >
      <h2 id={`${testIdPrefix}-title`} className="headline text-2xl">
        Capa da partida
      </h2>

      <CoverImage
        src={cover.coverImageUrl}
        alt=""
        width={640}
        height={240}
        data-testid={previewTestId ?? `${testIdPrefix}-preview`}
        className="h-40 w-full rounded-xl object-cover"
      />

      <div className="flex flex-wrap gap-2">
        <input
          ref={fileInputRef}
          type="file"
          accept="image/jpeg,image/png,image/webp"
          className="sr-only"
          tabIndex={-1}
          aria-label="Arquivo da capa"
          data-testid={`${testIdPrefix}-file-input`}
          disabled={disabled}
          onChange={(event) => {
            const file = event.target.files?.[0];
            event.target.value = "";
            if (file) {
              void upload(file);
            }
          }}
        />
        <Button
          type="button"
          variant="outline"
          disabled={disabled}
          data-testid={`${testIdPrefix}-upload-button`}
          onClick={() => fileInputRef.current?.click()}
        >
          {busy === "upload" ? "Enviando…" : "Enviar foto"}
        </Button>
        {hasCover && (
          <Button
            type="button"
            variant="ghost"
            disabled={disabled}
            data-testid={`${testIdPrefix}-remove-button`}
            onClick={() => void remove()}
          >
            {busy === "remove" ? "Removendo…" : "Remover capa"}
          </Button>
        )}
      </div>

      <p className="text-sm text-muted-foreground">
        JPEG, PNG ou WebP, até 5 MB. A foto é regravada pelo Fecha11 (sem dados
        de localização).
      </p>

      {error && (
        <div
          role="alert"
          data-testid={`${testIdPrefix}-error`}
          className="flex flex-col items-start gap-2 rounded-xl bg-danger-bg px-4 py-3 text-sm font-medium text-danger"
        >
          <p>{error}</p>
          {retryRef.current && (
            <Button
              type="button"
              variant="outline"
              size="sm"
              data-testid={`${testIdPrefix}-retry`}
              onClick={() => void retryRef.current?.()}
            >
              Tentar novamente
            </Button>
          )}
        </div>
      )}
    </section>
  );
}

const FALLBACK_COVER = "/brand/match-cover-fallback.svg";
