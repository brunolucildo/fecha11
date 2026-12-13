import { NextResponse } from "next/server";
import type { NextRequest } from "next/server";

/**
 * Camada 1 de proteção de rota (edge, antes do React montar — ADR 0009, item
 * 6; `.plans/0003-login-session-protected-routes-plan.md`). Verifica só a
 * **presença** do cookie `fecha11_refresh` nas rotas protegidas — nunca
 * decide validade do token aqui (isso é client-side, camada 2, ver
 * `lib/auth-context.tsx`).
 *
 * `middleware.ts` está `deprecated` no Next.js 16.5 já instalado (renomeado
 * para `proxy.ts`, confirmado em
 * `node_modules/next/dist/docs/app/api-reference/file-conventions/proxy.md`
 * e `node_modules/next/dist/docs/messages/middleware-to-proxy.md`) — por
 * isso este arquivo usa o nome/export atual (`proxy`, não `middleware`).
 *
 * `PROTECTED_ROUTE_PREFIXES` é a lista única de prefixos protegidos — specs
 * futuras só adicionam um prefixo novo aqui, não reescrevem este arquivo.
 * `config.matcher` precisa ser um literal estático (exigência do Next.js,
 * não aceita variável) — por isso é mantido manualmente em sincronia com
 * esta lista, ver comentário abaixo no `matcher`.
 */
export const PROTECTED_ROUTE_PREFIXES = [
  "/perfil",
  "/partidas/criar",
  "/explorar",
  "/minhas-partidas",
  "/notificacoes",
  "/grupos",
  "/mensagens",
  "/assinatura",
];

const REFRESH_TOKEN_COOKIE_NAME = "fecha11_refresh";

export function proxy(request: NextRequest) {
  const { pathname } = request.nextUrl;

  const isProtectedRoute = PROTECTED_ROUTE_PREFIXES.some(
    (prefix) => pathname === prefix || pathname.startsWith(`${prefix}/`),
  );

  if (!isProtectedRoute) {
    return NextResponse.next();
  }

  const hasRefreshTokenCookie = request.cookies.has(REFRESH_TOKEN_COOKIE_NAME);

  if (hasRefreshTokenCookie) {
    return NextResponse.next();
  }

  const loginUrl = new URL("/login", request.url);
  // Spec 0016: a visão Mapa de `/explorar` sobrevive ao login. Só `view=mapa`
  // é preservado (lista fechada) — nunca a query inteira.
  const keepMapView =
    pathname === "/explorar" &&
    request.nextUrl.searchParams.get("view") === "mapa";
  loginUrl.searchParams.set(
    "redirect",
    keepMapView ? "/explorar?view=mapa" : pathname,
  );
  return NextResponse.redirect(loginUrl);
}

export const config = {
  // Mantenha em sincronia manual com `PROTECTED_ROUTE_PREFIXES` acima — o
  // `matcher` do Next.js precisa ser um literal estático (não aceita a
  // constante diretamente). `/perfil` (e subrotas), `/partidas/criar` (spec
  // 0006, Fatia 3) e `/explorar` (spec 0007, Fatia 2 — listagem de
  // partidas) são os recursos protegidos hoje.
  matcher: [
    "/perfil",
    "/perfil/:path*",
    "/partidas/criar",
    "/explorar",
    "/explorar/:path*",
    "/minhas-partidas",
    "/minhas-partidas/:path*",
    "/notificacoes",
    "/notificacoes/:path*",
    "/grupos",
    "/grupos/:path*",
    "/mensagens",
    "/mensagens/:path*",
    "/assinatura",
    "/assinatura/:path*",
  ],
};
