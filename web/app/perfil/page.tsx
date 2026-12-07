"use client";

import { useEffect, useRef } from "react";
import { useRouter } from "next/navigation";
import Link from "next/link";
import { useAuth } from "@/lib/auth-context";
import { Button } from "@/components/ui/button";

/**
 * Primeiro recurso protegido de verdade do projeto (Fatia 3,
 * `.plans/0003-login-session-protected-routes-plan.md`, R6/R7; ADR 0009).
 * Mostra `{ id, email }` do usuário autenticado, vindo do `AuthProvider`
 * (já preenchido por `login`/pela renovação silenciosa ao montar — mesmo
 * shape de `GET /api/v1/auth/me`, sem precisar de uma chamada extra).
 *
 * Camada 2 de proteção de rota (ADR 0009, item 6): `proxy.ts` (camada 1, no
 * edge) já trata o caso de cookie totalmente ausente, redirecionando antes
 * mesmo do React montar. Aqui, se depois de resolvida a renovação silenciosa
 * o estado virar `"anonymous"` (cookie presente mas já inválido/expirado),
 * redireciona para `/login?redirect=/perfil` a partir do cliente.
 */
export default function PerfilPage() {
  const router = useRouter();
  const auth = useAuth();

  // Marca um logout explícito (clique no botão) para que o efeito abaixo não
  // o confunda com o caso de a renovação silenciosa falhar (cookie presente
  // mas inválido/expirado) — só este último deve preservar
  // `?redirect=/perfil`; um logout explícito deve ir só para `/login`.
  const isLoggingOutRef = useRef(false);

  useEffect(() => {
    if (auth.status === "anonymous" && !isLoggingOutRef.current) {
      router.replace("/login?redirect=/perfil");
    }
  }, [auth.status, router]);

  async function handleLogout() {
    isLoggingOutRef.current = true;
    await auth.logout();
    router.push("/login");
  }

  if (auth.status !== "authenticated") {
    return (
      <main className="flex flex-1 flex-col items-center justify-center gap-6 bg-background px-6 py-16 text-foreground">
        <p className="text-sm text-muted-foreground">Carregando…</p>
      </main>
    );
  }

  return (
    <main className="flex flex-1 flex-col items-center justify-center gap-6 bg-background px-6 py-16 text-foreground">
      <h1 className="font-display text-2xl font-semibold uppercase tracking-tight">
        Perfil
      </h1>

      <div
        data-testid="perfil-card"
        className="flex w-full max-w-sm flex-col gap-4 rounded-lg border border-border bg-card p-6 text-card-foreground"
      >
        <div className="flex flex-col gap-1">
          <p className="text-sm text-muted-foreground">E-mail</p>
          <p data-testid="perfil-email" className="font-medium">
            {auth.user?.email}
          </p>
        </div>

        <div className="flex flex-col gap-1">
          <p className="text-sm text-muted-foreground">ID</p>
          <p data-testid="perfil-id" className="break-all font-mono text-xs">
            {auth.user?.id}
          </p>
        </div>

        <Link
          href="/perfil/senha"
          data-testid="trocar-senha-link"
          className="text-sm font-medium text-foreground underline underline-offset-4"
        >
          Trocar senha
        </Link>

        <Link
          href="/partidas/criar"
          data-testid="criar-partida-link"
          className="text-sm font-medium text-foreground underline underline-offset-4"
        >
          Criar partida
        </Link>

        <Button
          type="button"
          variant="outline"
          onClick={handleLogout}
          data-testid="logout-button"
        >
          Sair
        </Button>
      </div>
    </main>
  );
}
