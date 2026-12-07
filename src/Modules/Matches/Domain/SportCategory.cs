namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// Categoria esportiva (dado de referência seedado — R1, spec 0006). Chave
/// primária <c>string</c> (slug estável, PascalCase, sem acento), não
/// <c>Guid</c>/<c>int</c> autogerado: o front popula o <c>select</c> do
/// formulário de criação com um array <c>const</c> local, sem precisar de um
/// endpoint de consulta. Mesma grafia do enum local
/// <c>Fecha11.Modules.Users.Domain.SportCategory</c> da spec 0005
/// (<c>Futsal</c>, <c>Society</c>, <c>Campo</c>), para não exigir
/// transformação de texto numa reconciliação futura entre os dois conceitos.
/// </summary>
public sealed class SportCategory
{
    public required string Id { get; set; }

    public required string Name { get; set; }
}
