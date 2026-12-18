"use client";

import { useRef, useState } from "react";
import { CoverImage } from "@/components/cover-image";
import { Button } from "@/components/ui/button";
import {
  lookupPlaceImage,
  removeCover,
  selectPlaceImage,
  uploadCover,
  validateCoverFile,
  type CoverResult,
  type CoverState,
  type PlaceSuggestion,
} from "@/lib/match-cover";

type Busy = "upload" | "lookup" | "select" | "remove" | null;

/**
 * Escolha da capa da partida (spec 0015): enviar foto própria (JPEG/PNG/WebP,
 * até 5 MB), usar a foto do local (Google Places, com atribuição e confirmação
 * explícita) ou remover e voltar ao fallback da marca. É independente do
 * formulário da partida: uma falha aqui nunca perde dados já salvos nem
 * desfaz a criação. A foto do Google só aparece de verdade nos detalhes; aqui
 * o preview dela é a sugestão antes de confirmar.
 */
export function CoverImagePicker({
  matchId,
  cover,
  onChange,
  testIdPrefix,
  previewTestId,
  placeImageUsed = false,
}: {
  matchId: string;
  cover: CoverState;
  /** A foto do Google já foi usada nesta partida: o botão não volta (uma vez por partida). */
  placeImageUsed?: boolean;
  onChange: (cover: CoverState) => void;
  testIdPrefix: string;
  previewTestId?: string;
}) {
  const [busy, setBusy] = useState<Busy>(null);
  const [error, setError] = useState<string | null>(null);
  const [suggestion, setSuggestion] = useState<PlaceSuggestion | null>(null);
  const [placeUsed, setPlaceUsed] = useState(placeImageUsed);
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
      if (result.code === "place-image-already-used") {
        setPlaceUsed(true);
        setSuggestion(null);
      }
    }
  }

  async function upload(file: File) {
    const invalid = validateCoverFile(file);
    if (invalid) {
      retryRef.current = null;
      setError(invalid);
      return;
    }
    setSuggestion(null);
    await run(
      "upload",
      () => uploadCover(matchId, file),
      (value) => onChange(value),
      () => upload(file),
    );
  }

  async function lookup() {
    await run(
      "lookup",
      () => lookupPlaceImage(matchId),
      (value) => setSuggestion(value),
      lookup,
    );
  }

  async function confirmSuggestion() {
    if (!suggestion) {
      return;
    }
    const token = suggestion.selectionToken;
    await run(
      "select",
      () => selectPlaceImage(matchId, token),
      (value) => {
        setSuggestion(null);
        setPlaceUsed(true);
        onChange(value);
      },
      confirmSuggestion,
    );
  }

  async function remove() {
    setSuggestion(null);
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

      {cover.coverImageSource === "GooglePlace" && (
        <p
          data-testid={`${testIdPrefix}-google-note`}
          className="text-xs text-muted-foreground"
        >
          Usando a foto do local (Google). Ela aparece na tela de detalhes da
          partida.
        </p>
      )}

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
        {!placeUsed && (
          <Button
            type="button"
            variant="outline"
            disabled={disabled}
            data-testid={`${testIdPrefix}-place-button`}
            onClick={() => void lookup()}
          >
            {busy === "lookup" ? "Buscando…" : "Usar imagem do local"}
          </Button>
        )}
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

      {placeUsed && (
        <p
          data-testid={`${testIdPrefix}-place-used-note`}
          className="text-sm text-muted-foreground"
        >
          A foto do local já foi usada nesta partida e não pode ser usada de
          novo. Envie uma imagem própria ou use a capa padrão.
        </p>
      )}

      <p className="text-sm text-muted-foreground">
        JPEG, PNG ou WebP, até 5 MB. A foto é regravada pelo Fecha11 (sem dados
        de localização).
      </p>

      {suggestion && (
        <div
          data-testid={`${testIdPrefix}-suggestion`}
          className="flex flex-col gap-2 rounded-xl border border-border p-3"
        >
          <SuggestionPhoto
            key={suggestion.selectionToken}
            src={suggestion.photoUri}
            testId={`${testIdPrefix}-suggestion-photo`}
          />
          <PlaceAttributionLine
            attributions={suggestion.attributions}
            testId={`${testIdPrefix}-suggestion-attribution`}
          />
          <div className="flex flex-wrap gap-2">
            <Button
              type="button"
              disabled={disabled}
              data-testid={`${testIdPrefix}-suggestion-confirm`}
              onClick={() => void confirmSuggestion()}
            >
              {busy === "select" ? "Salvando…" : "Usar esta imagem"}
            </Button>
            <Button
              type="button"
              variant="ghost"
              disabled={disabled}
              data-testid={`${testIdPrefix}-suggestion-cancel`}
              onClick={() => setSuggestion(null)}
            >
              Cancelar
            </Button>
          </div>
        </div>
      )}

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

/** Rótulo "Foto: Fulano" (link quando o Google deu um), exigido pelos termos da Places API. */
export function PlaceAttributionLine({
  attributions,
  testId,
  className,
}: {
  attributions: { displayName: string; uri: string | null }[];
  testId: string;
  className?: string;
}) {
  if (attributions.length === 0) {
    return null;
  }
  return (
    <p
      data-testid={testId}
      className={className ?? "text-xs text-muted-foreground"}
    >
      Foto:{" "}
      {attributions.map((attribution, index) => (
        <span key={`${attribution.displayName}-${index}`}>
          {index > 0 && ", "}
          {attribution.uri ? (
            <a
              href={attribution.uri}
              target="_blank"
              rel="noopener noreferrer"
              className="underline underline-offset-2"
            >
              {attribution.displayName}
            </a>
          ) : (
            attribution.displayName
          )}
        </span>
      ))}{" "}
      · Google
    </p>
  );
}

const FALLBACK_COVER = "/brand/match-cover-fallback.svg";

/**
 * Prévia da foto sugerida. A URL do Google é temporária e pode falhar no
 * navegador (bloqueio de referer, expiração); a gravação é feita pelo servidor,
 * então a prévia quebrada não impede de usar a foto. Mostra o aviso no lugar da
 * imagem quebrada.
 */
function SuggestionPhoto({ src, testId }: { src: string; testId: string }) {
  const [failed, setFailed] = useState(false);

  if (failed) {
    return (
      <div
        role="status"
        data-testid={`${testId}-fallback`}
        className="pitch flex h-40 w-full items-center justify-center rounded-xl p-4 text-center text-sm font-medium text-white"
      >
        A prévia não carregou, mas você ainda pode usar a foto do local.
      </div>
    );
  }

  return (
    <CoverImage
      src={src}
      alt="Foto sugerida do local da partida"
      width={640}
      height={240}
      referrerPolicy="no-referrer"
      onError={() => setFailed(true)}
      data-testid={testId}
      className="h-40 w-full rounded-xl object-cover"
    />
  );
}
