using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicAgent.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPrivacyNoticesAndAcceptances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PatientGuardianships",
                columns: table => new
                {
                    PatientGuardianshipId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DependentPatientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GuardianPatientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Relationship = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PatientGuardianships", x => x.PatientGuardianshipId);
                    table.ForeignKey(
                        name: "FK_PatientGuardianships_Patients_DependentPatientId",
                        column: x => x.DependentPatientId,
                        principalTable: "Patients",
                        principalColumn: "PatientId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PatientGuardianships_Patients_GuardianPatientId",
                        column: x => x.GuardianPatientId,
                        principalTable: "Patients",
                        principalColumn: "PatientId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PrivacyNotices",
                columns: table => new
                {
                    PrivacyNoticeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClinicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    Content = table.Column<string>(type: "nvarchar(2800)", maxLength: 2800, nullable: false),
                    ContentHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PublishedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupersededAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivacyNotices", x => x.PrivacyNoticeId);
                    table.ForeignKey(
                        name: "FK_PrivacyNotices_Clinics_ClinicId",
                        column: x => x.ClinicId,
                        principalTable: "Clinics",
                        principalColumn: "ClinicId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PrivacyAcceptances",
                columns: table => new
                {
                    PrivacyAcceptanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClinicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PatientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PrivacyNoticeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NoticeContentHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    DeclarantPatientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeclarantContactId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Relationship = table.Column<int>(type: "int", nullable: false),
                    Channel = table.Column<int>(type: "int", nullable: false),
                    AcceptedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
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
                    table.PrimaryKey("PK_PrivacyAcceptances", x => x.PrivacyAcceptanceId);
                    table.ForeignKey(
                        name: "FK_PrivacyAcceptances_Clinics_ClinicId",
                        column: x => x.ClinicId,
                        principalTable: "Clinics",
                        principalColumn: "ClinicId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivacyAcceptances_Contacts_DeclarantContactId",
                        column: x => x.DeclarantContactId,
                        principalTable: "Contacts",
                        principalColumn: "ContactId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivacyAcceptances_Patients_DeclarantPatientId",
                        column: x => x.DeclarantPatientId,
                        principalTable: "Patients",
                        principalColumn: "PatientId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivacyAcceptances_Patients_PatientId",
                        column: x => x.PatientId,
                        principalTable: "Patients",
                        principalColumn: "PatientId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivacyAcceptances_PrivacyNotices_PrivacyNoticeId",
                        column: x => x.PrivacyNoticeId,
                        principalTable: "PrivacyNotices",
                        principalColumn: "PrivacyNoticeId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PrivacyConsentRequests",
                columns: table => new
                {
                    PrivacyConsentRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClinicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PatientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PrivacyNoticeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeclarantPatientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NoticeMessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PromptMessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    PresentedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RefusedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RefusalMessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivacyConsentRequests", x => x.PrivacyConsentRequestId);
                    table.ForeignKey(
                        name: "FK_PrivacyConsentRequests_Clinics_ClinicId",
                        column: x => x.ClinicId,
                        principalTable: "Clinics",
                        principalColumn: "ClinicId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivacyConsentRequests_Patients_DeclarantPatientId",
                        column: x => x.DeclarantPatientId,
                        principalTable: "Patients",
                        principalColumn: "PatientId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivacyConsentRequests_Patients_PatientId",
                        column: x => x.PatientId,
                        principalTable: "Patients",
                        principalColumn: "PatientId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivacyConsentRequests_PrivacyNotices_PrivacyNoticeId",
                        column: x => x.PrivacyNoticeId,
                        principalTable: "PrivacyNotices",
                        principalColumn: "PrivacyNoticeId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PatientGuardianships_DependentPatientId",
                table: "PatientGuardianships",
                column: "DependentPatientId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PatientGuardianships_GuardianPatientId",
                table: "PatientGuardianships",
                column: "GuardianPatientId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyAcceptances_ClinicId",
                table: "PrivacyAcceptances",
                column: "ClinicId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyAcceptances_DeclarantContactId",
                table: "PrivacyAcceptances",
                column: "DeclarantContactId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyAcceptances_DeclarantPatientId",
                table: "PrivacyAcceptances",
                column: "DeclarantPatientId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyAcceptances_EvidenceMessageId",
                table: "PrivacyAcceptances",
                column: "EvidenceMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyAcceptances_PatientId_PrivacyNoticeId",
                table: "PrivacyAcceptances",
                columns: new[] { "PatientId", "PrivacyNoticeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyAcceptances_PrivacyNoticeId",
                table: "PrivacyAcceptances",
                column: "PrivacyNoticeId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyConsentRequests_ClinicId",
                table: "PrivacyConsentRequests",
                column: "ClinicId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyConsentRequests_DeclarantPatientId",
                table: "PrivacyConsentRequests",
                column: "DeclarantPatientId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyConsentRequests_PatientId_PrivacyNoticeId",
                table: "PrivacyConsentRequests",
                columns: new[] { "PatientId", "PrivacyNoticeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyConsentRequests_PrivacyNoticeId",
                table: "PrivacyConsentRequests",
                column: "PrivacyNoticeId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyConsentRequests_RefusalMessageId",
                table: "PrivacyConsentRequests",
                column: "RefusalMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyNotices_ClinicId",
                table: "PrivacyNotices",
                column: "ClinicId",
                unique: true,
                filter: "[SupersededAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyNotices_ClinicId_Version",
                table: "PrivacyNotices",
                columns: new[] { "ClinicId", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PatientGuardianships");

            migrationBuilder.DropTable(
                name: "PrivacyAcceptances");

            migrationBuilder.DropTable(
                name: "PrivacyConsentRequests");

            migrationBuilder.DropTable(
                name: "PrivacyNotices");
        }
    }
}
