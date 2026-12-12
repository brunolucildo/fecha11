// Copia o worker do MapLibre para `public/` (spec 0016, ADR 0021).
//
// O MapLibre deriva a URL do worker de `import.meta.url` do próprio bundle; com o
// Next/Turbopack essa URL aponta para um chunk que não contém o worker
// ("Worker failed to load") e os tiles nunca são processados. O worker é um
// arquivo único e autossuficiente, então basta servi-lo como estático e
// apontar `setWorkerUrl` para ele (ver `components/maplibre-map-view.tsx`).
// O arquivo copiado é ignorado pelo git; rodado em `predev` e `prebuild`.
import { copyFileSync, mkdirSync } from "node:fs";
import { createRequire } from "node:module";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const require = createRequire(import.meta.url);
const root = dirname(dirname(fileURLToPath(import.meta.url)));
const source = join(
  dirname(require.resolve("maplibre-gl/package.json")),
  "dist",
  "maplibre-gl-worker.mjs",
);
mkdirSync(join(root, "public"), { recursive: true });
copyFileSync(source, join(root, "public", "maplibre-gl-worker.mjs"));
