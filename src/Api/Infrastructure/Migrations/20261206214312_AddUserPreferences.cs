using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fecha11.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddUserPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "UserPreferences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PreferredSportCategories = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'"),
                    PreferredCompetitionLevels = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'"),
                    MinPreferredAge = table.Column<int>(type: "integer", nullable: true),
                    MaxPreferredAge = table.Column<int>(type: "integer", nullable: true),
                    MaxDistanceKm = table.Column<int>(type: "integer", nullable: true),
                    AvailableWeekdays = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'"),
                    PreferredTimesOfDay = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserPreferences", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserPreferences_UserProfiles_Id",
                        column: x => x.Id,
                        principalTable: "UserProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UserPreferences");
        }
    }
}
