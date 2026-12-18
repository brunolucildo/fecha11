using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fecha11.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMatchShareCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Coluna nula primeiro: as partidas existentes recebem o código no
            // bloco abaixo, só então vira NOT NULL e ganha o índice único.
            migrationBuilder.AddColumn<string>(
                name: "ShareCode",
                table: "Matches",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            // Índice temporário (não único) para a checagem de colisão abaixo não
            // varrer a tabela inteira a cada linha; removido logo após o preenchimento.
            migrationBuilder.CreateIndex(
                name: "IX_Matches_ShareCode_Backfill",
                table: "Matches",
                column: "ShareCode");

            // 8 símbolos do alfabeto de ShareCodeGenerator (sem 0 o 1 l i), cada um
            // sorteado de forma uniforme com random() (o código não é segredo);
            // repete a linha em caso de colisão.
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    alphabet constant text := 'abcdefghjkmnpqrstuvwxyz23456789';
                    match_row record;
                    candidate text;
                    i int;
                BEGIN
                    FOR match_row IN SELECT "Id" FROM "Matches" WHERE "ShareCode" IS NULL LOOP
                        LOOP
                            candidate := '';
                            FOR i IN 1..8 LOOP
                                candidate := candidate || substr(alphabet, floor(random() * 31)::int + 1, 1);
                            END LOOP;

                            EXIT WHEN NOT EXISTS (SELECT 1 FROM "Matches" WHERE "ShareCode" = candidate);
                        END LOOP;

                        UPDATE "Matches" SET "ShareCode" = candidate WHERE "Id" = match_row."Id";
                    END LOOP;
                END $$;
                """);

            migrationBuilder.DropIndex(
                name: "IX_Matches_ShareCode_Backfill",
                table: "Matches");

            migrationBuilder.AlterColumn<string>(
                name: "ShareCode",
                table: "Matches",
                type: "character varying(8)",
                maxLength: 8,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(8)",
                oldMaxLength: 8,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Matches_ShareCode",
                table: "Matches",
                column: "ShareCode",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Matches_ShareCode",
                table: "Matches");

            migrationBuilder.DropColumn(
                name: "ShareCode",
                table: "Matches");
        }
    }
}
