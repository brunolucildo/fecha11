import { Suspense } from "react";
import { MyMatchesView } from "./my-matches-view";

export const metadata = {
  title: "Minhas partidas | Fecha11",
};

export default function MinhasPartidasPage() {
  return (
    <Suspense
      fallback={
        <main className="flex flex-1 flex-col items-center justify-center bg-background px-6 py-16 text-foreground">
          <p className="text-sm text-muted-foreground">Carregando…</p>
        </main>
      }
    >
      <MyMatchesView />
    </Suspense>
  );
}
