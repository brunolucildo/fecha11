"use client";

import { useCallback, useEffect, useState } from "react";
import { useAuth } from "@/lib/auth-context";
import { apiFetch } from "@/lib/session";
import type { FetchState, ProfileData } from "@/lib/me-profile";

type ProfileUpdate = ProfileData | ((previous: ProfileData) => ProfileData);

/**
 * Lê `GET /api/v1/me/profile` quando a sessão está autenticada e devolve o
 * estado da leitura. O efeito depende só de `auth.status`: nenhum outro estado
 * dispara nova leitura (remontar a tela lê de novo, sem cache).
 *
 * `setProfile` atualiza o perfil já carregado, com um valor ou com uma função
 * do valor anterior; sem perfil carregado, a função é ignorada.
 */
export function useMeProfile() {
  const auth = useAuth();
  const [state, setState] = useState<FetchState<ProfileData>>({
    kind: "loading",
  });

  useEffect(() => {
    if (auth.status !== "authenticated") {
      return;
    }

    let cancelled = false;

    apiFetch("/api/v1/me/profile")
      .then(async (response) => {
        if (cancelled) {
          return;
        }

        if (!response.ok) {
          setState({ kind: "error" });
          return;
        }

        const data = (await response.json()) as ProfileData;
        if (cancelled) {
          return;
        }
        setState({ kind: "loaded", data });
      })
      .catch(() => {
        if (!cancelled) {
          setState({ kind: "error" });
        }
      });

    return () => {
      cancelled = true;
    };
  }, [auth.status]);

  const setProfile = useCallback((update: ProfileUpdate) => {
    setState((previous) => {
      if (typeof update !== "function") {
        return { kind: "loaded", data: update };
      }

      return previous.kind === "loaded"
        ? { kind: "loaded", data: update(previous.data) }
        : previous;
    });
  }, []);

  return { state, setProfile };
}
