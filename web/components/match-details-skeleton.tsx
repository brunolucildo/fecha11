/**
 * Esqueleto da tela de detalhes, na geometria da tela carregada (capa de 210 px,
 * folha arredondada sobreposta, resumo em 3 colunas, escalação). Estático: sem
 * animação, o movimento fica para respostas a ação do usuário.
 */
export function MatchDetailsSkeleton({ testId }: { testId?: string }) {
  return (
    <main
      data-testid={testId}
      className="flex flex-1 flex-col bg-background pb-32 text-foreground md:pb-28"
    >
      <span role="status" className="sr-only">
        Carregando…
      </span>
      <div aria-hidden="true" className="mx-auto w-full max-w-2xl">
        <div className="pitch h-[210px] md:mt-6 md:h-72 md:rounded-t-3xl" />
      </div>
      <div
        aria-hidden="true"
        className="relative mx-auto -mt-6 flex w-full max-w-2xl flex-1 flex-col gap-5 rounded-t-[26px] bg-background px-5 pt-5"
      >
        <div className="flex flex-col gap-2.5">
          <div className="h-4 w-44 rounded-full bg-muted" />
          <div className="h-9 w-4/5 rounded-lg bg-muted" />
          <div className="h-4 w-60 rounded-full bg-muted" />
        </div>
        <div className="h-[76px] rounded-xl border border-border bg-card" />
        <div className="flex flex-col gap-3">
          <div className="h-6 w-32 rounded-lg bg-muted" />
          <div className="flex flex-wrap gap-1.5">
            {Array.from({ length: 8 }, (_, index) => (
              <span key={index} className="size-8 rounded-full bg-muted" />
            ))}
          </div>
        </div>
        <div className="h-20 rounded-xl border border-border bg-card" />
      </div>
      <div
        aria-hidden="true"
        className="fixed inset-x-0 bottom-(--app-bottom-nav-h) z-30 border-t border-border bg-background shadow-bar md:bottom-0"
      >
        <div className="mx-auto flex w-full max-w-2xl items-center gap-3 px-5 pt-3 pb-3">
          <div className="flex flex-col gap-1.5">
            <span className="h-6 w-16 rounded-md bg-muted" />
            <span className="h-3 w-14 rounded-full bg-muted" />
          </div>
          <span className="h-14 flex-1 rounded-full bg-muted" />
        </div>
      </div>
    </main>
  );
}
