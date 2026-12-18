"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useAuth } from "@/lib/auth-context";
import { apiFetch } from "@/lib/session";
import type { EditableMatchDetails } from "@/lib/match-series-edit";
import { EditOccurrenceForm } from "@/components/edit-occurrence-form";
import { EditSeriesForm } from "@/components/edit-series-form";
import { Button } from "@/components/ui/button";
import { PageShell, PageTitle, Surface } from "@/components/ui/page";
import { CoverImagePicker } from "@/components/cover-image-picker";
import type { CoverImageSource } from "@/lib/match-cover";

/**
 * Corpo da tela de edição (spec 0014, Fatias 3c/3d). Só o organizador:
 * anônimo vai para `/login?redirect=…` (sem chamar a API); quem não organiza
 * vê uma mensagem com link para o detalhe. Carrega `GET /api/v1/matches/{id}
 * ?occurrenceId=` (o organizador recebe todos os campos, inclusive rua/CEP) e
 * oferece duas abas ARIA: "Esta data" (`PATCH …/occurrences/{occId}`) e "Toda
 * a série" (`PATCH …/series`, com `dryRun`). Partida de uma data só usa os
 * rótulos "Data e capacidade"/"Dados da partida". A aba ativa vai na URL
 * (`?aba=serie`) sem recarregar a página.
 */

type Tab = "occurrence" | "series";

type ViewState =
  | { kind: "loading" }
  | { kind: "loaded"; match: EditableMatchDetails }
  | { kind: "not-found" }
  | { kind: "cancelled" }
  | { kind: "error" };

function buildEditPath(
  matchId: string,
  occurrenceId: string | null,
  tab: Tab,
): string {
  const params = new URLSearchParams();
  if (occurrenceId !== null) {
    params.set("occurrenceId", occurrenceId);
  }
  if (tab === "series") {
    params.set("aba", "serie");
  }
  const query = params.toString();
  return `/matches/${encodeURIComponent(matchId)}/editar${query ? `?${query}` : ""}`;
}

function buildDetailsPath(matchId: string, occurrenceId: string | null) {
  return occurrenceId === null
    ? `/matches/${encodeURIComponent(matchId)}`
    : `/matches/${encodeURIComponent(matchId)}?occurrenceId=${encodeURIComponent(occurrenceId)}`;
}

function CenteredMessage({
  testId,
  title,
  children,
}: {
  testId: string;
  title: string;
  children?: React.ReactNode;
}) {
  return (
    <PageShell>
      <div
        data-testid={testId}
        className="flex flex-col items-start gap-4 rounded-xl border border-border bg-card p-6"
      >
        <h1 className="headline text-4xl">{title}</h1>
        {children}
      </div>
    </PageShell>
  );
}

const linkClassName =
  "inline-flex min-h-11 items-center text-[15px] font-semibold text-primary underline-offset-4 hover:underline";

