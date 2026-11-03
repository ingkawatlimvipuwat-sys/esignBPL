using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BplDocs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ActiveFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_active",
                table: "document_types",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_active",
                table: "departments",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_active",
                table: "document_types");

            migrationBuilder.DropColumn(
                name: "is_active",
                table: "departments");
        }
    }
}
