using System.Net;
using System.Net.Http.Json;
using ClinicAgent.API.DTOs.Appointments;
using ClinicAgent.API.DTOs.Patients;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Infrastructure.Services.Security;
using ClinicAgent.Tests.Integration.Api;
using ClinicAgent.Tests.Unit.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Tests.Integration.SqlServer;

// Banco antigo, de antes de o paciente pertencer a uma clínica: Maria tem consultas nas clínicas A e B, e a
// mais recente é em B. As migrations rodam de verdade, então só vale em SQL Server.
public sealed class SharedPatientMigrationTests : IDisposable
{
    private const string BeforeIsolation = "20261218175747_AddConversations";
    private const string PatientsAssigned = "20261222035916_AddIdentityAndClinicIsolation";

    private const string Cpf = "12345678909";

    private static readonly DateTime PrivacyAcceptedAt = new(2026, 12, 10, 12, 0, 0);

    private readonly SqlServerApiFactory _factory = new();
    private readonly Contact _contact = new("+5511955554444");
    private readonly LegacyClinic _a = new("Clínica A", "+5511911110000");
    private readonly LegacyClinic _b = new("Clínica B", "+5511922220000");
    private readonly Guid _mariaId = Guid.NewGuid();
    private readonly Guid _onlyInBId = Guid.NewGuid();

