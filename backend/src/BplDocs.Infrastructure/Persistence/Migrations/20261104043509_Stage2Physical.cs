using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BplDocs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Stage2Physical : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "current_custodian",
                table: "documents",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "current_paper_location",
                table: "documents",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "verification_state",
                table: "documents",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "custody_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    custodian = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    source = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_custody_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_custody_events_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_custody_events_users_recorded_by",
                        column: x => x.recorded_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "expected_signatories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order = table.Column<int>(type: "integer", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    external_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    external_organisation = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    position = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    removed_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_expected_signatories", x => x.id);
                    table.CheckConstraint("ck_expected_signatories_person_xor_name", "(user_id IS NOT NULL) <> (external_name IS NOT NULL AND btrim(external_name) <> '')");
                    table.ForeignKey(
                        name: "fk_expected_signatories_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_expected_signatories_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "import_facts",
                columns: table => new
                {
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    signatories_unknown = table.Column<bool>(type: "boolean", nullable: false),
                    stated_signatories = table.Column<List<string>>(type: "text[]", nullable: false),
                    signing_date = table.Column<DateOnly>(type: "date", nullable: true),
                    signing_date_unknown = table.Column<bool>(type: "boolean", nullable: false),
                    custodian = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_import_facts", x => x.document_id);
                    table.CheckConstraint("ck_import_facts_date_xor_unknown", "(signing_date IS NULL) = signing_date_unknown");
                    table.CheckConstraint("ck_import_facts_signatories_unknown_empty", "NOT (signatories_unknown AND cardinality(stated_signatories) > 0)");
                    table.ForeignKey(
                        name: "fk_import_facts_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "physical_submissions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scan_file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_physical_submissions", x => x.id);
                    table.ForeignKey(
                        name: "fk_physical_submissions_document_versions_version_id",
                        column: x => x.version_id,
                        principalTable: "document_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_physical_submissions_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_physical_submissions_file_artifacts_scan_file_id",
                        column: x => x.scan_file_id,
                        principalTable: "file_artifacts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_physical_submissions_users_submitted_by",
                        column: x => x.submitted_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "physical_verifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    submission_id = table.Column<Guid>(type: "uuid", nullable: true),
                    checker_id = table.Column<Guid>(type: "uuid", nullable: false),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<int>(type: "integer", nullable: false),
                    checks_json = table.Column<string>(type: "jsonb", nullable: false),
                    signatories_json = table.Column<string>(type: "jsonb", nullable: false),
                    custodian = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    verified_by_uploader = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_physical_verifications", x => x.id);
                    table.ForeignKey(
                        name: "fk_physical_verifications_document_versions_version_id",
                        column: x => x.version_id,
                        principalTable: "document_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_physical_verifications_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_physical_verifications_physical_submissions_submission_id",
                        column: x => x.submission_id,
                        principalTable: "physical_submissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_physical_verifications_users_checker_id",
                        column: x => x.checker_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_custody_events_document_id",
                table: "custody_events",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "ix_custody_events_recorded_by",
                table: "custody_events",
                column: "recorded_by");

            migrationBuilder.CreateIndex(
                name: "ix_expected_signatories_document_id",
                table: "expected_signatories",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "ix_expected_signatories_user_id",
                table: "expected_signatories",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_physical_submissions_document_id",
                table: "physical_submissions",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "ix_physical_submissions_scan_file_id",
                table: "physical_submissions",
                column: "scan_file_id");

            migrationBuilder.CreateIndex(
                name: "ix_physical_submissions_submitted_by_idempotency_key",
                table: "physical_submissions",
                columns: new[] { "submitted_by", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_physical_submissions_version_id",
                table: "physical_submissions",
                column: "version_id");

            migrationBuilder.CreateIndex(
                name: "ix_physical_verifications_checker_id",
                table: "physical_verifications",
                column: "checker_id");

            migrationBuilder.CreateIndex(
                name: "ix_physical_verifications_document_id",
                table: "physical_verifications",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "ix_physical_verifications_submission_id",
                table: "physical_verifications",
                column: "submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_physical_verifications_version_id",
                table: "physical_verifications",
                column: "version_id");

            // Verification and custody history are append-only, like audit_events.
            migrationBuilder.Sql("""
                CREATE FUNCTION stage2_block_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION '% is append-only', TG_TABLE_NAME; END $$;
                CREATE TRIGGER physical_verifications_no_update_delete BEFORE UPDATE OR DELETE ON physical_verifications
                  FOR EACH ROW EXECUTE FUNCTION stage2_block_mutation();
                CREATE TRIGGER physical_verifications_no_truncate BEFORE TRUNCATE ON physical_verifications
                  FOR EACH STATEMENT EXECUTE FUNCTION stage2_block_mutation();
                CREATE TRIGGER custody_events_no_update_delete BEFORE UPDATE OR DELETE ON custody_events
                  FOR EACH ROW EXECUTE FUNCTION stage2_block_mutation();
                CREATE TRIGGER custody_events_no_truncate BEFORE TRUNCATE ON custody_events
                  FOR EACH STATEMENT EXECUTE FUNCTION stage2_block_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS custody_events_no_truncate ON custody_events;
                DROP TRIGGER IF EXISTS custody_events_no_update_delete ON custody_events;
                DROP TRIGGER IF EXISTS physical_verifications_no_truncate ON physical_verifications;
                DROP TRIGGER IF EXISTS physical_verifications_no_update_delete ON physical_verifications;
                DROP FUNCTION IF EXISTS stage2_block_mutation();
                """);

            migrationBuilder.DropTable(
                name: "custody_events");

            migrationBuilder.DropTable(
                name: "expected_signatories");

            migrationBuilder.DropTable(
                name: "import_facts");

            migrationBuilder.DropTable(
                name: "physical_verifications");

            migrationBuilder.DropTable(
                name: "physical_submissions");

            migrationBuilder.DropColumn(
                name: "current_custodian",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "current_paper_location",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "verification_state",
                table: "documents");
        }
    }
}
