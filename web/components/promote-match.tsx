"use client";

import * as React from "react";
import { Check, Copy, Share2 } from "lucide-react";
import { Button } from "@/components/ui/button";
import { SharePanel } from "@/components/share-panel";
import { buildShareUrl, getShareOrigin } from "@/lib/share";

/**
 * Bloco "Divulgar sua pelada" da tela de sucesso da criação (spec 0038, R10):
 * mostra o link curto já pronto, copia em um toque e abre o painel completo.
 * Guarda o código em estado para refletir "Gerar novo link" (R18).
 */

export type PromoteMatchProps = {
  matchId: string;
  shareCode: string;
  name: string;
  startsAt: string;
  neighborhood?: string | null;
  city?: string | null;
};

export function PromoteMatch({
  matchId,
  shareCode,
  name,
  startsAt,
  neighborhood,
  city,
}: PromoteMatchProps) {
  const [open, setOpen] = React.useState(false);
  const [regenerated, setRegenerated] = React.useState<{
    base: string;
    code: string;
  } | null>(null);
  const [copyFeedback, setCopyFeedback] = React.useState<{
    ok: boolean;
    message: string;
  } | null>(null);

  const currentCode =
    regenerated !== null && regenerated.base === shareCode
      ? regenerated.code
      : shareCode;
  const url = buildShareUrl({
    origin: getShareOrigin(),
    shareCode: currentCode,
  });

  async function handleCopy() {
    try {
      await navigator.clipboard.writeText(url);
      setCopyFeedback({ ok: true, message: "Link copiado" });
    } catch {
      setCopyFeedback({
        ok: false,
        message: "Não foi possível copiar o link",
      });
    }
  }

  return (
    <section
      aria-labelledby="divulgar-pelada-title"
      data-testid="criar-partida-divulgar"
      className="flex flex-col gap-3 rounded-xl bg-muted p-4"
    >
      <h2 id="divulgar-pelada-title" className="text-lg font-bold">
        Divulgar sua pelada
      </h2>
      <p
        data-testid="criar-partida-divulgar-link"
        className="break-all text-sm font-semibold text-primary"
      >
        {url}
      </p>
      <div className="flex flex-col gap-2 sm:flex-row">
        <Button
          type="button"
          variant="outline"
          data-testid="criar-partida-divulgar-copy"
          onClick={handleCopy}
        >
          <Copy aria-hidden="true" />
          Copiar link
        </Button>
        <Button
          type="button"
          data-testid="criar-partida-divulgar-share"
          onClick={() => setOpen(true)}
        >
          <Share2 aria-hidden="true" />
          Compartilhar
        </Button>
      </div>
      <p
        role="status"
        aria-live="polite"
        data-testid="criar-partida-divulgar-feedback"
        className={
          copyFeedback?.ok === false
            ? "flex items-center gap-2 text-sm font-medium text-danger empty:hidden"
            : "flex items-center gap-2 text-sm font-medium text-success empty:hidden"
        }
      >
        {copyFeedback?.ok === true && (
          <Check aria-hidden="true" className="size-4 shrink-0" />
        )}
        {copyFeedback?.message}
      </p>
      <SharePanel
        open={open}
        onClose={() => setOpen(false)}
        shareCode={currentCode}
        name={name}
        startsAt={startsAt}
        neighborhood={neighborhood}
        city={city}
        canRegenerate
        matchId={matchId}
        onRegenerated={(code) => setRegenerated({ base: shareCode, code })}
      />
    </section>
  );
}
