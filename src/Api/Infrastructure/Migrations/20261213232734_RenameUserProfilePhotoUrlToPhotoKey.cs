using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fecha11.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RenameUserProfilePhotoUrlToPhotoKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Renomeia (os dados atuais são todos null: a coluna nunca teve upload) e limita o tamanho:
            // guarda a chave do objeto (`avatars/{guid:N}.jpg`), não mais a URL.
            migrationBuilder.RenameColumn(
                name: "PhotoUrl",
                table: "UserProfiles",
                newName: "PhotoKey");

            migrationBuilder.AlterColumn<string>(
                name: "PhotoKey",
                table: "UserProfiles",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "PhotoKey",
                table: "UserProfiles",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.RenameColumn(
                name: "PhotoKey",
                table: "UserProfiles",
                newName: "PhotoUrl");
        }
    }
}
