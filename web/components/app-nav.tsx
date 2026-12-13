"use client";

import { useEffect, useState, useSyncExternalStore } from "react";
import Image from "next/image";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { LogOut } from "lucide-react";
import { NotificationBell } from "@/components/notification-bell";
import { ThemeToggle } from "@/components/theme-toggle";
import { Button } from "@/components/ui/button";
import { useAuth } from "@/lib/auth-context";
import {
  getNavItems,
  isAuthFlowRoute,
  isMatchDetailsRoute,
  isNavItemActive,
  type NavItem,
} from "@/lib/nav-items";
import { logoutAndGoHome } from "@/lib/logout-redirect";
import { fetchSubscription } from "@/lib/subscription";
import { cn } from "@/lib/utils";

/**
 * Navegação global (spec 0030). `AppHeader` é o cabeçalho (celular) / barra
 * superior (desktop, >= 768 px) e abriga a única instância do sino e do
 * alternador de tema; `AppBottomNav` é a barra inferior do celular. Os itens
 * vêm de `lib/nav-items.ts`. Os dois vão no layout raiz, dentro do
 * `AuthProvider`, cada um num `Suspense` (o `usePathname` pode suspender em
 * rotas dinâmicas com Cache Components). Até hidratar e a sessão resolver,
 * ambos renderizam só o esqueleto neutro (ver `useHydrated`).
 */

const FOCUS_RING =
  "outline-none focus-visible:ring-3 focus-visible:ring-ring/50";

const subscribeNever = () => () => {};

/**
 * `false` no servidor e na hidratação, `true` depois dela. O `AuthProvider`
 * pode resolver a sessão antes de um `Suspense` ainda desidratado hidratar;
 * sem esta trava o primeiro render do cliente já usaria `anonymous`/a rota
 * real e divergiria do HTML do servidor (esqueleto). O snapshot de servidor
 * vale durante toda a hidratação, então os dois renders coincidem.
 */
function useHydrated(): boolean {
  return useSyncExternalStore(
    subscribeNever,
    () => true,
    () => false,
  );
}

/** Cobrança do organizador ligada? Só consulta com sessão; falha = sem Assinatura. */
function useBillingEnabled(authenticated: boolean): boolean {
  const [enabled, setEnabled] = useState(false);

  useEffect(() => {
    if (!authenticated) {
      return;
    }
    let active = true;
    void (async () => {
      const result = await fetchSubscription();
      if (active) {
        setEnabled(result.kind === "ok" && result.value.enabled);
      }
    })();
    return () => {
      active = false;
    };
  }, [authenticated]);

  return authenticated && enabled;
}

function Logo() {
  return (
    <Link
      href="/"
      data-testid="nav-logo"
      className={cn("flex min-h-11 items-center rounded-md", FOCUS_RING)}
    >
      <Image
        src="/fecha11-horizontal-light.svg"
        alt="Fecha11"
        width={220}
        height={62}
        priority
        className="h-8 w-auto dark:hidden"
      />
      <Image
        src="/fecha11-horizontal-dark.svg"
        alt="Fecha11"
        width={220}
        height={62}
        priority
        className="hidden h-8 w-auto dark:block"
      />
    </Link>
  );
}

const HEADER_CLASS =
  "sticky top-0 z-30 h-14 items-center gap-3 border-b border-border bg-background px-4";

/** Esqueleto neutro: logo e espaço dos itens (sessão `loading` ou prerender). */
export function AppHeaderSkeleton({
  onMatchDetails = false,
}: {
  onMatchDetails?: boolean;
}) {
  return (
    <header
      data-testid="app-header"
      className={cn(HEADER_CLASS, onMatchDetails ? "hidden md:flex" : "flex")}
    >
      <Logo />
    </header>
  );
}

function TopLink({ item, active }: { item: NavItem; active: boolean }) {
  const Icon = item.icon;
  return (
    <Link
      href={item.href}
      data-testid={`nav-top-item-${item.id}`}
      aria-current={active ? "page" : undefined}
      className={cn(
        "inline-flex min-h-11 items-center gap-2 rounded-md px-3 text-sm font-medium",
        FOCUS_RING,
        active
          ? "font-semibold text-primary"
          : "text-muted-foreground hover:bg-muted hover:text-foreground",
      )}
    >
      <Icon aria-hidden="true" className="size-4" />
      {item.label}
    </Link>
  );
}

