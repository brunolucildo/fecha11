using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fecha11.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMatchLocationCoordinatesGistIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_MatchLocations_Coordinates",
                table: "MatchLocations",
                column: "Coordinates")
                .Annotation("Npgsql:IndexMethod", "gist");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MatchLocations_Coordinates",
                table: "MatchLocations");
        }
    }
}
