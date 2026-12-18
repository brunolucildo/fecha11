"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { CalendarX2, Clock, MapPin, Share2, Users } from "lucide-react";
import { useAuth } from "@/lib/auth-context";
import { CoverImage } from "@/components/cover-image";
import { PublicMatchSkeleton } from "@/components/public-match-skeleton";
import { SharePanel } from "@/components/share-panel";
import { Button } from "@/components/ui/button";
import { SHARE_TAGLINE } from "@/lib/share";
import { formatDuration } from "@/lib/match-duration";
import {
  COMPETITION_LEVEL_LABELS,
  SPORT_CATEGORY_LABELS,
} from "@/lib/match-reference-data";
import { formatRatingSummary } from "@/lib/reviews";
import type { SharedMatch, SharedMatchResult } from "@/lib/shared-match";

/**
 * Corpo da página pública `/p/[code]` (spec 0038, R2, R4, R6, R7, R8, R13,
 * R16, R17). Recebe o resultado já buscado no servidor. Mostra só o que a
 * rota pública devolve (sem rua, CEP, mapa, descrição ou participantes). A
 * reserva não acontece aqui: visitante vai para o login e volta à tela de
 * detalhes (`/login?redirect=/matches/<id>[?occurrenceId=]`, padrão da spec
 * 0009). Com cookie de sessão (`hasSessionCookie`, só presença), o esqueleto
 * fica até `useAuth()` resolver; logado é levado ao detalhe com
 * `router.replace` e nunca vê o conteúdo público; cookie expirado
 * (`anonymous`) mostra o conteúdo público.
 */

const FALLBACK_COVER = "/brand/match-cover-fallback.svg";

const weekdayDateFormatter = new Intl.DateTimeFormat("pt-BR", {
  weekday: "long",
  day: "2-digit",
  month: "2-digit",
  timeZone: "America/Sao_Paulo",
});
const timeFormatter = new Intl.DateTimeFormat("pt-BR", {
  hour: "2-digit",
  minute: "2-digit",
  timeZone: "America/Sao_Paulo",
});
const currencyFormatter = new Intl.NumberFormat("pt-BR", {
  style: "currency",
  currency: "BRL",
});

function capitalize(value: string): string {
  return value.charAt(0).toUpperCase() + value.slice(1);
}

function buildDetailsPath(
  matchId: string,
  occurrenceId: string | null,
): string {
  const base = `/matches/${encodeURIComponent(matchId)}`;
  return occurrenceId === null
    ? base
    : `${base}?occurrenceId=${encodeURIComponent(occurrenceId)}`;
}

function buildPublicPath(code: string, occurrenceId: string): string {
  return `/p/${encodeURIComponent(code)}?occurrenceId=${encodeURIComponent(occurrenceId)}`;
}

function formatPrice(match: SharedMatch): string {
  return match.isFree
    ? "Gratuita"
    : currencyFormatter.format(match.pricePerParticipant ?? 0);
}

function formatPlace(match: SharedMatch): string | null {
  const cityState = [match.city, match.state]
    .filter((part): part is string => Boolean(part && part.trim()))
    .join("/");
  const place = [match.neighborhood, cityState].filter((part) =>
    Boolean(part && part.trim()),
  );
  return place.length > 0 ? place.join(" · ") : null;
}

function Message({
  title,
  children,
}: {
  title: string;
  children?: React.ReactNode;
}) {
  return (
    <main className="mx-auto flex w-full max-w-md flex-1 flex-col items-center justify-center gap-4 px-5 py-16 text-center">
      <h1 className="headline text-[32px]">{title}</h1>
      {children}
    </main>
  );
}

