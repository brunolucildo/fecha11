"use client";

import { useEffect, useRef, useState, type KeyboardEvent } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { PageShell, PageTitle } from "@/components/ui/page";
import { useAuth } from "@/lib/auth-context";
import { cn } from "@/lib/utils";
import {
  MySection,
  OrganizedCard,
  ReservationCard,
  type MyOrganizedItem,
  type MyReservationItem,
} from "./my-matches-section";

/**
 * Tela "Minhas partidas" (spec 0012, `.plans/0012-my-matches-plan.md`,
 * Fatia 3). Duas abas (`role="tablist"`): "Participações" (padrão) e
 * "Organizadas" (`?aba=organizadas`, carregada só quando ativada). Visitante
 * anônimo vai para `/login?redirect=/minhas-partidas` e nenhuma API é chamada.
 */

type TabId = "participacoes" | "organizadas";

const TABS: { id: TabId; label: string }[] = [
  { id: "participacoes", label: "Participações" },
  { id: "organizadas", label: "Organizadas" },
];

function loginRedirectFor(tab: "participacoes" | "organizadas") {
  const target =
    tab === "organizadas"
      ? "/minhas-partidas?aba=organizadas"
      : "/minhas-partidas";
  return `/login?redirect=${encodeURIComponent(target)}`;
}

const reservationId = (item: MyReservationItem) => item.reservationId;
const occurrenceId = (item: MyOrganizedItem) => item.occurrenceId;

