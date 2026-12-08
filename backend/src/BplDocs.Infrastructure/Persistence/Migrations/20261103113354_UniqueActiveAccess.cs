using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BplDocs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UniqueActiveAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ux_exclusion_requests_pending",
                table: "exclusion_requests",
                columns: new[] { "document_id", "target_user_id" },
                unique: true,
                filter: "status = 0");

            migrationBuilder.CreateIndex(
                name: "ux_access_entries_active",
                table: "access_entries",
                columns: new[] { "document_id", "principal_kind", "principal_id", "effect" },
                unique: true,
                filter: "revoked_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_exclusion_requests_pending",
                table: "exclusion_requests");

            migrationBuilder.DropIndex(
                name: "ux_access_entries_active",
                table: "access_entries");
        }
    }
}
