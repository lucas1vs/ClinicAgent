using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicAgent.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Só dados. A migration anterior ligou cada paciente a uma clínica: a da consulta mais recente. Quem
    /// tinha consultas em outra clínica sumia para ela, junto com o cadastro necessário para atender.
    /// Aqui essa outra clínica ganha o próprio cadastro do paciente, e as consultas dela passam a apontar
    /// para ele. Nenhum cadastro ou consulta é apagado. Pode rodar de novo sem efeito.
    /// </summary>
    public partial class SplitPatientsSharedByClinics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // EXEC: num script único, o SQL Server recusaria a coluna criada pela migration anterior.
            migrationBuilder.Sql("""
                EXEC(N'
                SELECT x.PatientId AS OldPatientId, x.ClinicId, x.CpfHmac,
                       CAST(NULL AS uniqueidentifier) AS NewPatientId, CAST(0 AS bit) AS IsCopy
                INTO #Split
                FROM (
                    SELECT DISTINCT p.PatientId, p.CpfHmac, pr.ClinicId
                    FROM Appointments a
                    INNER JOIN Professionals pr ON pr.ProfessionalId = a.ProfessionalId
                    INNER JOIN Patients p ON p.PatientId = a.PatientId
                    WHERE p.ClinicId <> pr.ClinicId
                ) x;

                -- A clínica já cadastrou a mesma pessoa de novo (mesmo CPF): usa esse cadastro.
                UPDATE s SET NewPatientId = p.PatientId
                FROM #Split s
                INNER JOIN Patients p ON p.ClinicId = s.ClinicId AND p.CpfHmac = s.CpfHmac;

                UPDATE #Split SET NewPatientId = NEWID(), IsCopy = 1 WHERE NewPatientId IS NULL;

                -- PrivacyAcceptedAt fica vazio: o aviso cita a clínica (regras de negócio, seção 12), então o
                -- aceite não vale para outra. EmailVerifiedAt é copiado: prova só que o e-mail é da pessoa.
                INSERT INTO Patients (PatientId, ClinicId, FirstName, LastName, CpfHmac, CpfEncrypted, Email,
                                      EmailVerifiedAt, BirthDate, PrivacyAcceptedAt, CreatedAt, IsActive)
                SELECT s.NewPatientId, s.ClinicId, p.FirstName, p.LastName, p.CpfHmac, p.CpfEncrypted, p.Email,
                       p.EmailVerifiedAt, p.BirthDate, NULL, p.CreatedAt, p.IsActive
                FROM #Split s
                INNER JOIN Patients p ON p.PatientId = s.OldPatientId
                WHERE s.IsCopy = 1;

                -- Os mesmos telefones continuam podendo confirmar, remarcar e cancelar.
                INSERT INTO PatientContactAuthorizations (PatientContactAuthorizationId, PatientId, ContactId,
                                      RequestedByContactId, Status, RequestedAt, RespondedAt, RevokedAt)
                SELECT NEWID(), s.NewPatientId, a.ContactId, a.RequestedByContactId, a.Status, a.RequestedAt,
                       a.RespondedAt, a.RevokedAt
                FROM #Split s
                INNER JOIN PatientContactAuthorizations a ON a.PatientId = s.OldPatientId
                WHERE NOT EXISTS (
                    SELECT 1 FROM PatientContactAuthorizations e
                    WHERE e.PatientId = s.NewPatientId AND e.ContactId = a.ContactId);

                UPDATE a SET PatientId = s.NewPatientId
                FROM Appointments a
                INNER JOIN Professionals pr ON pr.ProfessionalId = a.ProfessionalId
                INNER JOIN #Split s ON s.OldPatientId = a.PatientId AND s.ClinicId = pr.ClinicId;

                DROP TABLE #Split;');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nada a desfazer: os cadastros separados continuam válidos. Voltar para antes de
            // AddIdentityAndClinicIsolation exige juntá-los à mão, porque lá o CPF era único no banco todo.
        }
    }
}
