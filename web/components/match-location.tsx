import { MapPin } from "lucide-react";

/**
 * Bloco de localização da partida (spec 0009 R2; spec 0010 R10). `"approximate"`
 * mostra bairro/cidade (sem rua/CEP/coordenadas); `"full"` mostra o endereço
 * completo e só é usado quando a API devolveu `address` (reserva confirmada
 * ou organizador). Coordenadas nunca chegam ao front.
 */
export type MatchLocationAddress = { street: string; zipCode: string };

type MatchLocationProps = {
  neighborhood: string;
  city: string;
  state: string;
} & ({ mode: "approximate" } | { mode: "full"; address: MatchLocationAddress });

function PinBadge() {
  return (
    <span
      aria-hidden="true"
      className="flex size-9 shrink-0 items-center justify-center rounded-full bg-muted text-muted-foreground"
    >
      <MapPin className="size-[18px]" />
    </span>
  );
}

export function MatchLocation(props: MatchLocationProps) {
  const { neighborhood, city, state } = props;

  if (props.mode === "full") {
    const { street, zipCode } = props.address;
    // Rota por endereço (texto), nunca por coordenada: o front não as recebe.
    const routeUrl = `https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(
      `${street}, ${neighborhood}, ${city} - ${state}, ${zipCode}`,
    )}`;
    return (
      <div className="flex items-start gap-3 rounded-xl border border-border bg-card p-4">
        <PinBadge />
        <div className="flex min-w-0 flex-col gap-1.5">
          <p
            data-testid="match-details-location"
            className="text-[13px] leading-relaxed text-muted-foreground"
          >
            <strong className="font-semibold text-foreground">
              Endereço: {street}, {neighborhood}, {city}/{state}.
            </strong>{" "}
            <span data-testid="match-details-zipcode">CEP {zipCode}</span>
          </p>
          <a
            href={routeUrl}
            target="_blank"
            rel="noopener noreferrer"
            className="inline-flex min-h-11 items-center self-start rounded-md text-[13px] font-semibold text-primary underline-offset-4 outline-none hover:underline focus-visible:ring-3 focus-visible:ring-ring/50"
          >
            Ver rota
          </a>
        </div>
      </div>
    );
  }

  return (
    <div className="flex items-start gap-3 rounded-xl border border-border bg-card p-4">
      <PinBadge />
      <p
        data-testid="match-details-location"
        className="text-[13px] leading-relaxed text-muted-foreground"
      >
        <strong className="font-semibold text-foreground">
          Local aproximado: {neighborhood}, {city}/{state}.
        </strong>{" "}
        O endereço completo aparece quando sua vaga for confirmada.
      </p>
    </div>
  );
}
