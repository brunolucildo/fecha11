/**
 * Configuração do mapa do navegador (spec 0016, ADR 0021): MapLibre GL com
 * tiles do OpenStreetMap, **sem chave**. O estilo vem de uma URL configurável,
 * então trocar de provedor de tiles não exige mudar código.
 *
 * `NEXT_PUBLIC_*` é embutida no bundle em tempo de build, então cada variável
 * é referenciada **literalmente** em `readMapConfig` (acesso dinâmico a
 * `process.env[...]` não seria substituído pelo Next).
 */

export type MapConfig = {
  /** Estilo claro do mapa (URL). `null` = não configurado → estado de erro (R8). */
  styleUrl: string | null;
  /** Estilo escuro (opcional). Ausente → usa o claro nos dois temas (P-5). */
  styleUrlDark: string | null;
  /** Mapa falso, só fora de produção (E2E/desenvolvimento). */
  useFake: boolean;
};

type MapEnv = {
  NODE_ENV?: string;
  NEXT_PUBLIC_MAP_STYLE_URL?: string;
  NEXT_PUBLIC_MAP_STYLE_URL_DARK?: string;
  NEXT_PUBLIC_MAPS_FAKE?: string;
};

function clean(value: string | undefined): string | null {
  const trimmed = value?.trim();
  return trimmed ? trimmed : null;
}

/** Pura e testável: recebe o "env" já lido. */
export function resolveMapConfig(env: MapEnv): MapConfig {
  return {
    styleUrl: clean(env.NEXT_PUBLIC_MAP_STYLE_URL),
    styleUrlDark: clean(env.NEXT_PUBLIC_MAP_STYLE_URL_DARK),
    // Ignorada em produção: o bundle de produção descarta o ramo do fake.
    useFake: env.NODE_ENV !== "production" && env.NEXT_PUBLIC_MAPS_FAKE === "1",
  };
}

export function readMapConfig(): MapConfig {
  return resolveMapConfig({
    NODE_ENV: process.env.NODE_ENV,
    NEXT_PUBLIC_MAP_STYLE_URL: process.env.NEXT_PUBLIC_MAP_STYLE_URL,
    NEXT_PUBLIC_MAP_STYLE_URL_DARK: process.env.NEXT_PUBLIC_MAP_STYLE_URL_DARK,
    NEXT_PUBLIC_MAPS_FAKE: process.env.NEXT_PUBLIC_MAPS_FAKE,
  });
}

/** Estilo a usar para o tema atual; `null` quando nada está configurado. */
export function pickStyleUrl(
  config: MapConfig,
  theme: string | undefined,
): string | null {
  if (theme === "dark" && config.styleUrlDark) {
    return config.styleUrlDark;
  }

  return config.styleUrl;
}
