using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fecha11.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RemoveGooglePlaceCover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A foto do Google Places saiu do produto (ADR 0039): as capas "GooglePlace" viram a capa padrão.
            migrationBuilder.Sql("UPDATE \"Matches\" SET \"CoverImageSource\" = 'None', \"CoverPlaceId\" = NULL WHERE \"CoverImageSource\" = 'GooglePlace';");

            migrationBuilder.DropColumn(
                name: "CoverPlaceId",
                table: "Matches");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Recria a coluna vazia: os identificadores de local e a origem "GooglePlace" não são recuperáveis.
            migrationBuilder.AddColumn<string>(
                name: "CoverPlaceId",
                table: "Matches",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);
        }
    }
}
