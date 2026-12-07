/**
 * Bloco de localização da partida (spec 0009, R2,
 * `.plans/0009-match-details-plan.md`, Abordagem 6). `mode` é o ponto de
 * extensão da spec §9: só `"approximate"` existe hoje (bairro/cidade, sem
 * rua/CEP/coordenadas); o modo `"full"` (endereço após a confirmação da
 * vaga) é da spec 0010 e não é implementado aqui.
 */
export type MatchLocationMode = "approximate";

export function MatchLocation({
  mode,
  neighborhood,
  city,
  state,
}: {
  mode: MatchLocationMode;
  neighborhood: string;
  city: string;
  state: string;
}) {
  if (mode !== "approximate") {
    return null;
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
