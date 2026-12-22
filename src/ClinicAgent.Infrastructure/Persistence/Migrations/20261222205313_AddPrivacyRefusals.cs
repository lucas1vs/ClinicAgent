using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicAgent.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPrivacyRefusals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "IdentityUnclearNotifiedAt",
                table: "Conversations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PrivacyRefusals",
                columns: table => new
                {
                    PrivacyRefusalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RefusedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ClinicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PatientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PrivacyNoticeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NoticeContentHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    DeclarantPatientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeclarantContactId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Relationship = table.Column<int>(type: "int", nullable: false),
                    Channel = table.Column<int>(type: "int", nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NoticeMessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EvidenceMessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EvidenceExternalMessageId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    EvidenceText = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    EvidenceFingerprint = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivacyRefusals", x => x.PrivacyRefusalId);
                    table.ForeignKey(
                        name: "FK_PrivacyRefusals_Clinics_ClinicId",
                        column: x => x.ClinicId,
                        principalTable: "Clinics",
                        principalColumn: "ClinicId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivacyRefusals_Contacts_DeclarantContactId",
                        column: x => x.DeclarantContactId,
                        principalTable: "Contacts",
                        principalColumn: "ContactId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivacyRefusals_Patients_DeclarantPatientId",
                        column: x => x.DeclarantPatientId,
                        principalTable: "Patients",
                        principalColumn: "PatientId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivacyRefusals_Patients_PatientId",
                        column: x => x.PatientId,
                        principalTable: "Patients",
                        principalColumn: "PatientId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivacyRefusals_PrivacyNotices_PrivacyNoticeId",
                        column: x => x.PrivacyNoticeId,
                        principalTable: "PrivacyNotices",
                        principalColumn: "PrivacyNoticeId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyRefusals_ClinicId",
                table: "PrivacyRefusals",
                column: "ClinicId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyRefusals_DeclarantContactId",
                table: "PrivacyRefusals",
                column: "DeclarantContactId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyRefusals_DeclarantPatientId",
                table: "PrivacyRefusals",
                column: "DeclarantPatientId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyRefusals_EvidenceMessageId",
                table: "PrivacyRefusals",
                column: "EvidenceMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyRefusals_PatientId_EvidenceMessageId",
                table: "PrivacyRefusals",
                columns: new[] { "PatientId", "EvidenceMessageId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyRefusals_PrivacyNoticeId",
                table: "PrivacyRefusals",
                column: "PrivacyNoticeId");

            // Leva para o histórico as recusas gravadas até aqui na própria solicitação, com a evidência que ainda
            // existe na conversa. Até esta versão o único canal era o chat de demonstração (Channel = 1).
            migrationBuilder.Sql("""
                EXEC(N'
                INSERT INTO PrivacyRefusals (
                    PrivacyRefusalId, RefusedAt, ClinicId, PatientId, PrivacyNoticeId, NoticeContentHash,
                    DeclarantPatientId, DeclarantContactId, Relationship, Channel, RecordedAt, ConversationId,
                    NoticeMessageId, EvidenceMessageId, EvidenceExternalMessageId, EvidenceText, EvidenceFingerprint)
                SELECT
                    NEWID(), r.RefusedAt, r.ClinicId, r.PatientId, r.PrivacyNoticeId, n.ContentHash,
                    r.DeclarantPatientId, c.ContactId, COALESCE(g.Relationship, 0), 1, r.RefusedAt, r.ConversationId,
                    p.MessageId, m.MessageId, m.ExternalMessageId, LEFT(m.Content, 200), m.ContentFingerprint
                FROM PrivacyConsentRequests r
                INNER JOIN PrivacyNotices n ON n.PrivacyNoticeId = r.PrivacyNoticeId
                INNER JOIN ConversationMessages m ON m.MessageId = r.RefusalMessageId
                INNER JOIN Conversations c ON c.ConversationId = m.ConversationId
                CROSS APPLY (
                    SELECT TOP 1 a.MessageId FROM ConversationMessages a
                    WHERE a.ConversationId = m.ConversationId AND a.Sequence < m.Sequence AND a.Role = 1
                    ORDER BY a.Sequence DESC) p
                LEFT JOIN PatientGuardianships g
                    ON g.DependentPatientId = r.PatientId AND g.GuardianPatientId = r.DeclarantPatientId;')
                """);

            migrationBuilder.DropIndex(
                name: "IX_PrivacyConsentRequests_RefusalMessageId",
                table: "PrivacyConsentRequests");

            migrationBuilder.DropColumn(
                name: "RefusalMessageId",
                table: "PrivacyConsentRequests");

            migrationBuilder.DropColumn(
                name: "RefusedAt",
                table: "PrivacyConsentRequests");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PrivacyRefusals");

            migrationBuilder.DropColumn(
                name: "IdentityUnclearNotifiedAt",
                table: "Conversations");

            migrationBuilder.AddColumn<Guid>(
                name: "RefusalMessageId",
                table: "PrivacyConsentRequests",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RefusedAt",
                table: "PrivacyConsentRequests",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyConsentRequests_RefusalMessageId",
                table: "PrivacyConsentRequests",
                column: "RefusalMessageId");
        }
    }
}
