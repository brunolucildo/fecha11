import {
  CalendarDays,
  Compass,
  CreditCard,
  LogIn,
  MessageCircle,
  Plus,
  User,
  UserPlus,
  Users,
  type LucideIcon,
} from "lucide-react";

/**
 * Lista única dos itens da navegação global (spec 0030). Barra inferior
 * (celular) e barra superior (desktop) leem daqui; para habilitar um item
 * novo basta mudar uma entrada. Explorar vale para os dois estados (spec 0031).
 */

export type NavSession = "authenticated" | "anonymous";
export type NavPlacement = "bottom" | "top";

export type NavItem = {
  id: string;
  label: string;
  /** Rótulo curto para a barra inferior (cabe em 1 linha); o acessível segue `label`. */
  shortLabel?: string;
  href: string;
  icon: LucideIcon;
  /** Estado de sessão em que o item aparece (`any`: nos dois). */
  session: NavSession | "any";
  /** Também aparece na barra inferior (celular). Todos aparecem na superior. */
  bottom: boolean;
  /** Botão central elevado da barra inferior ("Criar partida"). */
  prominent?: boolean;
  /** Só aparece com a cobrança do organizador ligada. */
  requiresBilling?: boolean;
  /** Rota própria do item. */
  matches: (pathname: string) => boolean;
  /** Rotas que também marcam o item, só na barra inferior. */
  bottomAlsoActive?: (pathname: string) => boolean;
};

function isPathOrChild(pathname: string, base: string): boolean {
  return pathname === base || pathname.startsWith(`${base}/`);
}

export const NAV_ITEMS: readonly NavItem[] = [
  {
    id: "explorar",
    label: "Explorar",
    href: "/explorar",
    icon: Compass,
    session: "any",
    bottom: true,
    matches: (p) =>
      isPathOrChild(p, "/explorar") || isPathOrChild(p, "/matches"),
  },
  {
    id: "minhas-partidas",
    label: "Minhas partidas",
    shortLabel: "Minhas",
    href: "/minhas-partidas",
    icon: CalendarDays,
    session: "authenticated",
    bottom: true,
    matches: (p) => isPathOrChild(p, "/minhas-partidas"),
  },
  {
    id: "criar-partida",
    label: "Criar partida",
    href: "/partidas/criar",
    icon: Plus,
    session: "authenticated",
    bottom: true,
    prominent: true,
    matches: (p) => isPathOrChild(p, "/partidas/criar"),
  },
  {
    id: "mensagens",
    label: "Mensagens",
    href: "/mensagens",
    icon: MessageCircle,
    session: "authenticated",
    bottom: true,
    matches: (p) => isPathOrChild(p, "/mensagens"),
  },
  {
    id: "grupos",
    label: "Grupos",
    href: "/grupos",
    icon: Users,
    session: "authenticated",
    bottom: false,
    matches: (p) => isPathOrChild(p, "/grupos"),
  },
  {
    id: "perfil",
    label: "Perfil",
    href: "/perfil",
    icon: User,
    session: "authenticated",
    bottom: true,
    matches: (p) => isPathOrChild(p, "/perfil"),
    bottomAlsoActive: (p) =>
      isPathOrChild(p, "/grupos") || isPathOrChild(p, "/assinatura"),
  },
  {
    id: "assinatura",
    label: "Assinatura",
    href: "/assinatura",
    icon: CreditCard,
    session: "authenticated",
    bottom: false,
    requiresBilling: true,
    matches: (p) => isPathOrChild(p, "/assinatura"),
  },
  {
    id: "entrar",
    label: "Entrar",
    href: "/login",
    icon: LogIn,
    session: "anonymous",
    bottom: true,
    matches: (p) => isPathOrChild(p, "/login"),
  },
  {
    id: "criar-conta",
    label: "Criar conta",
    href: "/cadastro",
    icon: UserPlus,
    session: "anonymous",
    bottom: true,
    matches: (p) => isPathOrChild(p, "/cadastro"),
  },
];

export function getNavItems(
  session: NavSession,
  placement: NavPlacement,
  billingEnabled: boolean,
): NavItem[] {
  return NAV_ITEMS.filter(
    (item) =>
      (item.session === "any" || item.session === session) &&
      (placement === "top" || item.bottom) &&
      (!item.requiresBilling || billingEnabled),
  );
}

export function isNavItemActive(
  item: NavItem,
  pathname: string,
  placement: NavPlacement,
): boolean {
  if (item.matches(pathname)) {
    return true;
  }
  return (
    placement === "bottom" &&
    item.bottomAlsoActive !== undefined &&
    item.bottomAlsoActive(pathname)
  );
}

const AUTH_FLOW_ROUTES = [
  "/login",
  "/cadastro",
  "/verifique-seu-email",
  "/confirmar-email",
  "/esqueci-minha-senha",
  "/redefinir-senha",
];

/** Telas de autenticação e confirmação: só o cabeçalho fino, sem barra inferior (R8). */
export function isAuthFlowRoute(pathname: string): boolean {
  return AUTH_FLOW_ROUTES.some((route) => isPathOrChild(pathname, route));
}

/** Detalhe da partida (`/matches/[id]`), não a edição (R15). */
export function isMatchDetailsRoute(pathname: string): boolean {
  return /^\/matches\/[^/]+\/?$/.test(pathname);
}

/** Rotas em que a página continua a faixa do cabeçalho (home: hero; explorar: local + faixa de dias). */
export function isBandContinuationRoute(pathname: string): boolean {
  return (
    pathname === "/" ||
    pathname === "/explorar" ||
    pathname.startsWith("/explorar/")
  );
}
