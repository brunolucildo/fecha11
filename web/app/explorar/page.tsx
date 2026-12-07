"use client";

import { useCallback, useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { useAuth } from "@/lib/auth-context";
import { apiFetch } from "@/lib/session";
import { MatchCard, type MatchListItem } from "@/components/match-card";
import { Button } from "@/components/ui/button";

/**
 * Tela "Explorar partidas" (spec 0007, `.plans/0007-match-listing-plan.md`,
 * R1–R5). Protegida — mesmo padrão de `/perfil`/`/partidas/criar` (ADR 0009,
 * item 6): se, depois de resolvida a renovação silenciosa, o estado virar
 * `"anonymous"`, redireciona para `/login?redirect=/explorar` a partir do
 * cliente.
 *
 * Consome `GET /api/v1/matches?page=N` via `apiFetch` (caminho relativo,
 * encaminhado pelo rewrite já existente em `next.config.ts`). Os itens já
 * vêm filtrados e ordenados pelo back (`startsAt` crescente) — o front só
 * exibe na ordem recebida, nunca reordena.
 *
 * "Carregar mais" acrescenta a próxima página aos itens já carregados
 * (nunca substitui a lista). Falha na primeira página é um erro de tela
 * cheia; falha ao carregar uma página seguinte preserva os itens já
 * exibidos e mostra um erro só abaixo do último item (os dois nunca se
 * confundem porque `page` só avança quando a busca anterior tiver sucesso —
 * uma nova tentativa de "carregar mais" sempre repete a mesma página que
 * falhou).
 */

type ListMatchesResponse = {
  items: MatchListItem[];
  page: number;
  pageSize: number;
  totalCount: number;
  hasNextPage: boolean;
};

type LoadMoreState = { kind: "idle" } | { kind: "loading" } | { kind: "error" };

type PageState =
  | { kind: "loading" }
  | { kind: "error" }
  | {
      kind: "loaded";
      items: MatchListItem[];
      page: number;
      hasNextPage: boolean;
      loadMore: LoadMoreState;
    };

const LOAD_ERROR_MESSAGE =
  "Não foi possível carregar as partidas agora. Tente novamente.";
const EMPTY_MESSAGE = "Nenhuma partida futura no momento.";

export default function ExplorarPage() {
  const router = useRouter();
  const auth = useAuth();

  const [state, setState] = useState<PageState>({ kind: "loading" });

  // Busca a primeira página sem assumir nenhum estado síncrono anterior —
  // só define o resultado quando a promise resolver (nunca `setState`
  // síncrono dentro do corpo do efeito abaixo, que chama esta função
  // diretamente). Quem precisar mostrar "carregando" de novo antes de
  // chamar esta função (ex. o botão "Tentar de novo") define o estado por
  // conta própria, fora de um efeito.
  const loadFirstPage = useCallback(() => {
    apiFetch("/api/v1/matches?page=1")
      .then(async (response) => {
        if (!response.ok) {
          setState({ kind: "error" });
          return;
        }

        const data = (await response.json()) as ListMatchesResponse;
        setState({
          kind: "loaded",
          items: data.items,
          page: data.page,
          hasNextPage: data.hasNextPage,
          loadMore: { kind: "idle" },
        });
      })
      .catch(() => {
        setState({ kind: "error" });
      });
  }, []);

  useEffect(() => {
    if (auth.status === "authenticated") {
      loadFirstPage();
    }
  }, [auth.status, loadFirstPage]);

  function handleRetryFirstPage() {
    setState({ kind: "loading" });
    loadFirstPage();
  }

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace("/login?redirect=/explorar");
    }
  }, [auth.status, router]);

  function handleLoadMore() {
    if (state.kind !== "loaded") {
      return;
    }

    const nextPage = state.page + 1;
    const loadedState = state;

    setState({ ...loadedState, loadMore: { kind: "loading" } });

    apiFetch(`/api/v1/matches?page=${nextPage}`)
      .then(async (response) => {
        if (!response.ok) {
          setState({ ...loadedState, loadMore: { kind: "error" } });
          return;
        }

        const data = (await response.json()) as ListMatchesResponse;
        setState({
          kind: "loaded",
          items: [...loadedState.items, ...data.items],
          page: data.page,
          hasNextPage: data.hasNextPage,
          loadMore: { kind: "idle" },
        });
      })
      .catch(() => {
        setState({ ...loadedState, loadMore: { kind: "error" } });
      });
  }

  if (auth.status !== "authenticated") {
    return (
      <main className="flex flex-1 flex-col items-center justify-center gap-6 bg-background px-6 py-16 text-foreground">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </main>
    );
  }

  return (
    <main className="flex flex-1 flex-col items-center gap-6 bg-background px-6 py-16 text-foreground">
      <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
        Explorar partidas
      </h1>

      <div className="flex w-full max-w-2xl flex-col gap-6">
        {state.kind === "loading" && (
          <p
            data-testid="explorar-loading"
            className="text-sm text-muted-foreground"
          >
            Carregando…
          </p>
        )}

        {state.kind === "error" && (
          <div
            role="alert"
            data-testid="explorar-error"
            className="flex flex-col items-start gap-3 rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
          >
            <p>{LOAD_ERROR_MESSAGE}</p>
            <Button
              type="button"
              variant="outline"
              onClick={handleRetryFirstPage}
              data-testid="explorar-retry"
            >
              Tentar de novo
            </Button>
          </div>
        )}

        {state.kind === "loaded" && state.items.length === 0 && (
          <p
            data-testid="explorar-empty"
            className="text-sm text-muted-foreground"
          >
            {EMPTY_MESSAGE}
          </p>
        )}

        {state.kind === "loaded" && state.items.length > 0 && (
          <>
            <div data-testid="explorar-list" className="flex flex-col gap-4">
              {state.items.map((item) => (
                <MatchCard key={item.occurrenceId} item={item} />
              ))}
            </div>

            {state.loadMore.kind === "error" && (
              <p
                role="alert"
                data-testid="carregar-mais-error"
                className="rounded-md bg-[var(--color-danger-bg)] px-4 py-3 text-sm font-medium text-[var(--color-danger)]"
              >
                {LOAD_ERROR_MESSAGE}
              </p>
            )}

            {state.loadMore.kind === "error" && (
              <Button
                type="button"
                variant="outline"
                onClick={handleLoadMore}
                data-testid="carregar-mais-retry"
              >
                Tentar de novo
              </Button>
            )}

            {state.hasNextPage && state.loadMore.kind !== "error" && (
              <Button
                type="button"
                variant="outline"
                disabled={state.loadMore.kind === "loading"}
                onClick={handleLoadMore}
                data-testid="carregar-mais-button"
              >
                {state.loadMore.kind === "loading"
                  ? "Carregando…"
                  : "Carregar mais"}
              </Button>
            )}
          </>
        )}
      </div>
    </main>
  );
}