    // As mesmas chaves do ApiFactory.
    private readonly CpfProtector _cpf = new(
        Convert.ToBase64String(new byte[32]), Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray()));

    private Appointment _inA = null!;
    private Appointment _oldInA = null!;
    private Appointment _inB = null!;

    private sealed class LegacyClinic(string name, string phone)
    {
        public Clinic Clinic { get; } = new(name, phone, "Rua A, 100");
        public Professional Professional { get; private set; } = null!;
        public Service Service { get; private set; } = null!;

        public object[] CreateTeam()
        {
            Professional = new Professional(Clinic.ClinicId, "Ana", "Souza", "Estética", "ana@clinica.com");
            Service = new Service(Clinic.ClinicId, "Limpeza", 60, 100m);

            return [Clinic, Professional, Service, .. Enum.GetValues<DayOfWeek>().Select(day =>
                new WorkingHours(Professional.ProfessionalId, day, new TimeOnly(8, 0), new TimeOnly(18, 0)))];
        }
    }

    public void Dispose() => _factory.Dispose();

    private async Task SeedLegacyDatabaseAsync()
    {
        await _factory.Database.MigrateAsync(BeforeIsolation);

        await using var db = _factory.Database.CreateContext();
        db.AddRange([.. _a.CreateTeam(), .. _b.CreateTeam(), _contact]);
        await db.SaveChangesAsync();

        // Por SQL, porque a coluna ClinicId ainda não existe.
        foreach (var (id, name, cpf) in new[] { (_mariaId, "Maria", Cpf), (_onlyInBId, "João", "52998224725") })
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO Patients (PatientId, FirstName, LastName, CpfHmac, CpfEncrypted, Email, EmailVerifiedAt, PrivacyAcceptedAt, CreatedAt, IsActive)
                VALUES ({id}, {name}, 'Silva', {_cpf.ComputeHmac(cpf)}, {_cpf.Encrypt(cpf)}, 'pessoa@email.com', {DateTime.UtcNow}, {PrivacyAcceptedAt}, {DateTime.UtcNow}, 1)
                """);

            var authorization = new PatientContactAuthorization(id, _contact.ContactId, null);
            authorization.Accept();
            db.Add(authorization);
        }

        _inA = Book(_a, _mariaId, daysAhead: 3);
        _oldInA = Book(_a, _mariaId, daysAhead: 2);
        _inB = Book(_b, _mariaId, daysAhead: 5);
        db.AddRange(_inA, _oldInA, _inB, Book(_b, _onlyInBId, daysAhead: 6));
        await db.SaveChangesAsync();

        // Uma consulta que já aconteceu.
        await db.Database.ExecuteSqlAsync($"""
            UPDATE Appointments SET StartAt = DATEADD(day, -30, StartAt), EndAt = DATEADD(day, -30, EndAt)
            WHERE AppointmentId = {_oldInA.AppointmentId}
            """);
    }

    private Appointment Book(LegacyClinic clinic, Guid patientId, int daysAhead)
    {
        var start = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(daysAhead).AddHours(15), DateTimeKind.Utc);
        var appointment = new Appointment(patientId, _contact.ContactId, clinic.Professional.ProfessionalId,
            clinic.Service.ServiceId, start, start.AddHours(1), DateTime.UtcNow);
        appointment.Confirm();
        return appointment;
    }

    // O que a clínica A enxerga pelos repositórios, com o filtro dela.
    private async Task<(int Appointments, int WithPatient, bool PatientFound, bool ContactAuthorized)> SeenByClinicAAsync()
    {
        await using var db = _factory.Database.CreateContext(TestClinicScope.Only(_a.Clinic.ClinicId));
        var patientId = await db.Appointments
            .Where(a => a.AppointmentId == _inA.AppointmentId).Select(a => a.PatientId).SingleAsync();
        var withPatient = await new AppointmentRepository(db)
            .ListUpcomingByPatientsAsync(_a.Clinic.ClinicId, [patientId], DateTime.UtcNow);

        return (await db.Appointments.CountAsync(),
            withPatient.Count,
            await new PatientRepository(db).GetByIdAsync(patientId) is not null,
            await new PatientContactAuthorizationRepository(db).IsContactAuthorizedAsync(patientId, _contact.ContactId));
    }

    [SqlServerFact]
    public async Task SharedPatient_ShouldStayReadableAndManageableInBothClinics()
    {
        await SeedLegacyDatabaseAsync();

        // Só com a primeira migration a consulta aparece, mas some de qualquer leitura com Include(Patient):
        // o filtro do paciente vira INNER JOIN. O cadastro e a autorização do contato também somem.
        await _factory.Database.MigrateAsync(PatientsAssigned);
        Assert.Equal((2, 0, false, false), await SeenByClinicAAsync());

        await _factory.Database.MigrateAsync();
        Assert.Equal((2, 1, true, true), await SeenByClinicAAsync());

        // Agora pela API, com o login da recepção de A.
        var staff = (await _factory.AddUserAsync(await _factory.CreateClinicAsync(_a.Clinic.ClinicId))).Client;

        // Agenda dos últimos 30 dias e dos próximos 30.
        var agenda = new List<AppointmentResponse>();
        foreach (var start in new[] { DateTime.UtcNow.AddDays(-30), DateTime.UtcNow })
            agenda.AddRange((await staff.GetFromJsonAsync<List<AppointmentResponse>>(
                $"/api/professionals/{_a.Professional.ProfessionalId}/appointments?from={start:yyyy-MM-ddTHH:mm:ssZ}&to={start.AddDays(30):yyyy-MM-ddTHH:mm:ssZ}"))!);
        Assert.Equal([_oldInA.AppointmentId, _inA.AppointmentId], agenda.Select(a => a.AppointmentId));

        var appointment = (await staff.GetFromJsonAsync<AppointmentResponse>($"/api/appointments/{_inA.AppointmentId}"))!;
        var patient = (await staff.GetFromJsonAsync<PatientResponse>($"/api/patients/{appointment.PatientId}"))!;
        Assert.Equal(("Maria", "Silva", "pessoa@email.com"), (patient.FirstName, patient.LastName, patient.Email));
        Assert.All(agenda, a => Assert.Equal(patient.PatientId, a.PatientId));

        // Remarcar, cancelar e marcar de novo, sem recadastrar.
        var contact = new { contactId = _contact.ContactId };
        var rescheduled = await ReadAsync<AppointmentResponse>(await staff.PostAsJsonAsync(
            $"/api/appointments/{_inA.AppointmentId}/reschedule",
            new { contactId = _contact.ContactId, newStartAt = _inA.StartAt.AddDays(1) }));
        Assert.True((await staff.PostAsJsonAsync(
            $"/api/appointments/{rescheduled.AppointmentId}/cancel", contact)).IsSuccessStatusCode);
        var booked = await ReadAsync<AppointmentResponse>(await staff.PostAsJsonAsync("/api/appointments", new
        {
            patientId = patient.PatientId,
            contactId = _contact.ContactId,
            professionalId = _a.Professional.ProfessionalId,
            serviceId = _a.Service.ServiceId,
            startAt = _inA.StartAt.AddDays(2)
        }));
        Assert.True((await staff.PostAsJsonAsync(
            $"/api/appointments/{booked.AppointmentId}/confirm", contact)).IsSuccessStatusCode);

        // B fica com o cadastro original, e A não alcança nada de B.
        var inB = (await _factory.CreateClinicAsync(_b.Clinic.ClinicId)).Client;
        Assert.Equal(_mariaId,
            (await inB.GetFromJsonAsync<AppointmentResponse>($"/api/appointments/{_inB.AppointmentId}"))!.PatientId);
        Assert.Equal(HttpStatusCode.OK, (await inB.GetAsync($"/api/patients/{_mariaId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await inB.GetAsync($"/api/patients/{patient.PatientId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync($"/api/patients/{_mariaId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync($"/api/appointments/{_inB.AppointmentId}")).StatusCode);
    }

    [SqlServerFact]
    public async Task Split_ShouldKeepEveryRecordAndBeRepeatable()
    {
        await SeedLegacyDatabaseAsync();
        await _factory.Database.MigrateAsync();

        await using var db = _factory.Database.CreateContext();
        var patients = await db.Patients.AsNoTracking().ToListAsync();

        // Os dois originais e um cadastro novo, só para quem era compartilhado.
        Assert.Equal(3, patients.Count);
        Assert.Contains(patients, p => p.PatientId == _mariaId && p.ClinicId == _b.Clinic.ClinicId);
        Assert.Contains(patients, p => p.PatientId == _onlyInBId && p.ClinicId == _b.Clinic.ClinicId);
        Assert.Equal(4, await db.Appointments.CountAsync());
        Assert.False(await db.Appointments.AnyAsync(a => a.Patient.ClinicId != a.Professional.ClinicId));

        // O aviso de privacidade cita uma clínica: o aceite fica no original e não passa para a cópia.
        // O e-mail continua confirmado, porque a prova é sobre a pessoa e não sobre a clínica.
        var copy = Assert.Single(patients, p => p.ClinicId == _a.Clinic.ClinicId);
        Assert.Null(copy.LegacyPrivacyAcceptedAt);
        Assert.True(copy.IsEmailVerified);
        Assert.All(patients.Where(p => p != copy), p => Assert.Equal(PrivacyAcceptedAt, p.LegacyPrivacyAcceptedAt));

        // As datas antigas ficam guardadas, mas nenhuma vira aceite, aviso ou responsável na estrutura nova.
        Assert.Empty(await db.PrivacyNotices.ToListAsync());
        Assert.Empty(await db.PrivacyConsentRequests.ToListAsync());
        Assert.Empty(await db.PrivacyAcceptances.ToListAsync());
        Assert.Empty(await db.PatientGuardianships.ToListAsync());

        // Voltar uma migration não desfaz dados; aplicar de novo não duplica nada.
        await _factory.Database.MigrateAsync(PatientsAssigned);
        await _factory.Database.MigrateAsync();
        Assert.Equal(3, await db.Patients.CountAsync());
        Assert.Equal(3, await db.PatientContactAuthorizations.CountAsync());
    }

    // Quem já tinha aplicado a primeira migration e recadastrou a pessoa em A, como o guia orientava.
    [SqlServerFact]
    public async Task Split_WhenClinicAlreadyRegisteredThePerson_ShouldReuseThatRecord()
    {
        await SeedLegacyDatabaseAsync();
        await _factory.Database.MigrateAsync(PatientsAssigned);

        await using var db = _factory.Database.CreateContext();
        var again = new Patient("Maria", "Silva", _cpf.ComputeHmac(Cpf), _cpf.Encrypt(Cpf));
        again.AssignToClinic(_a.Clinic.ClinicId);
        db.Add(again);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlAsync(
            $"UPDATE Patients SET PrivacyAcceptedAt = {PrivacyAcceptedAt.AddDays(5)} WHERE PatientId = {again.PatientId}");

        await _factory.Database.MigrateAsync();

        Assert.Equal(3, await db.Patients.CountAsync());
        Assert.Equal(PrivacyAcceptedAt.AddDays(5), await db.Patients.Where(p => p.PatientId == again.PatientId)
            .Select(p => p.LegacyPrivacyAcceptedAt).SingleAsync()); // o registro antigo de A continua
        Assert.Equal([again.PatientId], await db.Appointments
            .Where(a => a.Professional.ClinicId == _a.Clinic.ClinicId).Select(a => a.PatientId).Distinct().ToListAsync());
        Assert.Equal((2, 1, true, true), await SeenByClinicAAsync());
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
