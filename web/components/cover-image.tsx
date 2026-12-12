import Image from "next/image";
import type { ComponentProps } from "react";

/**
 * `next/image` para capas de partida. A capa própria vem de uma URL pública do
 * Supabase Storage (absoluta, já redimensionada e com cache longo no próprio
 * bucket) e a do Google, de uma URL temporária: nenhuma passa pelo otimizador do
 * Next (`unoptimized`), o que também evita cadastrar hosts em `remotePatterns`.
 * O fallback da marca (`/brand/...`) continua otimizado normalmente.
 */
export function CoverImage(props: ComponentProps<typeof Image>) {
  const remote =
    typeof props.src === "string" && /^https?:\/\//i.test(props.src);
  // eslint-disable-next-line jsx-a11y/alt-text -- `alt` vem das props de quem chama.
  return <Image {...props} unoptimized={remote || props.unoptimized} />;
}
