using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fecha11.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPlacesCallBudgetAndPlaceImageUsed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "PlaceImageUsed",
                table: "Matches",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "PlacesApiUsages",
                columns: table => new
                {
                    Period = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Calls = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlacesApiUsages", x => new { x.Period, x.Kind });
                });

            // Quem já está com a foto do Google como capa já usou o direito (uma vez por partida).
            migrationBuilder.Sql("UPDATE \"Matches\" SET \"PlaceImageUsed\" = TRUE WHERE \"CoverImageSource\" = 'GooglePlace';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlacesApiUsages");

            migrationBuilder.DropColumn(
                name: "PlaceImageUsed",
                table: "Matches");
        }
    }
}
