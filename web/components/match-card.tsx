import Image from "next/image";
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

function formatPrice(item: MatchListItem): string {
  if (item.isFree) {
    return "Gratuito";
  }

  return currencyFormatter.format(item.pricePerParticipant ?? 0);
}

/**
 * Card de partida da listagem (`/explorar`). Só os campos cobertos por R4 —
 * sem bairro/cidade/distância nem botão de ação ("Entrar"): a tela de
 * detalhes para a qual esse botão apontaria ainda não existe (0009), e um
 * link morto seria pior do que nenhum link (ver "Não-objetivos" do plano).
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
      className="flex flex-col overflow-hidden rounded-lg border border-border bg-card text-card-foreground"
    >
      <Image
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
        </div>

        <h3
          data-testid="match-card-name"
          className="font-display text-lg font-semibold uppercase tracking-tight"
        >
          {item.name}
        </h3>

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
    </article>
  );
}
