import { Suspense } from "react";
import { ConversationView } from "./conversation-view";

export const metadata = {
  title: "Conversa | Fecha11",
};

/** `useParams()` do componente cliente precisa de `Suspense` (Cache Components). */
export default function ConversaPage() {
  return (
    <Suspense
      fallback={
        <main className="flex flex-1 flex-col items-center justify-center bg-background px-6 py-16 text-foreground">
          <p className="text-sm text-muted-foreground">Carregando…</p>
        </main>
      }
    >
      <ConversationView />
    </Suspense>
  );
}
