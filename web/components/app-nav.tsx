"use client";

import { useEffect, useState, useSyncExternalStore } from "react";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { LogOut } from "lucide-react";
import { NotificationBell } from "@/components/notification-bell";
import { ThemeToggle } from "@/components/theme-toggle";
import { BrandLogo } from "@/components/brand-logo";
import { useAuth } from "@/lib/auth-context";
import {
  getNavItems,
  isAuthFlowRoute,
  isBandContinuationRoute,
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
  "outline-none focus-visible:ring-3 focus-visible:ring-brand-lime/60";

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
      <BrandLogo onBand priority />
    </Link>
  );
}

/**
 * Faixa de marca (DESIGN.md): verde-grafite nos dois temas, cantos inferiores
 * arredondados no celular. No desktop vira barra fixa de largura total. Em
 * `/explorar` (e na home) a faixa continua na página (local + dias), então o
 * canto inferior some e a página fecha a curva.
 */
const HEADER_CLASS =
  "relative z-30 min-h-16 items-center gap-3 bg-brand-band px-5 pt-[env(safe-area-inset-top)] text-brand-on-band md:sticky md:top-0 md:rounded-none md:px-[max(2rem,calc((100vw-72rem)/2))]";
const HEADER_ROUNDED = "rounded-b-3xl";

/** Esqueleto neutro: logo e espaço dos itens (sessão `loading` ou prerender). */
export function AppHeaderSkeleton({
  onMatchDetails = false,
}: {
  onMatchDetails?: boolean;
}) {
  return (
    <header
      data-testid="app-header"
      className={cn(
        HEADER_CLASS,
        HEADER_ROUNDED,
        onMatchDetails ? "hidden md:flex" : "flex",
      )}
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
        "inline-flex min-h-11 items-center gap-2 rounded-full px-4 text-sm font-medium transition-colors",
        FOCUS_RING,
        active
          ? "bg-white/10 font-semibold text-brand-lime"
          : "text-brand-on-band-muted hover:bg-white/10 hover:text-white",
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

  const bandContinues = isBandContinuationRoute(pathname);

  return (
    <header
      data-testid="app-header"
      className={cn(
        HEADER_CLASS,
        !bandContinues && HEADER_ROUNDED,
        onMatchDetails ? "hidden md:flex" : "flex",
      )}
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
          <button
            type="button"
            onClick={() => void handleLogout()}
            disabled={loggingOut}
            data-testid="nav-top-logout"
            className={cn(
              "hidden min-h-11 items-center gap-2 rounded-full border border-white/15 px-4 text-sm font-medium text-brand-on-band transition-colors hover:bg-white/10 disabled:opacity-50 md:inline-flex",
              FOCUS_RING,
            )}
          >
            <LogOut aria-hidden="true" className="size-4" />
            Sair
          </button>
        )}
      </div>
    </header>
  );
}

const BOTTOM_BAR_CLASS =
  "fixed inset-x-0 bottom-0 z-40 h-(--app-bottom-nav-h) border-t border-border bg-background shadow-bar md:hidden";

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

const BOTTOM_FOCUS =
  "outline-none focus-visible:ring-3 focus-visible:ring-ring/50";

function BottomLink({ item, active }: { item: NavItem; active: boolean }) {
  const Icon = item.icon;

  if (item.prominent) {
    // "Criar" central elevado: quadrado arredondado escuro com "+" limão (B).
    return (
      <Link
        href={item.href}
        aria-label={item.label}
        aria-current={active ? "page" : undefined}
        data-testid={`nav-bottom-item-${item.id}`}
        className={cn(
          "-mt-7 flex size-14 items-center justify-center justify-self-center rounded-2xl bg-brand-band text-brand-lime shadow-lift ring-4 ring-background transition-transform duration-150 active:scale-95 dark:bg-brand-lime dark:text-brand-on-lime",
          BOTTOM_FOCUS,
          active && "outline-2 outline-offset-2 outline-primary",
        )}
      >
        <Icon aria-hidden="true" className="size-7" strokeWidth={2.8} />
      </Link>
    );
  }

  return (
    <Link
      href={item.href}
      aria-current={active ? "page" : undefined}
      data-testid={`nav-bottom-item-${item.id}`}
      className={cn(
        "relative flex min-h-11 flex-col items-center justify-center gap-1 rounded-xl text-[11px] leading-none transition-colors",
        BOTTOM_FOCUS,
        active
          ? "font-semibold text-primary"
          : "font-medium text-muted-foreground",
      )}
    >
      <Icon
        aria-hidden="true"
        className="size-6"
        strokeWidth={active ? 2.4 : 1.9}
      />
      {item.shortLabel ? (
        <>
          <span aria-hidden="true">{item.shortLabel}</span>
          <span className="sr-only">{item.label}</span>
        </>
      ) : (
        <span className="max-w-full truncate">{item.label}</span>
      )}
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
        "grid items-center px-2 pb-[env(safe-area-inset-bottom)]",
        items.length <= 3 ? "grid-cols-3" : "grid-cols-5",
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