export function EditMatchView({
  matchId,
  occurrenceId,
  initialTab,
}: {
  matchId: string;
  occurrenceId: string | null;
  initialTab: Tab;
}) {
  const router = useRouter();
  const auth = useAuth();
  const [state, setState] = useState<ViewState>({ kind: "loading" });
  const [tab, setTab] = useState<Tab>(initialTab);
  const [coverOverride, setCoverOverride] = useState<{
    coverImageUrl: string;
    coverImageSource: CoverImageSource;
  } | null>(null);
  const requestIdRef = useRef(0);
  const tabRefs = useRef<Record<Tab, HTMLButtonElement | null>>({
    occurrence: null,
    series: null,
  });

  const editPath = buildEditPath(matchId, occurrenceId, tab);

  const load = useCallback(
    (signal?: AbortSignal) => {
      const requestId = ++requestIdRef.current;
      queueMicrotask(() => {
        if (requestId === requestIdRef.current) {
          setState({ kind: "loading" });
        }
      });

      const query =
        occurrenceId === null
          ? ""
          : `?occurrenceId=${encodeURIComponent(occurrenceId)}`;

      apiFetch(`/api/v1/matches/${encodeURIComponent(matchId)}${query}`, {
        signal,
      })
        .then(async (response) => {
          if (requestId !== requestIdRef.current) {
            return;
          }
          if (response.status === 404) {
            setState({ kind: "not-found" });
            return;
          }
          if (response.status === 410) {
            setState({ kind: "cancelled" });
            return;
          }
          if (!response.ok) {
            setState({ kind: "error" });
            return;
          }
          const match = (await response.json()) as EditableMatchDetails;
          if (requestId === requestIdRef.current) {
            setState({ kind: "loaded", match });
          }
        })
        .catch((error: unknown) => {
          if (error instanceof DOMException && error.name === "AbortError") {
            return;
          }
          if (requestId === requestIdRef.current) {
            setState({ kind: "error" });
          }
        });
    },
    [matchId, occurrenceId],
  );

  useEffect(() => {
    if (auth.status !== "authenticated") {
      return;
    }
    const controller = new AbortController();
    load(controller.signal);
    return () => controller.abort();
  }, [auth.status, load]);

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace(`/login?redirect=${encodeURIComponent(editPath)}`);
    }
  }, [auth.status, editPath, router]);

  const redirectToLogin = useCallback(() => {
    router.replace(`/login?redirect=${encodeURIComponent(editPath)}`);
  }, [router, editPath]);

  function selectTab(next: Tab, focus = false) {
    setTab(next);
    window.history.replaceState(
      null,
      "",
      buildEditPath(matchId, occurrenceId, next),
    );
    if (focus) {
      tabRefs.current[next]?.focus();
    }
  }

  if (auth.status !== "authenticated" || state.kind === "loading") {
    return (
      <PageShell className="items-center justify-center">
        <p
          data-testid="editar-partida-loading"
          className="text-sm text-muted-foreground"
        >
          Carregando…
        </p>
      </PageShell>
    );
  }

  if (state.kind === "not-found") {
    return (
      <CenteredMessage
        testId="editar-partida-not-found"
        title="Partida não encontrada"
      >
        <Link href="/explorar" className={linkClassName}>
          Explorar partidas
        </Link>
      </CenteredMessage>
    );
  }

  if (state.kind === "cancelled") {
    return (
      <CenteredMessage
        testId="editar-partida-cancelled"
        title="Esta partida foi cancelada"
      >
        <p className="text-sm text-muted-foreground">
          Partida cancelada não pode ser editada.
        </p>
        <Link href="/explorar" className={linkClassName}>
          Explorar partidas
        </Link>
      </CenteredMessage>
    );
  }

  if (state.kind === "error") {
    return (
      <PageShell>
        <div
          role="alert"
          data-testid="editar-partida-load-error"
          className="flex flex-col items-start gap-3 rounded-xl bg-danger-bg px-5 py-4 text-sm font-medium text-danger"
        >
          <p>Não foi possível carregar a partida agora. Tente novamente.</p>
          <Button
            type="button"
            variant="outline"
            onClick={() => load()}
            data-testid="editar-partida-retry"
          >
            Tentar novamente
          </Button>
        </div>
      </PageShell>
    );
  }

  const { match } = state;
  const detailsHref = buildDetailsPath(
    matchId,
    occurrenceId ?? match.occurrenceId,
  );

  if (!match.isOrganizer) {
    return (
      <CenteredMessage
        testId="editar-partida-not-organizer"
        title="Só quem organiza edita"
      >
        <p className="text-sm text-muted-foreground">
          Você não é o organizador desta partida.
        </p>
        <Link href={detailsHref} className={linkClassName}>
          Voltar para a partida
        </Link>
      </CenteredMessage>
    );
  }

  const isSingle = match.occurrenceCount <= 1;
  const tabs: { id: Tab; label: string }[] = [
    { id: "occurrence", label: isSingle ? "Data e capacidade" : "Esta data" },
    { id: "series", label: isSingle ? "Dados da partida" : "Toda a série" },
  ];
  const address = match.address;

  return (
    <PageShell>
      <PageTitle title="Editar partida" />

      <div className="flex w-full flex-col gap-5">
        <p data-testid="editar-partida-name" className="headline text-3xl">
          {match.name}
        </p>

        {match.coverImageUrl !== undefined && (
          <Surface>
            <CoverImagePicker
              matchId={matchId}
              cover={
                coverOverride ?? {
                  coverImageUrl: match.coverImageUrl,
                  coverImageSource: (match.coverImageSource ??
                    "None") as CoverImageSource,
                }
              }
              onChange={setCoverOverride}
              placeImageUsed={match.placeImageUsed ?? false}
              testIdPrefix="editar-partida-capa"
            />
          </Surface>
        )}

        <div
          role="tablist"
          aria-label="O que você quer editar"
          className="flex w-full gap-1 rounded-full bg-muted p-1 md:w-fit"
        >
          {tabs.map((item, index) => {
            const selected = tab === item.id;
            return (
              <button
                key={item.id}
                ref={(element) => {
                  tabRefs.current[item.id] = element;
                }}
                type="button"
                role="tab"
                id={`editar-partida-tab-${item.id}`}
                aria-selected={selected}
                aria-controls={`editar-partida-panel-${item.id}`}
                tabIndex={selected ? 0 : -1}
                onClick={() => selectTab(item.id)}
                onKeyDown={(event) => {
                  if (event.key === "ArrowRight" || event.key === "ArrowLeft") {
                    event.preventDefault();
                    selectTab(tabs[(index + 1) % tabs.length].id, true);
                  } else if (event.key === "Home") {
                    event.preventDefault();
                    selectTab(tabs[0].id, true);
                  } else if (event.key === "End") {
                    event.preventDefault();
                    selectTab(tabs[tabs.length - 1].id, true);
                  }
                }}
                data-testid={`editar-partida-tab-${item.id}`}
                className={`inline-flex h-11 flex-1 items-center justify-center rounded-full px-5 text-[15px] font-semibold transition-[background-color,color,box-shadow] duration-150 outline-none focus-visible:ring-3 focus-visible:ring-ring/50 md:flex-none ${
                  selected
                    ? "bg-card text-foreground shadow-card"
                    : "text-muted-foreground hover:text-foreground"
                }`}
              >
                {item.label}
              </button>
            );
          })}
        </div>

        <div
          role="tabpanel"
          id={`editar-partida-panel-${tab}`}
          aria-labelledby={`editar-partida-tab-${tab}`}
          tabIndex={0}
          className="outline-none"
        >
          {tab === "occurrence" ? (
            <EditOccurrenceForm
              match={match}
              detailsHref={detailsHref}
              isSingle={isSingle}
              onUnauthorized={redirectToLogin}
            />
          ) : address !== null ? (
            <EditSeriesForm
              match={match}
              address={address}
              detailsHref={detailsHref}
              isSingle={isSingle}
              onUnauthorized={redirectToLogin}
            />
          ) : (
            <p
              role="alert"
              data-testid="editar-partida-load-error"
              className="text-sm font-medium text-danger"
            >
              Não foi possível carregar o endereço da partida. Recarregue a
              página.
            </p>
          )}
        </div>
      </div>
    </PageShell>
  );
}
