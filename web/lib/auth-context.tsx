"use client";

import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useState,
  type ReactNode,
} from "react";
import {
  refreshSession,
  setAccessToken,
  waitForPendingRefresh,
  type SessionUser,
} from "@/lib/session";
import { clearSearchLocation } from "@/lib/search-location";
import { clearPostAuthRedirect } from "@/lib/post-auth-redirect";
import { unsubscribePushOnLogout } from "@/lib/push";

/**
 * `AuthProvider` (Fatia 3, `.plans/0003-login-session-protected-routes-plan.md`,
 * ADR 0009 item 6). Context API simples (sem lib de state management nova):
 * guarda `status`/`user` em `useState` do próprio provider, e delega o
 * access token/a deduplicação de renovação para `lib/session.ts` (módulo
 * puro, compartilhado também pelo `apiFetch` fora de componentes React).
 *
 * Ao montar, dispara uma renovação silenciosa (`refreshSession`): sucesso
 * marca `authenticated`; falha marca `anonymous` sem mostrar erro nenhum
 * (cookie ausente é o caso comum de um visitante nunca logado).
 */

export type AuthStatus = "loading" | "authenticated" | "anonymous";

export type LoginResult =
  | { outcome: "success" }
  | { outcome: "invalid-credentials" }
  | { outcome: "email-not-verified" }
  | { outcome: "rate-limited" }
  | { outcome: "network-error" };

type AuthContextValue = {
  status: AuthStatus;
  user: SessionUser | null;
  login: (email: string, password: string) => Promise<LoginResult>;
  logout: () => Promise<void>;
  /**
   * Marca a sessão como anônima só no estado local (sem chamar o back): usado
   * quando uma chamada descobre que a sessão se perdeu (renovação falhou).
   * Estável entre renders.
   */
  markAnonymous: () => void;
};

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<AuthStatus>("loading");
  const [user, setUser] = useState<SessionUser | null>(null);

  useEffect(() => {
    let cancelled = false;

    refreshSession().then((result) => {
      if (cancelled) {
        return;
      }

      if (result) {
        setUser(result.user);
        setStatus("authenticated");
      } else {
        setUser(null);
        setStatus("anonymous");
      }
    });

    return () => {
      cancelled = true;
    };
  }, []);

  async function login(email: string, password: string): Promise<LoginResult> {
    try {
      const response = await fetch("/api/v1/auth/login", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ email, password }),
      });

      if (response.status === 200) {
        const body = (await response.json()) as {
          accessToken: string;
          accessTokenExpiresAt: string;
          user: SessionUser;
        };

        setAccessToken(body.accessToken);
        setUser(body.user);
        setStatus("authenticated");
        return { outcome: "success" };
      }

      if (response.status === 401) {
        return { outcome: "invalid-credentials" };
      }

      if (response.status === 403) {
        return { outcome: "email-not-verified" };
      }

      if (response.status === 429) {
        return { outcome: "rate-limited" };
      }

      return { outcome: "network-error" };
    } catch {
      return { outcome: "network-error" };
    }
  }

  async function logout(): Promise<void> {
    // Aguarda uma renovação em voo (disparada pelo mount ou por um
    // `apiFetch` concorrente) antes de chamar o logout — evita que ela
    // termine depois e regrave o cookie/token como se a sessão ainda
    // existisse (I8).
    await waitForPendingRefresh();

    // Spec 0020: tira a assinatura de push deste aparelho enquanto o token
    // ainda vale (espera curta, nunca trava a saída).
    await unsubscribePushOnLogout().catch(() => undefined);

    try {
      await fetch("/api/v1/auth/logout", { method: "POST" });
    } catch {
      // Ignorado de propósito: o back sempre responde 200 (idempotente), e
      // o estado local precisa ser limpo independente do resultado da
      // chamada de rede.
    } finally {
      setAccessToken(null);
      // Spec 0009 (P4): a última localização de busca (em memória) não
      // sobrevive ao logout.
      clearSearchLocation();
      // Spec 0009 R4: o destino pós-login guardado também não sobrevive.
      clearPostAuthRedirect();
      setUser(null);
      setStatus("anonymous");
    }
  }

  const markAnonymous = useCallback(() => {
    setUser(null);
    setStatus("anonymous");
  }, []);

  return (
    <AuthContext.Provider
      value={{ status, user, login, logout, markAnonymous }}
    >
      {children}
    </AuthContext.Provider>
  );
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext);

  if (!context) {
    throw new Error("useAuth precisa ser usado dentro de um AuthProvider.");
  }

  return context;
}