export function PublicMatchView({
  code,
  occurrenceId,
  result,
  hasSessionCookie,
}: {
  code: string;
  occurrenceId: string | null;
  result: SharedMatchResult;
  hasSessionCookie: boolean;
}) {
  const router = useRouter();
  const auth = useAuth();
  const [shareOpen, setShareOpen] = useState(false);
  const [coverFailed, setCoverFailed] = useState(false);
  const [now] = useState(() => Date.now());

  const resolvingSession = hasSessionCookie && auth.status === "loading";
  const redirectPath =
    hasSessionCookie &&
    auth.status === "authenticated" &&
    result.status === "ok"
      ? buildDetailsPath(result.match.matchId, occurrenceId)
      : null;

  useEffect(() => {
    if (redirectPath !== null) {
      router.replace(redirectPath);
    }
  }, [redirectPath, router]);

  if (resolvingSession || redirectPath !== null) {
    return <PublicMatchSkeleton />;
  }

  if (result.status === "not-found") {
    return (
      <Message title="Essa pelada não está mais disponível">
        <Button asChild size="lg">
          <Link href="/explorar">Ver peladas perto de você</Link>
        </Button>
      </Message>
    );
  }

  if (result.status === "rate-limited" || result.status === "error") {
    return (
      <Message
        title={
          result.status === "rate-limited"
            ? "Muitas tentativas, aguarde um instante"
            : "Não foi possível carregar essa pelada. Tente de novo"
        }
      >
        <Button size="lg" onClick={() => router.refresh()}>
          Tentar de novo
        </Button>
      </Message>
    );
  }

  const match = result.match;
  const cancelled = match.occurrenceStatus === "Cancelled";
  const ended = !cancelled && new Date(match.endsAt).getTime() <= now;
  const closed = cancelled || ended;
  const soldOut = match.availableSlots <= 0;
  const category =
    SPORT_CATEGORY_LABELS[match.sportCategoryId] ?? match.sportCategoryId;
  const level =
    COMPETITION_LEVEL_LABELS[match.competitionLevelId] ??
    match.competitionLevelId;
  const start = new Date(match.startsAt);
  const durationMinutes = Math.round(
    (new Date(match.endsAt).getTime() - start.getTime()) / 60000,
  );
  const place = formatPlace(match);
  const detailsPath = buildDetailsPath(match.matchId, match.occurrenceId);
  const loginHref = `/login?redirect=${encodeURIComponent(detailsPath)}`;
  const signupHref = `/cadastro?redirect=${encodeURIComponent(detailsPath)}`;

  return (
    <main
      data-testid="public-match"
      className="flex flex-1 flex-col bg-background pb-10 text-foreground"
    >
      <div className="mx-auto w-full max-w-2xl">
        <div className="relative h-[210px] overflow-hidden bg-muted md:mt-6 md:h-72 md:rounded-t-3xl">
          <CoverImage
            src={coverFailed ? FALLBACK_COVER : match.coverImageUrl}
            alt={`Capa da pelada ${match.name}`}
            width={640}
            height={256}
            priority
            referrerPolicy="no-referrer"
            onError={() => setCoverFailed(true)}
            className="h-full w-full object-cover"
          />
        </div>
      </div>

      <div className="relative mx-auto -mt-6 flex w-full max-w-2xl flex-1 flex-col gap-5 rounded-t-[26px] bg-background px-5 pt-5">
        <header className="flex flex-col gap-2">
          <p className="text-[13px] font-semibold tracking-wide text-muted-foreground uppercase">
            {category} · {level}
          </p>
          <h1 className="headline text-[34px] break-words md:text-5xl">
            {match.name}
          </h1>
          {match.organizerRating && (
            <p className="text-sm text-muted-foreground">
              Organizador: {formatRatingSummary(match.organizerRating)}
            </p>
          )}
        </header>

        {cancelled && (
          <div
            role="status"
            className="flex items-center gap-3 rounded-xl border border-danger/25 bg-danger-bg p-4 text-danger"
          >
            <CalendarX2 aria-hidden="true" className="size-5 shrink-0" />
            <p className="text-sm font-semibold">Essa data foi cancelada</p>
          </div>
        )}
        {ended && (
          <div
            role="status"
            className="flex items-center gap-3 rounded-xl border border-warning/25 bg-warning-bg p-4 text-warning"
          >
            <Clock aria-hidden="true" className="size-5 shrink-0" />
            <p className="text-sm font-semibold">Essa data já passou</p>
          </div>
        )}

        <ul className="flex flex-col gap-3 rounded-xl border border-border bg-card p-4 text-[15px]">
          <li className="flex items-start gap-3">
            <Clock
              aria-hidden="true"
              className="mt-0.5 size-[18px] shrink-0 text-muted-foreground"
            />
            <span>
              {capitalize(weekdayDateFormatter.format(start))} ·{" "}
              {timeFormatter.format(start)} ·{" "}
              {formatDuration(Math.max(durationMinutes, 0))} h
            </span>
          </li>
          {place && (
            <li className="flex items-start gap-3">
              <MapPin
                aria-hidden="true"
                className="mt-0.5 size-[18px] shrink-0 text-muted-foreground"
              />
              <span>{place}</span>
            </li>
          )}
          <li className="flex items-start gap-3">
            <Users
              aria-hidden="true"
              className="mt-0.5 size-[18px] shrink-0 text-muted-foreground"
            />
            <span>
              {closed
                ? `${match.totalCapacity} vagas no total`
                : soldOut
                  ? "Lotada"
                  : `${match.availableSlots} vagas disponíveis de ${match.totalCapacity}`}
            </span>
          </li>
          <li className="font-semibold">{formatPrice(match)}</li>
        </ul>

        <div className="flex flex-col gap-3">
          {closed ? (
            match.nextOccurrenceId !== null && (
              <Button asChild size="lg">
                <Link href={buildPublicPath(code, match.nextOccurrenceId)}>
                  Ver próxima data
                </Link>
              </Button>
            )
          ) : (
            <>
              <Button asChild size="lg">
                <Link href={loginHref}>Entrar para pedir vaga</Link>
              </Button>
              <Button asChild variant="outline" size="lg">
                <Link href={signupHref}>Criar conta</Link>
              </Button>
            </>
          )}
          {!cancelled && (
            <Button
              type="button"
              variant="ghost"
              size="lg"
              onClick={() => setShareOpen(true)}
            >
              <Share2 aria-hidden="true" />
              Compartilhar
            </Button>
          )}
        </div>

        <p className="mt-auto pt-4 text-center text-[13px] text-muted-foreground">
          {SHARE_TAGLINE}
        </p>
      </div>

      {!cancelled && (
        <SharePanel
          open={shareOpen}
          onClose={() => setShareOpen(false)}
          shareCode={code}
          name={match.name}
          startsAt={match.startsAt}
          neighborhood={match.neighborhood}
          city={match.city}
          occurrenceId={occurrenceId}
          canRegenerate={false}
          matchId={match.matchId}
        />
      )}
    </main>
  );
}
