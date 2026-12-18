/** Esqueleto da página pública da pelada (`/p/[code]`), estático e sem animação. */
export function PublicMatchSkeleton() {
  return (
    <main
      aria-busy="true"
      className="flex flex-1 flex-col bg-background pb-10 text-foreground"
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
        <div className="h-14 rounded-full bg-muted" />
      </div>
    </main>
  );
}
