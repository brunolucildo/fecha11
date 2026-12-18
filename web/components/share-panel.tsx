"use client";

import * as React from "react";
import { Check, Copy, RefreshCw, Send, Share2, X } from "lucide-react";
import { Dialog } from "radix-ui";
import { Button } from "@/components/ui/button";
import {
  buildShareText,
  buildShareUrl,
  buildTelegramUrl,
  buildWhatsAppUrl,
  getShareOrigin,
  regenerateShareCode,
} from "@/lib/share";

/**
 * Painel "Compartilhar pelada" (spec 0038, R11, R12, R18). Componente único
 * reaproveitado pelo detalhe, pela lista "Organizadas" e pelo pós-criação.
 * Diálogo do Radix: foco preso, Esc fecha e o foco volta a quem abriu.
 */

export type SharePanelProps = {
  open: boolean;
  onClose: () => void;
  shareCode: string;
  name: string;
  startsAt: string;
  neighborhood?: string | null;
  city?: string | null;
  occurrenceId?: string | null;
  canRegenerate: boolean;
  matchId: string;
  onRegenerated?: (shareCode: string) => void;
};

type Feedback = { tone: "success" | "danger"; message: string } | null;

const noopSubscribe = () => () => {};
const canNativeShare = () => typeof navigator.share === "function";
const cannotNativeShare = () => false;

