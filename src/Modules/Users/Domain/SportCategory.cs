namespace Fecha11.Modules.Users.Domain;

/// <summary>
/// Categoria esportiva preferida (spec 0005, fatia 2 — "Preferências
/// esportivas", R4). Enum <strong>local ao módulo Users</strong> — não é a
/// futura entidade <c>SportCategory</c> do módulo Matches (spec 0006, ainda
/// não criada). Nenhum módulo pode referenciar a entidade de outro (ADR
/// 0003/0007); a reconciliação entre os dois conceitos fica para quando a
/// spec 0006/0008 precisar dela (plano, "Decisões e premissas").
/// </summary>
public enum SportCategory
{
    Futsal,
    Society,
    Campo,
}