export function MyMatchesView() {
  const router = useRouter();
  const auth = useAuth();
  const searchParams = useSearchParams();
  const tab: TabId =
    searchParams.get("aba") === "organizadas" ? "organizadas" : "participacoes";
  // Códigos novos gerados em "Gerar novo link" (R18), por partida: valem para
  // todos os cartões da mesma série, nas duas seções.
  const [shareCodes, setShareCodes] = useState<Record<string, string>>({});
  const [organizedMounted, setOrganizedMounted] = useState(
    tab === "organizadas",
  );
  const tabRefs = useRef<Record<TabId, HTMLButtonElement | null>>({
    participacoes: null,
    organizadas: null,
  });

  if (tab === "organizadas" && !organizedMounted) {
    setOrganizedMounted(true);
  }

  useEffect(() => {
    if (auth.status === "anonymous") {
      router.replace(loginRedirectFor(tab));
    }
  }, [auth.status, router, tab]);

  function handleShareCodeRegenerated(matchId: string, shareCode: string) {
    setShareCodes((current) => ({ ...current, [matchId]: shareCode }));
  }

  function goToLogin() {
    router.replace(loginRedirectFor(tab));
  }

  function selectTab(next: TabId) {
    router.replace(
      next === "organizadas"
        ? "/minhas-partidas?aba=organizadas"
        : "/minhas-partidas",
      { scroll: false },
    );
    tabRefs.current[next]?.focus();
  }

  function handleTabKeyDown(event: KeyboardEvent<HTMLButtonElement>) {
    const index = TABS.findIndex((item) => item.id === tab);
    let nextIndex: number | null = null;
    if (event.key === "ArrowRight") {
      nextIndex = (index + 1) % TABS.length;
    } else if (event.key === "ArrowLeft") {
      nextIndex = (index - 1 + TABS.length) % TABS.length;
    } else if (event.key === "Home") {
      nextIndex = 0;
    } else if (event.key === "End") {
      nextIndex = TABS.length - 1;
    }
    if (nextIndex !== null) {
      event.preventDefault();
      selectTab(TABS[nextIndex].id);
    }
  }

  if (auth.status !== "authenticated") {
    return (
      <PageShell width="wide" className="items-center justify-center">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </PageShell>
    );
  }

  return (
    <PageShell width="wide">
      <PageTitle title="Minhas partidas" />

      <div className="flex w-full flex-col gap-8">
        <div
          role="tablist"
          aria-label="Minhas partidas"
          className="flex w-full gap-1 rounded-full bg-muted p-1 md:w-fit"
        >
          {TABS.map((item) => {
            const selected = item.id === tab;
            return (
              <button
                key={item.id}
                ref={(node) => {
                  tabRefs.current[item.id] = node;
                }}
                type="button"
                role="tab"
                id={`minhas-partidas-tab-${item.id}`}
                aria-selected={selected}
                aria-controls={`minhas-partidas-panel-${item.id}`}
                tabIndex={selected ? 0 : -1}
                data-testid={`minhas-partidas-tab-${item.id}`}
                onClick={() => selectTab(item.id)}
                onKeyDown={handleTabKeyDown}
                className={cn(
                  "inline-flex h-11 flex-1 items-center justify-center rounded-full px-6 text-[15px] font-semibold transition-[background-color,color,box-shadow] duration-150 outline-none focus-visible:ring-3 focus-visible:ring-ring/50 md:flex-none",
                  selected
                    ? "bg-card text-foreground shadow-card"
                    : "text-muted-foreground hover:text-foreground",
                )}
              >
                {item.label}
              </button>
            );
          })}
        </div>

        <div
          role="tabpanel"
          id="minhas-partidas-panel-participacoes"
          aria-labelledby="minhas-partidas-tab-participacoes"
          hidden={tab !== "participacoes"}
          data-testid="minhas-partidas-panel-participacoes"
          className="flex flex-col gap-10"
        >
          <MySection<MyReservationItem>
            title="Confirmadas"
            testId="my-section-confirmed"
            path="/api/v1/me/reservations?section=Confirmed"
            idOf={reservationId}
            renderItem={(item) => (
              <ReservationCard item={item} showReason={false} />
            )}
            emptyMessage="Nenhuma vaga confirmada por enquanto. Bora achar um jogo?"
            emptyAction={{ href: "/explorar", label: "Explorar partidas" }}
            onUnauthorized={goToLogin}
          />
          <MySection<MyReservationItem>
            title="Pendentes"
            testId="my-section-pending"
            path="/api/v1/me/reservations?section=Pending"
            idOf={reservationId}
            renderItem={(item) => (
              <ReservationCard item={item} showReason={false} />
            )}
            emptyMessage="Nenhum pedido esperando resposta do organizador."
            onUnauthorized={goToLogin}
          />
          <MySection<MyReservationItem>
            title="Histórico"
            testId="my-section-history"
            path="/api/v1/me/reservations?section=History"
            idOf={reservationId}
            renderItem={(item) => (
              <ReservationCard item={item} showReason={false} />
            )}
            emptyMessage="Os jogos que você já disputou vão aparecer aqui."
            onUnauthorized={goToLogin}
          />
          <MySection<MyReservationItem>
            title="Canceladas"
            testId="my-section-cancelled"
            path="/api/v1/me/reservations?section=Cancelled"
            idOf={reservationId}
            renderItem={(item) => <ReservationCard item={item} showReason />}
            emptyMessage="Nada cancelado por aqui."
            onUnauthorized={goToLogin}
          />
        </div>

        {organizedMounted && (
          <div
            role="tabpanel"
            id="minhas-partidas-panel-organizadas"
            aria-labelledby="minhas-partidas-tab-organizadas"
            hidden={tab !== "organizadas"}
            data-testid="minhas-partidas-panel-organizadas"
            className="flex flex-col gap-10"
          >
            <MySection<MyOrganizedItem>
              title="Ativas"
              testId="my-section-active"
              path="/api/v1/me/matches?section=Active"
              idOf={occurrenceId}
              renderItem={(item) => (
                <OrganizedCard
                  item={item}
                  allowPendingLink
                  shareCode={shareCodes[item.matchId]}
                  onShareCodeRegenerated={handleShareCodeRegenerated}
                />
              )}
              emptyMessage="Você não tem partidas ativas. Crie uma e chame a galera."
              emptyAction={{ href: "/partidas/criar", label: "Criar partida" }}
              onUnauthorized={goToLogin}
            />
            <MySection<MyOrganizedItem>
              title="Passadas"
              testId="my-section-past"
              path="/api/v1/me/matches?section=Past"
              idOf={occurrenceId}
              renderItem={(item) => (
                <OrganizedCard
                  item={item}
                  allowPendingLink={false}
                  shareCode={shareCodes[item.matchId]}
                  onShareCodeRegenerated={handleShareCodeRegenerated}
                />
              )}
              emptyMessage="As partidas que já rolaram ou foram canceladas aparecem aqui."
              onUnauthorized={goToLogin}
            />
          </div>
        )}
      </div>
    </PageShell>
  );
}
