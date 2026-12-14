"use client";

import Image from "next/image";
import { useState, type ReactNode } from "react";
import { SlotDot, initialsOf } from "@/components/ui/slot-dot";
import { cn } from "@/lib/utils";

/**
 * Avatar do usuário (spec 0034, R10): foto em círculo quando há `photoUrl`;
 * senão (ou se a imagem falhar ao carregar) as iniciais de `name`, ou o
 * `fallback` informado. A foto é dado pessoal: `referrerPolicy="no-referrer"`,
 * sem otimizador do Next (a URL é pública do storage) e `alt=""` (decorativa)
 * a menos que `alt` seja informado.
 */
export function UserAvatar({
  photoUrl,
  name,
  alt = "",
  emphasis,
  fallback,
  className,
  "data-testid": testId,
}: {
  photoUrl: string | null | undefined;
  name?: string;
  alt?: string;
  emphasis?: boolean;
  fallback?: ReactNode;
  className?: string;
  "data-testid"?: string;
}) {
  const [failedUrl, setFailedUrl] = useState<string | null>(null);
  const showPhoto = !!photoUrl && failedUrl !== photoUrl;

  if (showPhoto) {
    return (
      <Image
        src={photoUrl}
        alt={alt}
        width={96}
        height={96}
        unoptimized
        referrerPolicy="no-referrer"
        onError={() => setFailedUrl(photoUrl)}
        data-testid={testId}
        className={cn(
          "inline-block size-11 shrink-0 rounded-full bg-muted object-cover",
          emphasis && "ring-2 ring-primary",
          className,
        )}
      />
    );
  }

  if (fallback !== undefined) {
    return <>{fallback}</>;
  }

  return (
    <SlotDot
      kind="filled"
      label={initialsOf(name ?? "")}
      emphasis={emphasis}
      className={className}
    />
  );
}
