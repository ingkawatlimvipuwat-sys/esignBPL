using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BplDocs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Stage3Electronic : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "stored_signatures",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    strokes_json = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    replaced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stored_signatures", x => x.id);
                    table.ForeignKey(
                        name: "fk_stored_signatures_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "workflow_revisions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    mode = table.Column<int>(type: "integer", nullable: false),
                    is_final = table.Column<bool>(type: "boolean", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_reason = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workflow_revisions", x => x.id);
                    table.ForeignKey(
                        name: "fk_workflow_revisions_document_versions_version_id",
                        column: x => x.version_id,
                        principalTable: "document_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_workflow_revisions_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_workflow_revisions_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "finalisation_jobs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    final_pdf_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    evidence_file_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_finalisation_jobs", x => x.id);
                    table.ForeignKey(
                        name: "fk_finalisation_jobs_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_finalisation_jobs_file_artifacts_evidence_file_id",
                        column: x => x.evidence_file_id,
                        principalTable: "file_artifacts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_finalisation_jobs_file_artifacts_final_pdf_file_id",
                        column: x => x.final_pdf_file_id,
                        principalTable: "file_artifacts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_finalisation_jobs_workflow_revisions_revision_id",
                        column: x => x.revision_id,
                        principalTable: "workflow_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "route_stages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    released_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_route_stages", x => x.id);
                    table.ForeignKey(
                        name: "fk_route_stages_workflow_revisions_revision_id",
                        column: x => x.revision_id,
                        principalTable: "workflow_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "signatory_assignments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stage_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    required = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    replaced_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    handed_over_from_id = table.Column<Guid>(type: "uuid", nullable: true),
                    change_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    field_page = table.Column<int>(type: "integer", nullable: true),
                    field_x = table.Column<double>(type: "double precision", nullable: true),
                    field_y = table.Column<double>(type: "double precision", nullable: true),
                    field_w = table.Column<double>(type: "double precision", nullable: true),
                    field_h = table.Column<double>(type: "double precision", nullable: true),
                    field_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_signatory_assignments", x => x.id);
                    table.CheckConstraint("ck_signatory_assignments_confirmed_has_field", "NOT field_confirmed OR field_page IS NOT NULL");
                    table.CheckConstraint("ck_signatory_assignments_field_complete", "num_nulls(field_page, field_x, field_y, field_w, field_h) IN (0, 5)");
                    table.CheckConstraint("ck_signatory_assignments_field_in_page", "field_page IS NULL OR (field_page >= 1 AND field_x >= 0 AND field_y >= 0 AND field_w > 0 AND field_h > 0 AND field_x + field_w <= 1 AND field_y + field_h <= 1)");
                    table.ForeignKey(
                        name: "fk_signatory_assignments_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_signatory_assignments_route_stages_stage_id",
                        column: x => x.stage_id,
                        principalTable: "route_stages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_signatory_assignments_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_signatory_assignments_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_signatory_assignments_workflow_revisions_revision_id",
                        column: x => x.revision_id,
                        principalTable: "workflow_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "signature_evidence",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    assignment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    signer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    signed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    base_pdf_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    manifest_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    auth_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    auth_method = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    intent_text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    intent_language = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    source = table.Column<int>(type: "integer", nullable: false),
                    strokes_json = table.Column<string>(type: "text", nullable: false),
                    strokes_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    previous_evidence_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    evidence_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_signature_evidence", x => x.id);
                    table.ForeignKey(
                        name: "fk_signature_evidence_document_versions_version_id",
                        column: x => x.version_id,
                        principalTable: "document_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_signature_evidence_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_signature_evidence_signatory_assignments_assignment_id",
                        column: x => x.assignment_id,
                        principalTable: "signatory_assignments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_signature_evidence_users_signer_id",
                        column: x => x.signer_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_signature_evidence_workflow_revisions_revision_id",
                        column: x => x.revision_id,
                        principalTable: "workflow_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_finalisation_jobs_document_id",
                table: "finalisation_jobs",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "ix_finalisation_jobs_evidence_file_id",
                table: "finalisation_jobs",
                column: "evidence_file_id");

            migrationBuilder.CreateIndex(
                name: "ix_finalisation_jobs_final_pdf_file_id",
                table: "finalisation_jobs",
                column: "final_pdf_file_id");

            migrationBuilder.CreateIndex(
                name: "ix_finalisation_jobs_revision_id",
                table: "finalisation_jobs",
                column: "revision_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_finalisation_jobs_status_next_attempt_at",
                table: "finalisation_jobs",
                columns: new[] { "status", "next_attempt_at" });

            migrationBuilder.CreateIndex(
                name: "ix_route_stages_revision_id",
                table: "route_stages",
                column: "revision_id");

            migrationBuilder.CreateIndex(
                name: "ix_signatory_assignments_created_by",
                table: "signatory_assignments",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_signatory_assignments_document_id_user_id",
                table: "signatory_assignments",
                columns: new[] { "document_id", "user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_signatory_assignments_stage_id",
                table: "signatory_assignments",
                column: "stage_id");

            migrationBuilder.CreateIndex(
                name: "ix_signatory_assignments_user_id",
                table: "signatory_assignments",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_signatory_assignments_active",
                table: "signatory_assignments",
                columns: new[] { "revision_id", "user_id" },
                unique: true,
                filter: "status IN (0, 1, 2, 6)");

            migrationBuilder.CreateIndex(
                name: "ix_signature_evidence_assignment_id",
                table: "signature_evidence",
                column: "assignment_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_signature_evidence_document_id_previous_evidence_sha256",
                table: "signature_evidence",
                columns: new[] { "document_id", "previous_evidence_sha256" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_signature_evidence_revision_id",
                table: "signature_evidence",
                column: "revision_id");

            migrationBuilder.CreateIndex(
                name: "ix_signature_evidence_signer_id_idempotency_key",
                table: "signature_evidence",
                columns: new[] { "signer_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_signature_evidence_version_id",
                table: "signature_evidence",
                column: "version_id");

            migrationBuilder.CreateIndex(
                name: "ux_stored_signatures_current",
                table: "stored_signatures",
                column: "user_id",
                unique: true,
                filter: "replaced_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_workflow_revisions_created_by",
                table: "workflow_revisions",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_workflow_revisions_document_id_number",
                table: "workflow_revisions",
                columns: new[] { "document_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workflow_revisions_version_id",
                table: "workflow_revisions",
                column: "version_id");

            migrationBuilder.CreateIndex(
                name: "ux_workflow_revisions_open",
                table: "workflow_revisions",
                column: "document_id",
                unique: true,
                filter: "closed_at IS NULL");

            // Signature records are append-only (handoff I6); reuses the Stage 2 guard function.
            migrationBuilder.Sql("""
                CREATE TRIGGER signature_evidence_no_update_delete BEFORE UPDATE OR DELETE ON signature_evidence
                  FOR EACH ROW EXECUTE FUNCTION stage2_block_mutation();
                CREATE TRIGGER signature_evidence_no_truncate BEFORE TRUNCATE ON signature_evidence
                  FOR EACH STATEMENT EXECUTE FUNCTION stage2_block_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS signature_evidence_no_truncate ON signature_evidence;
                DROP TRIGGER IF EXISTS signature_evidence_no_update_delete ON signature_evidence;
                """);

            migrationBuilder.DropTable(
                name: "finalisation_jobs");

            migrationBuilder.DropTable(
                name: "signature_evidence");

            migrationBuilder.DropTable(
                name: "stored_signatures");

            migrationBuilder.DropTable(
                name: "signatory_assignments");

            migrationBuilder.DropTable(
                name: "route_stages");

            migrationBuilder.DropTable(
                name: "workflow_revisions");
        }
    }
}
