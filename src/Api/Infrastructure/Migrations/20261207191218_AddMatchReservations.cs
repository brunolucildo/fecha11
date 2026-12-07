using System;
using Fecha11.Api.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fecha11.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMatchReservations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ConfirmedCount",
                table: "MatchOccurrences",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "MatchReservations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OccurrenceId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchReservations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatchReservations_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MatchReservations_MatchOccurrences_OccurrenceId",
                        column: x => x.OccurrenceId,
                        principalTable: "MatchOccurrences",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MatchReservations_OccurrenceId_Status",
                table: "MatchReservations",
                columns: new[] { "OccurrenceId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_MatchReservations_UserId_OccurrenceId_Active",
                table: "MatchReservations",
                columns: new[] { "UserId", "OccurrenceId" },
                unique: true,
                filter: "\"Status\" IN ('Pending', 'Confirmed')");

            // Backfill (spec 0010, R12), depois dos índices e antes do CHECK:
            // reserva Confirmed do organizador nas ocorrências existentes e
            // ConfirmedCount recalculado. SQL idempotente numa constante, para
            // os testes executarem o mesmo texto.
            migrationBuilder.Sql(MatchReservationBackfill.Sql);

            // CHECK por último: o backfill só deixa 0 <= ConfirmedCount <=
            // TotalCapacity em dados válidos (capacidade >= 1).
            migrationBuilder.AddCheckConstraint(
                name: "CK_MatchOccurrences_ConfirmedCount",
                table: "MatchOccurrences",
                sql: "\"ConfirmedCount\" >= 0 AND \"ConfirmedCount\" <= \"TotalCapacity\"");
        }

        /// <summary>
        /// ATENÇÃO: destrutivo depois de haver uso real. O rollback apaga todas
        /// as reservas (<c>DropTable</c>) e o contador; só com confirmação
        /// explícita do responsável (`RULES.md` §7). O <c>CHECK</c> sai antes
        /// da coluna que ele referencia.
        /// </summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_MatchOccurrences_ConfirmedCount",
                table: "MatchOccurrences");

            migrationBuilder.DropTable(
                name: "MatchReservations");

            migrationBuilder.DropColumn(
                name: "ConfirmedCount",
                table: "MatchOccurrences");
        }
    }
}
