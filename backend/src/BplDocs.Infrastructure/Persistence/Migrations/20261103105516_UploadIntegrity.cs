using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BplDocs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UploadIntegrity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "result_version_id",
                table: "idempotency_records",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_documents_creator_id",
                table: "documents",
                column: "creator_id");

            migrationBuilder.CreateIndex(
                name: "ix_documents_owner_id",
                table: "documents",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_documents_type_id",
                table: "documents",
                column: "type_id");

            migrationBuilder.AddForeignKey(
                name: "fk_document_page_texts_file_artifacts_file_id",
                table: "document_page_texts",
                column: "file_id",
                principalTable: "file_artifacts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_documents_departments_department_id",
                table: "documents",
                column: "department_id",
                principalTable: "departments",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_documents_document_types_type_id",
                table: "documents",
                column: "type_id",
                principalTable: "document_types",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_documents_users_creator_id",
                table: "documents",
                column: "creator_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_documents_users_owner_id",
                table: "documents",
                column: "owner_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                CREATE FUNCTION document_versions_block_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION 'document_versions rows are immutable'; END $$;
                CREATE TRIGGER document_versions_immutable BEFORE UPDATE OR DELETE ON document_versions
                  FOR EACH ROW EXECUTE FUNCTION document_versions_block_mutation();

                CREATE FUNCTION file_artifacts_guard() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'file_artifacts rows cannot be deleted';
                  END IF;
                  IF (OLD.storage_key, OLD.sha256, OLD.size_bytes, OLD.version_id, OLD.role, OLD.original_filename)
                     IS DISTINCT FROM (NEW.storage_key, NEW.sha256, NEW.size_bytes, NEW.version_id, NEW.role, NEW.original_filename) THEN
                    RAISE EXCEPTION 'file_artifacts identity columns are immutable';
                  END IF;
                  RETURN NEW;
                END $$;
                CREATE TRIGGER file_artifacts_guard_trg BEFORE UPDATE OR DELETE ON file_artifacts
                  FOR EACH ROW EXECUTE FUNCTION file_artifacts_guard();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS file_artifacts_guard_trg ON file_artifacts;
                DROP FUNCTION IF EXISTS file_artifacts_guard();
                DROP TRIGGER IF EXISTS document_versions_immutable ON document_versions;
                DROP FUNCTION IF EXISTS document_versions_block_mutation();
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_document_page_texts_file_artifacts_file_id",
                table: "document_page_texts");

            migrationBuilder.DropForeignKey(
                name: "fk_documents_departments_department_id",
                table: "documents");

            migrationBuilder.DropForeignKey(
                name: "fk_documents_document_types_type_id",
                table: "documents");

            migrationBuilder.DropForeignKey(
                name: "fk_documents_users_creator_id",
                table: "documents");

            migrationBuilder.DropForeignKey(
                name: "fk_documents_users_owner_id",
                table: "documents");

            migrationBuilder.DropIndex(
                name: "ix_documents_creator_id",
                table: "documents");

            migrationBuilder.DropIndex(
                name: "ix_documents_owner_id",
                table: "documents");

            migrationBuilder.DropIndex(
                name: "ix_documents_type_id",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "result_version_id",
                table: "idempotency_records");
        }
    }
}
