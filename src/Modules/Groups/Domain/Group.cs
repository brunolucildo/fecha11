namespace Fecha11.Modules.Groups.Domain;

/// <summary>Grupo ("turma") de amigos (spec 0024). Quem criou é o único que convida, remove e exclui.</summary>
public sealed class Group
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    /// <summary>FK lógica para <c>AspNetUsers.Id</c>, declarada só no host (<c>CrossModuleRelationships</c>).</summary>
    public Guid CreatorId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public enum GroupMemberRole
{
    Member = 0,
    Creator = 1,
}

public enum GroupMemberStatus
{
    /// <summary>Convite pendente: ainda não é membro e não enxerga o grupo.</summary>
    Invited = 0,
    Member = 1,
}

/// <summary>Associação de um usuário a um grupo, já membro ou só convidado.</summary>
public sealed class GroupMember
{
    /// <summary>Id opaco exposto na API no lugar do <c>userId</c> (nunca vaza o id do usuário).</summary>
    public Guid Id { get; set; }

    public Guid GroupId { get; set; }

    /// <summary>FK lógica para <c>AspNetUsers.Id</c>, declarada só no host.</summary>
    public Guid UserId { get; set; }

    public GroupMemberRole Role { get; set; }

    public GroupMemberStatus Status { get; set; }

    public DateTimeOffset InvitedAt { get; set; }

    public DateTimeOffset? JoinedAt { get; set; }
}
