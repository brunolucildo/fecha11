using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fecha11.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddExternalConfirmedCount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_MatchOccurrences_ConfirmedCount",
                table: "MatchOccurrences");

            migrationBuilder.AddColumn<int>(
                name: "ExternalConfirmedCount",
                table: "MatchOccurrences",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "CK_MatchOccurrences_Capacity",
                table: "MatchOccurrences",
                sql: "\"ExternalConfirmedCount\" >= 0 AND \"ConfirmedCount\" >= 0 AND \"ConfirmedCount\" + \"ExternalConfirmedCount\" <= \"TotalCapacity\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_MatchOccurrences_Capacity",
                table: "MatchOccurrences");

            migrationBuilder.DropColumn(
                name: "ExternalConfirmedCount",
                table: "MatchOccurrences");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MatchOccurrences_ConfirmedCount",
                table: "MatchOccurrences",
                sql: "\"ConfirmedCount\" >= 0 AND \"ConfirmedCount\" <= \"TotalCapacity\"");
        }
    }
}
