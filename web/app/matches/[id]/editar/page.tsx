import { Suspense } from "react";
import type { Metadata } from "next";
import { EditMatchView } from "./edit-match-view";

/**
 * Rota `/matches/[id]/editar` (spec 0014, Fatias 3c/3d). Servidor: só lê
 * `?occurrenceId=` e `?aba=serie` e entrega o shell; o corpo é cliente e exige
 * sessão de organizador (mesmo padrão de `/matches/[id]`, `await params` dentro
 * de `Suspense` por causa de Cache Components).
 */

export const metadata: Metadata = {
  title: "Editar partida | Fecha11",
  robots: { index: false },
};

function readParam(value: string | string[] | undefined): string | null {
  return typeof value === "string" && value !== "" ? value : null;
}

async function EditMatchLoader({
  params,
  searchParams,
}: {
  params: PageProps<"/matches/[id]/editar">["params"];
  searchParams: PageProps<"/matches/[id]/editar">["searchParams"];
}) {
  const { id } = await params;
  const query = await searchParams;
  const occurrenceId = readParam(query.occurrenceId);

  return (
    <EditMatchView
      key={occurrenceId ?? "default"}
      matchId={id}
      occurrenceId={occurrenceId}
      initialTab={readParam(query.aba) === "serie" ? "series" : "occurrence"}
    />
  );
}

export default function EditMatchPage({
  params,
  searchParams,
}: PageProps<"/matches/[id]/editar">) {
  return (
    <Suspense
      fallback={
        <main className="flex flex-1 flex-col items-center justify-center bg-background px-6 py-16 text-foreground">
          <p className="text-sm text-muted-foreground">Carregando…</p>
        </main>
      }
    >
      <EditMatchLoader params={params} searchParams={searchParams} />
    </Suspense>
  );
}
