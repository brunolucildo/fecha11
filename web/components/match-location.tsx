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

export function MatchLocation(props: MatchLocationProps) {
  const { neighborhood, city, state } = props;

  if (props.mode === "full") {
    return (
      <p
        data-testid="match-details-location"
        className="text-sm leading-relaxed text-muted-foreground"
      >
        <strong className="font-semibold text-foreground">
          Endereço: {props.address.street}, {neighborhood}, {city}/{state}.
        </strong>{" "}
        <span data-testid="match-details-zipcode">
          CEP {props.address.zipCode}
        </span>
      </p>
    );
  }

  return (
    <p
      data-testid="match-details-location"
      className="text-sm leading-relaxed text-muted-foreground"
    >
      <strong className="font-semibold text-foreground">
        Local aproximado: {neighborhood}, {city}/{state}.
      </strong>{" "}
      O endereço completo aparece quando sua vaga for confirmada.
    </p>
  );
}
