import Link from "next/link";
import { Star } from "lucide-react";
import { CoverImage } from "@/components/cover-image";
import { FillBar } from "@/components/ui/fill-bar";
import { StatusPill } from "@/components/ui/status-pill";
import { formatRatingSummary, type OrganizerRating } from "@/lib/reviews";
import {
  COMPETITION_LEVEL_LABELS,
  SPORT_CATEGORY_LABELS,
} from "@/lib/match-reference-data";

/**
 * Item devolvido por `GET /api/v1/matches` (spec 0007,
 * `.plans/0007-match-listing-plan.md`, R4/`MatchListItemResponse`).
 * `availableSlots` é `totalCapacity` nesta spec (proxy temporário até a 0010
 * existir, documentado no back) — o front só exibe o valor recebido, nunca
 * calcula.
 *
 * `distanceKm` (spec 0008, `.plans/0008-location-discovery-filters-plan.md`,
 * Fatia 2a, R4) só vem preenchido quando a busca tem uma localização de
 * referência conhecida (GPS ou busca manual resolvida) — `null` caso
 * contrário (estado inicial, R13).
 */
export type MatchListItem = {
  matchId: string;
  occurrenceId: string;
  name: string;
  sportCategoryId: string;
  competitionLevelId: string;
  startsAt: string;
  endsAt: string;
  isFree: boolean;
  pricePerParticipant: number | null;
  totalCapacity: number;
  availableSlots: number;
  coverImageUrl: string;
  distanceKm: number | null;
  /**
   * Coordenada **aproximada** (2 casas decimais, ≈ 1,1 km) do local, só para o
   * pin do mapa (spec 0016, ADR 0022). O card não a exibe; nunca é a coordenada real.
   * Ausente na listagem anônima (spec 0031).
   */
  latitude?: number;
  longitude?: number;
  /** Nota média do organizador (spec 0021); `null` sem avaliações. */
  organizerRating?: OrganizerRating | null;
  /** O organizador divide um grupo comigo (spec 0025); só o booleano. */
  fromMyGroups?: boolean;
  /** O organizador tem assinatura vigente (spec 0029); só com a cobrança ligada. */
  isFeatured?: boolean;
};

const timeFormatter = new Intl.DateTimeFormat("pt-BR", {
  hour: "2-digit",
  minute: "2-digit",
});

const dayFormatter = new Intl.DateTimeFormat("pt-BR", {
  weekday: "short",
  day: "2-digit",
  month: "2-digit",
});

const currencyFormatter = new Intl.NumberFormat("pt-BR", {
  style: "currency",
  currency: "BRL",
});

const distanceFormatter = new Intl.NumberFormat("pt-BR", {
  maximumFractionDigits: 1,
});

function formatPrice(item: MatchListItem): string {
  if (item.isFree) {
    return "Gratuito";
  }

  return currencyFormatter.format(item.pricePerParticipant ?? 0);
}

function formatDistance(distanceKm: number): string {
  return `${distanceFormatter.format(distanceKm)} km`;
}

/** "ter., 08/12" -> "Ter, 08/12" */
function formatDay(date: Date): string {
  const text = dayFormatter.format(date).replace(".", "").replace(",", ", ");
  return text.charAt(0).toUpperCase() + text.slice(1).replace(/\s+/g, " ");
}

/**
 * Card de partida da listagem (`/explorar`), conforme as telas aprovadas
 * (`assets/screens/explorar-*.png`): capa com selo de categoria/nível e selo
 * "FALTAM N", horário no accent, preço em Barlow Condensed, barra de
 * preenchimento do time, distância e o "Entrar" (visual: o card inteiro é um
 * `Link`, sem elemento interativo aninhado). Campos de 0007 (R4) + distância
 * (0008). Desde a spec 0009 o conteúdo inteiro é um `Link` para
 * `/matches/{matchId}?occurrenceId={occurrenceId}`.
 *
 * Estados: padrão, hover (sobe 2 px), foco (anel no card), lotado ("Lotado" no
 * selo e "Ver" no lugar de "Entrar").
 */