export function SharePanel({
  open,
  onClose,
  shareCode,
  name,
  startsAt,
  neighborhood,
  city,
  occurrenceId,
  canRegenerate,
  matchId,
  onRegenerated,
}: SharePanelProps) {
  const hasNativeShare = React.useSyncExternalStore(
    noopSubscribe,
    canNativeShare,
    cannotNativeShare,
  );
  const inputRef = React.useRef<HTMLInputElement>(null);
  // O código regenerado só vale enquanto a prop ainda é a que o originou.
  const [regenerated, setRegenerated] = React.useState<{
    base: string;
    code: string;
  } | null>(null);
  const [feedback, setFeedback] = React.useState<Feedback>(null);
  const [confirming, setConfirming] = React.useState(false);
  const [regenerating, setRegenerating] = React.useState(false);

  const currentCode =
    regenerated !== null && regenerated.base === shareCode
      ? regenerated.code
      : shareCode;
  const origin = open ? getShareOrigin() : "";
  const url = buildShareUrl({ origin, shareCode: currentCode, occurrenceId });
  const textDetails = { name, startsAt, neighborhood, city };
  const shareText = buildShareText({ ...textDetails, url });
  const telegramText = buildShareText(textDetails);

  function handleOpenChange(next: boolean) {
    if (!next) {
      setFeedback(null);
      setConfirming(false);
      onClose();
    }
  }

  async function handleCopy() {
    try {
      await navigator.clipboard.writeText(url);
      setFeedback({ tone: "success", message: "Link copiado" });
    } catch {
      inputRef.current?.focus();
      inputRef.current?.select();
      setFeedback({
        tone: "danger",
        message: "Não foi possível copiar o link",
      });
    }
  }

  async function handleNativeShare() {
    try {
      await navigator.share({ title: name, text: shareText, url });
      setFeedback(null);
    } catch (error) {
      // Cancelar a folha de compartilhamento não é erro.
      if (error instanceof DOMException && error.name === "AbortError") {
        return;
      }
      setFeedback({
        tone: "danger",
        message: "Não foi possível compartilhar o link",
      });
    }
  }

  async function handleRegenerate() {
    setRegenerating(true);
    setFeedback(null);
    const result = await regenerateShareCode(matchId);
    setRegenerating(false);
    setConfirming(false);
    if (!result.ok) {
      setFeedback({ tone: "danger", message: result.message });
      return;
    }
    setRegenerated({ base: shareCode, code: result.shareCode });
    setFeedback({
      tone: "success",
      message: "Novo link gerado. O link antigo deixou de funcionar.",
    });
    onRegenerated?.(result.shareCode);
  }

  return (
    <Dialog.Root open={open} onOpenChange={handleOpenChange}>
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 z-[80] bg-black/50" />
        <Dialog.Content
          data-testid="share-panel"
          aria-describedby="share-panel-description"
          className="fixed inset-x-0 bottom-0 z-[90] flex max-h-[88dvh] flex-col gap-5 overflow-y-auto rounded-t-3xl border-t border-border bg-card p-5 shadow-lift outline-none md:inset-x-auto md:top-1/2 md:bottom-auto md:left-1/2 md:w-[30rem] md:-translate-x-1/2 md:-translate-y-1/2 md:rounded-3xl md:border md:p-6"
        >
          <div className="flex items-start justify-between gap-3">
            <div className="flex flex-col gap-1">
              <Dialog.Title className="text-xl font-bold text-foreground">
                Compartilhar pelada
              </Dialog.Title>
              <Dialog.Description
                id="share-panel-description"
                className="text-sm text-muted-foreground"
              >
                Mande o link para a galera. Para o Instagram, copie o link ou
                use &quot;Compartilhar&quot;.
              </Dialog.Description>
            </div>
            <Dialog.Close asChild>
              <Button
                type="button"
                variant="ghost"
                size="icon"
                aria-label="Fechar"
                data-testid="share-panel-close"
              >
                <X aria-hidden="true" className="size-5" />
              </Button>
            </Dialog.Close>
          </div>

          <div className="flex flex-col gap-2">
            <label
              htmlFor="share-panel-url"
              className="text-sm font-semibold text-foreground"
            >
              Link da pelada
            </label>
            <input
              id="share-panel-url"
              ref={inputRef}
              readOnly
              value={url}
              data-testid="share-panel-url"
              onFocus={(event) => event.currentTarget.select()}
              className="h-12 w-full min-w-0 rounded-xl border border-border bg-surface px-4 text-base text-foreground outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/40"
            />
          </div>

          <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
            <Button
              type="button"
              data-testid="share-panel-copy"
              onClick={handleCopy}
            >
              <Copy aria-hidden="true" />
              Copiar link
            </Button>
            {hasNativeShare && (
              <Button
                type="button"
                variant="outline"
                data-testid="share-panel-native"
                onClick={handleNativeShare}
              >
                <Share2 aria-hidden="true" />
                Compartilhar
              </Button>
            )}
            <Button
              asChild
              variant="outline"
              data-testid="share-panel-whatsapp"
            >
              <a
                href={buildWhatsAppUrl(shareText)}
                target="_blank"
                rel="noopener noreferrer"
              >
                <Send aria-hidden="true" />
                WhatsApp
              </a>
            </Button>
            <Button
              asChild
              variant="outline"
              data-testid="share-panel-telegram"
            >
              <a
                href={buildTelegramUrl(url, telegramText)}
                target="_blank"
                rel="noopener noreferrer"
              >
                <Send aria-hidden="true" />
                Telegram
              </a>
            </Button>
          </div>

          <div
            role="status"
            aria-live="polite"
            data-testid="share-panel-feedback"
            className="empty:hidden"
          >
            {feedback !== null && (
              <p
                className={
                  feedback.tone === "success"
                    ? "flex items-start gap-2 rounded-xl bg-success-bg px-4 py-3 text-sm font-medium text-success"
                    : "flex items-start gap-2 rounded-xl bg-danger-bg px-4 py-3 text-sm font-medium text-danger"
                }
              >
                {feedback.tone === "success" && (
                  <Check
                    aria-hidden="true"
                    className="mt-0.5 size-4 shrink-0"
                  />
                )}
                {feedback.message}
              </p>
            )}
          </div>

          {canRegenerate && (
            <div className="flex flex-col gap-3 border-t border-border pt-4">
              {confirming ? (
                <div
                  role="group"
                  aria-label="Confirmar novo link"
                  className="flex flex-col gap-3"
                >
                  <p className="text-sm text-foreground">
                    Quem já recebeu o link antigo não vai conseguir abrir. O
                    link antigo deixará de funcionar. Gerar um novo link?
                  </p>
                  <div className="flex flex-col gap-2 sm:flex-row">
                    <Button
                      type="button"
                      variant="destructive"
                      disabled={regenerating}
                      data-testid="share-panel-regenerate-confirm"
                      onClick={handleRegenerate}
                    >
                      {regenerating ? "Gerando…" : "Sim, gerar novo link"}
                    </Button>
                    <Button
                      type="button"
                      variant="ghost"
                      disabled={regenerating}
                      data-testid="share-panel-regenerate-cancel"
                      onClick={() => setConfirming(false)}
                    >
                      Cancelar
                    </Button>
                  </div>
                </div>
              ) : (
                <Button
                  type="button"
                  variant="ghost"
                  data-testid="share-panel-regenerate"
                  onClick={() => {
                    setFeedback(null);
                    setConfirming(true);
                  }}
                >
                  <RefreshCw aria-hidden="true" />
                  Gerar novo link
                </Button>
              )}
            </div>
          )}
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  );
}
