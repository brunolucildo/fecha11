using Fecha11.Modules.Users.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Users.Infrastructure;

/// <summary>
/// Configuração EF Core de <see cref="UserPreference"/> (spec 0005, fatia 2).
///
/// A FK para <see cref="UserProfile"/> é declarada AQUI, dentro do módulo
/// Users — não em <c>CrossModuleRelationships.cs</c> (achado do Advisor,
/// plano "Decisões e premissas"): <see cref="UserPreference"/> depende de
/// <see cref="UserProfile"/> (mesmo módulo), nunca diretamente de
/// <c>ApplicationUser</c>/<c>AspNetUsers</c> (módulo Identity), para não
/// reabrir a "única exceção justificada" de cascata cross-módulo que o ADR
/// 0008 e <c>CrossModuleRelationships.cs</c> descrevem para
/// <c>UserProfile → AspNetUsers</c>. A cascata efetiva continua idêntica pela
/// cadeia <c>AspNetUsers → UserProfiles → UserPreferences</c>.
///
/// Cada campo de lista é mapeado como <em>primitive collection</em> do EF
/// Core 10 (<c>PrimitiveCollection</c>), com
/// <c>.ElementType().HasConversion&lt;string&gt;()</c> — grava como
/// <c>text[]</c> (nomes do enum, ex. <c>{Futsal,Society}</c>), não
/// <c>integer[]</c> (frágil a reordenação do enum, ilegível em <c>psql</c>).
/// Todas as colunas de lista são <c>NOT NULL</c> com default <c>'{}'</c> —
/// vazio, nunca <c>null</c> (plano, "Armazenamento dos campos de lista").
/// </summary>
public sealed class UserPreferenceConfiguration : IEntityTypeConfiguration<UserPreference>
{
    public void Configure(EntityTypeBuilder<UserPreference> builder)
    {
        builder.ToTable("UserPreferences");

        builder.HasKey(preference => preference.Id);

        // Mesmo padrão de UserProfile: o valor de `Id` vem sempre de fora (o
        // mesmo Guid do UserProfile/ApplicationUser), nunca gerado pelo banco.
        builder.Property(preference => preference.Id).ValueGeneratedNever();

        builder.HasOne<UserProfile>()
            .WithOne()
            .HasForeignKey<UserPreference>(preference => preference.Id)
            .OnDelete(DeleteBehavior.Cascade);

        ConfigureEnumList(builder.PrimitiveCollection(preference => preference.PreferredSportCategories));
        ConfigureEnumList(builder.PrimitiveCollection(preference => preference.PreferredCompetitionLevels));
        ConfigureEnumList(builder.PrimitiveCollection(preference => preference.AvailableWeekdays));
        ConfigureEnumList(builder.PrimitiveCollection(preference => preference.PreferredTimesOfDay));

        builder.Property(preference => preference.MinPreferredAge);
        builder.Property(preference => preference.MaxPreferredAge);
        builder.Property(preference => preference.MaxDistanceKm);
    }

    /// <summary>
    /// Configura uma propriedade de lista de enum como primitive collection
    /// gravada como <c>text[]</c> (nomes do enum), <c>NOT NULL</c>, default
    /// <c>'{}'</c>.
    /// </summary>
    private static void ConfigureEnumList<TEnum>(PrimitiveCollectionBuilder<List<TEnum>> collection)
        where TEnum : struct, Enum
    {
        collection.ElementType().HasConversion<string>();
        collection.IsRequired().HasDefaultValueSql("'{}'");
    }
}