export function MatchCard({
  item,
  priority = false,
}: {
  item: MatchListItem;
  /** Primeiro card da lista: a capa é candidata a LCP e carrega sem atraso. */
  priority?: boolean;
}) {
  const sportCategoryLabel =
    SPORT_CATEGORY_LABELS[item.sportCategoryId] ?? item.sportCategoryId;
  const competitionLevelLabel =
    COMPETITION_LEVEL_LABELS[item.competitionLevelId] ??
    item.competitionLevelId;

  const starts = new Date(item.startsAt);
  const ends = new Date(item.endsAt);
  const full = item.availableSlots <= 0;
  const confirmed = Math.max(0, item.totalCapacity - item.availableSlots);

  return (
    <article
      data-testid={`match-card-${item.occurrenceId}`}
      className="group/card overflow-hidden rounded-xl border border-border bg-card text-card-foreground shadow-card transition-[transform,box-shadow] duration-200 ease-out-quint focus-within:ring-3 focus-within:ring-ring/50 hover:-translate-y-0.5 hover:shadow-lift"
    >
      <Link
        href={`/matches/${item.matchId}?occurrenceId=${item.occurrenceId}`}
        className="flex flex-col outline-none"
      >
        <div className="relative h-36 overflow-hidden bg-brand-band">
          <CoverImage
            src={item.coverImageUrl}
            alt={item.name}
            width={640}
            height={240}
            priority={priority}
            data-testid="match-card-cover"
            className="h-full w-full object-cover transition-transform duration-500 ease-out-quint group-hover/card:scale-[1.03]"
          />
          <div className="absolute inset-x-3 top-3 flex items-start justify-between gap-2">
            <StatusPill tone="onPhoto" className="px-3.5 py-2 text-[13px]">
              <span data-testid="match-card-category">
                {sportCategoryLabel}
              </span>
              <span aria-hidden="true">·</span>
              <span data-testid="match-card-level">
                {competitionLevelLabel}
              </span>
            </StatusPill>
            <span
              data-testid="match-card-vagas"
              className="score rounded-full bg-brand-band px-3.5 py-2 text-[15px] tracking-wide text-brand-lime uppercase shadow-lift"
            >
              {full ? "Lotado" : `Faltam ${item.availableSlots}`}
            </span>
          </div>
          {(item.isFeatured || item.fromMyGroups) && (
            <div className="absolute bottom-3 left-3 flex gap-2">
              {item.isFeatured && (
                <StatusPill data-testid="match-card-featured" tone="warning">
                  <Star aria-hidden="true" className="size-3" /> Destaque
                </StatusPill>
              )}
              {item.fromMyGroups && (
                <StatusPill
                  data-testid="match-card-from-my-groups"
                  tone="success"
                >
                  Da sua turma
                </StatusPill>
              )}
            </div>
          )}
        </div>

        <div className="flex flex-col gap-3 p-4">
          <div className="flex items-baseline justify-between gap-3">
            <p
              data-testid="match-card-datetime"
              className="score text-[22px] text-primary"
            >
              <time dateTime={item.startsAt}>
                {timeFormatter.format(starts)}
              </time>
              <span className="mx-1.5" aria-hidden="true">
                –
              </span>
              <span className="sr-only"> até </span>
              <time dateTime={item.endsAt}>{timeFormatter.format(ends)}</time>
            </p>
            <span
              data-testid="match-card-price"
              className="score text-[22px] whitespace-nowrap"
            >
              {formatPrice(item)}
            </span>
          </div>

          <h3
            data-testid="match-card-name"
            className="font-display text-[26px] leading-[1.05] font-bold tracking-tight text-balance"
          >
            {item.name}
          </h3>

          <FillBar
            value={confirmed}
            max={item.totalCapacity}
            label={`${confirmed} de ${item.totalCapacity} confirmados`}
          />

          <div className="flex items-center justify-between gap-3">
            <p className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-1 text-sm text-muted-foreground">
              <span>{formatDay(starts)}</span>
              {item.distanceKm !== null && (
                <>
                  <span aria-hidden="true">·</span>
                  <span data-testid="match-card-distance">
                    {formatDistance(item.distanceKm)}
                  </span>
                </>
              )}
              {item.organizerRating && (
                <>
                  <span aria-hidden="true">·</span>
                  <span data-testid="match-card-rating">
                    <span aria-hidden="true">★</span>{" "}
                    {formatRatingSummary(item.organizerRating)}
                  </span>
                </>
              )}
            </p>
            <span
              aria-hidden="true"
              className="inline-flex h-10 shrink-0 items-center rounded-full bg-primary px-5 text-[15px] font-semibold text-primary-foreground transition-[filter] group-hover/card:brightness-110"
            >
              {full ? "Ver" : "Entrar"}
            </span>
          </div>
        </div>
      </Link>
    </article>
  );
}
