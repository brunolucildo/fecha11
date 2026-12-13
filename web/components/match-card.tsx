import Link from "next/link";
import { CoverImage } from "@/components/cover-image";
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

const dateTimeFormatter = new Intl.DateTimeFormat("pt-BR", {
  day: "2-digit",
  month: "2-digit",
  hour: "2-digit",
  minute: "2-digit",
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

/**
 * Card de partida da listagem (`/explorar`). Campos de 0007 (R4) + distância
 * (0008, `distanceKm`, só exibida quando a busca tem localização de
 * referência conhecida). Desde a spec 0009 o conteúdo inteiro do card é um `Link` para
 * `/matches/{matchId}?occurrenceId={occurrenceId}` (tela de detalhes) — sem nenhum elemento interativo
 * aninhado dentro do link.
 */
export function MatchCard({ item }: { item: MatchListItem }) {
  const sportCategoryLabel =
    SPORT_CATEGORY_LABELS[item.sportCategoryId] ?? item.sportCategoryId;
  const competitionLevelLabel =
    COMPETITION_LEVEL_LABELS[item.competitionLevelId] ??
    item.competitionLevelId;

  return (
    <article
      data-testid={`match-card-${item.occurrenceId}`}
      className="overflow-hidden rounded-lg border border-border bg-card text-card-foreground transition-colors hover:bg-muted"
    >
      <Link
        href={`/matches/${item.matchId}?occurrenceId=${item.occurrenceId}`}
        className="flex flex-col outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
      >
        <CoverImage
          src={item.coverImageUrl}
          alt={item.name}
          width={640}
          height={240}
          data-testid="match-card-cover"
          className="h-32 w-full object-cover"
        />

        <div className="flex flex-col gap-2 p-4">
          <div className="flex flex-wrap items-center gap-2 text-sm font-medium text-muted-foreground">
            <span data-testid="match-card-category">{sportCategoryLabel}</span>
            <span aria-hidden="true">·</span>
            <span data-testid="match-card-level">{competitionLevelLabel}</span>
            {item.distanceKm !== null && (
              <>
                <span aria-hidden="true">·</span>
                <span data-testid="match-card-distance">
                  {formatDistance(item.distanceKm)}
                </span>
              </>
            )}
          </div>

          <h3
            data-testid="match-card-name"
            className="font-display text-lg font-semibold uppercase tracking-tight"
          >
            {item.name}
          </h3>

          {item.isFeatured && (
            <p
              data-testid="match-card-featured"
              className="text-sm font-semibold uppercase tracking-wide text-primary"
            >
              Destaque
            </p>
          )}

          {item.fromMyGroups && (
            <p
              data-testid="match-card-from-my-groups"
              className="text-sm font-medium text-primary"
            >
              Da sua turma
            </p>
          )}

          {item.organizerRating && (
            <p
              data-testid="match-card-rating"
              className="text-sm text-muted-foreground"
            >
              <span aria-hidden="true">★</span>{" "}
              {formatRatingSummary(item.organizerRating)}
            </p>
          )}

          <p
            data-testid="match-card-datetime"
            className="text-sm text-muted-foreground"
          >
            {dateTimeFormatter.format(new Date(item.startsAt))}
          </p>

          <div className="flex items-center justify-between pt-1">
            <span
              data-testid="match-card-price"
              className="text-base font-semibold"
            >
              {formatPrice(item)}
            </span>
            <span
              data-testid="match-card-vagas"
              className="rounded-full bg-muted px-3 py-1 text-xs font-semibold text-muted-foreground"
            >
              {item.availableSlots} vagas
            </span>
          </div>
        </div>
      </Link>
    </article>
  );
}