export function AppHeader() {
  const pathname = usePathname();
  const auth = useAuth();
  const hydrated = useHydrated();
  const [loggingOut, setLoggingOut] = useState(false);
  const billingEnabled = useBillingEnabled(auth.status === "authenticated");

  const onMatchDetails = isMatchDetailsRoute(pathname);

  if (!hydrated || auth.status === "loading") {
    return <AppHeaderSkeleton onMatchDetails={onMatchDetails} />;
  }

  const items = getNavItems(auth.status, "top", billingEnabled);
  const authenticated = auth.status === "authenticated";

  async function handleLogout() {
    setLoggingOut(true);
    try {
      await logoutAndGoHome(auth.logout);
    } finally {
      setLoggingOut(false);
    }
  }

  return (
    <header
      data-testid="app-header"
      className={cn(HEADER_CLASS, onMatchDetails ? "hidden md:flex" : "flex")}
    >
      <Logo />
      <nav
        aria-label="Principal"
        data-testid="nav-top"
        className="ml-2 hidden flex-1 items-center gap-1 md:flex"
      >
        {items.map((item) => (
          <TopLink
            key={item.id}
            item={item}
            active={isNavItemActive(item, pathname, "top")}
          />
        ))}
      </nav>
      <div className="ml-auto flex items-center gap-2 md:ml-0">
        {!onMatchDetails && <NotificationBell />}
        <ThemeToggle className="min-h-11" />
        {authenticated && (
          <Button
            type="button"
            variant="outline"
            size="sm"
            onClick={() => void handleLogout()}
            disabled={loggingOut}
            data-testid="nav-top-logout"
            className="hidden min-h-11 md:inline-flex"
          >
            <LogOut aria-hidden="true" />
            Sair
          </Button>
        )}
      </div>
    </header>
  );
}

const BOTTOM_BAR_CLASS =
  "fixed inset-x-0 bottom-0 z-40 h-(--app-bottom-nav-h) border-t border-border bg-background md:hidden";

/** Esqueleto da barra inferior: reserva o espaço sem itens de nenhum estado. */
export function AppBottomNavSkeleton() {
  return (
    <div
      aria-hidden="true"
      data-app-bottom-nav=""
      data-testid="nav-bottom-skeleton"
      className={BOTTOM_BAR_CLASS}
    />
  );
}

function BottomLink({ item, active }: { item: NavItem; active: boolean }) {
  const Icon = item.icon;

  if (item.prominent) {
    return (
      <Link
        href={item.href}
        aria-label={item.label}
        aria-current={active ? "page" : undefined}
        data-testid={`nav-bottom-item-${item.id}`}
        className={cn(
          "-mt-5 flex size-[52px] items-center justify-center justify-self-center rounded-2xl bg-primary text-primary-foreground shadow-lg",
          FOCUS_RING,
          active && "ring-2 ring-foreground/40",
        )}
      >
        <Icon aria-hidden="true" className="size-6" strokeWidth={2.6} />
      </Link>
    );
  }

  return (
    <Link
      href={item.href}
      aria-current={active ? "page" : undefined}
      data-testid={`nav-bottom-item-${item.id}`}
      className={cn(
        "flex min-h-11 flex-col items-center justify-center gap-1 rounded-md text-[11px] leading-none",
        FOCUS_RING,
        active
          ? "font-semibold text-primary"
          : "font-medium text-muted-foreground",
      )}
    >
      <Icon aria-hidden="true" className="size-[22px]" />
      {item.label}
    </Link>
  );
}

export function AppBottomNav() {
  const pathname = usePathname();
  const auth = useAuth();
  const hydrated = useHydrated();

  // A rota é igual no servidor e no cliente: decidir antes da trava de
  // hidratação não diverge do HTML. Limite: se `usePathname` suspender, cai no
  // fallback do `Suspense` (esqueleto) até resolver.
  if (isAuthFlowRoute(pathname)) {
    return null;
  }

  if (!hydrated || auth.status === "loading") {
    return <AppBottomNavSkeleton />;
  }

  const items = getNavItems(auth.status, "bottom", false);

  return (
    <nav
      aria-label="Principal"
      data-app-bottom-nav=""
      data-testid="nav-bottom"
      className={cn(
        BOTTOM_BAR_CLASS,
        "grid items-center px-3 pb-[env(safe-area-inset-bottom)]",
        items.length === 2 ? "grid-cols-2" : "grid-cols-5",
      )}
    >
      {items.map((item) => (
        <BottomLink
          key={item.id}
          item={item}
          active={isNavItemActive(item, pathname, "bottom")}
        />
      ))}
    </nav>
  );
}
