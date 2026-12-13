"use client";

import { useEffect, useState } from "react";
import { CoverImage } from "@/components/cover-image";
import { PlaceAttributionLine } from "@/components/cover-image-picker";
import { fetchPlaceImage, type PlaceImage } from "@/lib/match-cover";

/**
 * Capa da tela de detalhes. Para `coverImageSource === "GooglePlace"` a foto é
 * buscada em `GET .../place-image` depois de a tela carregar (a URL do Google é
 * temporária e a atribuição do autor é obrigatória); enquanto carrega, ou se
 * falhar de qualquer jeito, fica o fallback da marca, sem erro visível.
 */
export function MatchDetailsCover({
  matchId,
  coverImageUrl,
  coverImageSource,
}: {
  matchId: string;
  coverImageUrl: string;
  coverImageSource: string | undefined;
}) {
  const [place, setPlace] = useState<PlaceImage | null>(null);
  const [placeFailed, setPlaceFailed] = useState(false);

  useEffect(() => {
    if (coverImageSource !== "GooglePlace") {
      return;
    }
    const controller = new AbortController();
    void fetchPlaceImage(matchId, controller.signal).then((image) => {
      if (!controller.signal.aborted) {
        setPlace(image);
      }
    });
    return () => controller.abort();
  }, [matchId, coverImageSource]);

  const showPlace =
    coverImageSource === "GooglePlace" && place !== null && !placeFailed;

  return (
    <>
      <CoverImage
        src={showPlace ? place.photoUri : coverImageUrl}
        alt=""
        width={640}
        height={256}
        priority
        referrerPolicy="no-referrer"
        onError={() => {
          if (showPlace) {
            setPlaceFailed(true);
          }
        }}
        data-testid="match-details-cover"
        className="h-full w-full object-cover"
      />
      {showPlace && (
        <PlaceAttributionLine
          attributions={place.attributions}
          testId="match-details-cover-attribution"
          className="absolute bottom-2 left-2 max-w-[80%] rounded bg-black/60 px-2 py-1 text-xs text-white"
        />
      )}
    </>
  );
}
