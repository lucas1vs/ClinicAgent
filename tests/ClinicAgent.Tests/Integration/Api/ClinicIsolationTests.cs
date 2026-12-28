using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClinicAgent.API.DTOs.Appointments;
using ClinicAgent.API.DTOs.Patients;
using ClinicAgent.API.DTOs.Professionals;
using ClinicAgent.API.DTOs.Schedule;
using ClinicAgent.API.DTOs.Services;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicAgent.Tests.Integration.Api;

// Duas clínicas completas (equipe, serviço, profissional, paciente, consulta e bloqueio), montadas pela
// própria API. Cada teste tenta alcançar os recursos de B com o login de A.
public class ClinicIsolationTests : IClassFixture<GoogleCalendarApiFactory>, IAsyncLifetime
{
    private const string Cpf = "123.456.789-09";
    private const string OtherCpf = "529.982.247-25";
    private const string ChildCpf = "111.444.777-35";

    private sealed record ClinicData(
        StaffLogin Admin,
        StaffLogin Receptionist,
        Guid ServiceId,
        Guid ProfessionalId,
        RegisterPatientResponse Patient,
        Guid AppointmentId,
        Guid ScheduleBlockId,
        DateTime FreeSlot);

    private readonly GoogleCalendarApiFactory _factory;
    private ClinicData _a = null!;
    private ClinicData _b = null!;

    public ClinicIsolationTests(GoogleCalendarApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        // O mesmo CPF nas duas clínicas: cada uma tem o próprio cadastro.
        _a = await CreateClinicAsync("+5511911111111", Cpf);
        _b = await CreateClinicAsync("+5511922222222", Cpf);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<ClinicData> CreateClinicAsync(string patientPhone, string cpf)
    {
        var admin = await _factory.CreateClinicAsync();
        var receptionist = await _factory.AddUserAsync(admin);

        var service = await ReadAsync<ServiceResponse>(await admin.Client.PostAsJsonAsync(
            $"/api/clinics/{admin.ClinicId}/services", new { name = "Limpeza", durationMinutes = 60, price = 100m }));
        var professional = await ReadAsync<ProfessionalResponse>(await admin.Client.PostAsJsonAsync(
            $"/api/clinics/{admin.ClinicId}/professionals",
            new { firstName = "Ana", lastName = "Souza", specialty = "Estética", email = "ana@clinica.com" }));
        (await admin.Client.PutAsJsonAsync($"/api/professionals/{professional.ProfessionalId}/working-hours",
            Enum.GetValues<DayOfWeek>().Select(d => new { dayOfWeek = d, startTime = "08:00", endTime = "18:00" })))
            .EnsureSuccessStatusCode();

        // A recepcionista cadastra o paciente e marca a consulta.
        var staff = receptionist.Client;
        var patient = await ReadAsync<RegisterPatientResponse>(await RegisterAsync(staff, patientPhone, cpf));
        (await staff.PostAsJsonAsync("/api/patients/verify-email",
            new { emailVerificationId = patient.EmailVerificationId, code = _factory.Email.LastCode })).EnsureSuccessStatusCode();

        var day = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3));
        var slots = await ReadAsync<List<TimeSlotResponse>>(await staff.GetAsync(
            $"/api/professionals/{professional.ProfessionalId}/availability?serviceId={service.ServiceId}&from={day:yyyy-MM-dd}&to={day:yyyy-MM-dd}"));
        var appointment = await ReadAsync<AppointmentResponse>(await BookAsync(
            staff, patient, professional.ProfessionalId, service.ServiceId, slots[0].StartAt));

        var blockStart = DateTime.UtcNow.Date.AddDays(10);
        var block = await ReadAsync<ScheduleBlockResponse>(await admin.Client.PostAsJsonAsync("/api/schedule-blocks",
            new { professionalId = professional.ProfessionalId, startAt = blockStart, endAt = blockStart.AddHours(2), reason = "Folga" }));

        return new ClinicData(
            admin, receptionist, service.ServiceId, professional.ProfessionalId, patient,
            appointment.AppointmentId, block.ScheduleBlockId, slots[^1].StartAt);
    }

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string phone, string cpf, Guid? clinicId = null) =>
        client.PostAsJsonAsync("/api/patients/register", new
        {
            clinicId,
            phoneNumber = phone,
            firstName = "Maria",
            lastName = "Silva",
            cpf,
            email = "maria@email.com",
            birthDate = "1990-05-10"
        });

    private static Task<HttpResponseMessage> BookAsync(
        HttpClient client, RegisterPatientResponse patient, Guid professionalId, Guid serviceId, DateTime startAt) =>
        client.PostAsJsonAsync("/api/appointments", new
        {
            patientId = patient.PatientId, contactId = patient.ContactId, professionalId, serviceId, startAt
        });

    private async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateSystemScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    // Tudo o que dá para alcançar por id na URL, do ponto de vista da clínica dona dos dados.
    private static List<(string Method, string Url, object? Body)> RequestsFor(ClinicData c)
    {
        var contact = new { contactId = c.Patient.ContactId };
        var day = DateTime.UtcNow.AddDays(3).ToString("yyyy-MM-dd");
        var from = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        var to = DateTime.UtcNow.AddDays(30).ToString("yyyy-MM-ddTHH:mm:ssZ");
        var clinic = $"/api/clinics/{c.Admin.ClinicId}";
        var professional = $"/api/professionals/{c.ProfessionalId}";
        var appointment = $"/api/appointments/{c.AppointmentId}";
        var service = new { name = "Outro nome", durationMinutes = 30, price = 1m };
        var person = new { firstName = "X", lastName = "Y", specialty = "Z", email = "x@y.com" };

        return
        [
            ("GET", clinic, null),
            ("GET", $"{clinic}/services", null),
            ("GET", $"{clinic}/professionals", null),
            ("GET", $"{clinic}/users", null),
            ("GET", $"/api/services/{c.ServiceId}", null),
            ("GET", professional, null),
            ("GET", $"{professional}/google-calendar", null),
            ("GET", $"{professional}/google-calendar/connect", null),
            ("GET", $"{professional}/availability?serviceId={c.ServiceId}&from={day}&to={day}", null),
            ("GET", $"{professional}/appointments?from={from}&to={to}", null),
            ("GET", $"/api/patients/{c.Patient.PatientId}", null),
            ("GET", $"/api/patients/{c.Patient.PatientId}/privacy", null),
            ("GET", $"{clinic}/privacy-notices", null),
            ("GET", $"{clinic}/privacy-pending", null),
            ("GET", appointment, null),
            ("PUT", clinic, new { name = "Invadida", phoneNumber = "+5511900000009", address = "Rua X" }),
            ("POST", $"{clinic}/privacy-notices", new { content = "Aviso do invasor" }),
            ("PUT", $"/api/patients/{c.Patient.PatientId}/guardian", new { guardianPatientId = c.Patient.PatientId, relationship = "Parent" }),
            ("POST", $"{clinic}/services", service),
            ("POST", $"{clinic}/professionals", person),
            ("POST", $"{clinic}/users", new { email = "novo@x.com", fullName = "Novo", password = ApiFactory.Password, role = "ClinicAdmin" }),
            ("POST", $"{clinic}/users/associations", new { email = "alguem@x.com", role = "ClinicAdmin" }),
            ("PUT", $"{clinic}/users/{c.Receptionist.UserId}/role", new { role = "ClinicAdmin" }),
            ("DELETE", $"{clinic}/users/{c.Receptionist.UserId}", null),
            ("PUT", $"/api/services/{c.ServiceId}", service),
            ("PUT", $"{professional}/working-hours", Array.Empty<object>()),
            ("PUT", $"{professional}/google-calendar", new { googleCalendarId = "agenda-do-invasor" }),
            ("DELETE", $"{professional}/google-calendar", null),
            ("POST", $"{appointment}/confirm", contact),
            ("POST", $"{appointment}/attendance", contact),
            ("POST", $"{appointment}/reschedule", new { contactId = c.Patient.ContactId, newStartAt = c.FreeSlot }),
            ("POST", $"{appointment}/cancel", contact),
            ("POST", $"{appointment}/cancel-by-clinic", null),
            ("DELETE", $"/api/schedule-blocks/{c.ScheduleBlockId}", null)
        ];
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, (string Method, string Url, object? Body) request)
    {
        var message = new HttpRequestMessage(new HttpMethod(request.Method), request.Url);
        if (request.Body is not null)
            message.Content = JsonContent.Create(request.Body);
        return client.SendAsync(message);
    }

    // Retrato do banco inteiro de uma clínica, para provar que nada mudou.
    private Task<string> SnapshotAsync(ClinicData c) => QueryAsync(async db => JsonSerializer.Serialize(new
    {
        Clinic = await db.Clinics.Where(x => x.ClinicId == c.Admin.ClinicId).Select(x => new { x.Name, x.PhoneNumber, x.Address }).SingleAsync(),
        Services = await db.Services.Where(x => x.ClinicId == c.Admin.ClinicId).Select(x => new { x.Name, x.Price }).ToListAsync(),
        Professionals = await db.Professionals.Where(x => x.ClinicId == c.Admin.ClinicId).Select(x => new { x.FirstName, x.GoogleCalendarId }).ToListAsync(),
        Hours = await db.WorkingHours.CountAsync(x => x.ProfessionalId == c.ProfessionalId),
        Appointments = await db.Appointments.Where(x => x.ProfessionalId == c.ProfessionalId).Select(x => new { x.AppointmentId, x.Status, x.StartAt }).ToListAsync(),
        Blocks = await db.ScheduleBlocks.CountAsync(x => x.ProfessionalId == c.ProfessionalId),
        Patients = await db.Patients.Where(x => x.ClinicId == c.Admin.ClinicId).Select(x => x.PatientId).ToListAsync(),
        Notices = await db.PrivacyNotices.CountAsync(x => x.ClinicId == c.Admin.ClinicId),
        Users = await db.ClinicMemberships.Where(x => x.ClinicId == c.Admin.ClinicId).OrderBy(x => x.CreatedAt).Select(x => new { x.UserId, x.Role, x.IsActive }).ToListAsync()
    }));

    [Fact]
    public async Task ChangingIdsInUrl_ShouldReturn404AndChangeNothing()
    {
        var before = await SnapshotAsync(_b);

        foreach (var request in RequestsFor(_b))
        {
            var response = await SendAsync(_a.Admin.Client, request);
            Assert.True(HttpStatusCode.NotFound == response.StatusCode,
                $"{request.Method} {request.Url}: {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        }

        Assert.Equal(before, await SnapshotAsync(_b));
    }

    // O 404 de outra clínica tem que ser igual ao de um id inventado.
    [Fact]
    public async Task ForeignResource_ShouldLookExactlyLikeUnknownOne()
    {
        var unknown = _b with
        {
            ServiceId = Guid.NewGuid(), ProfessionalId = Guid.NewGuid(), AppointmentId = Guid.NewGuid(),
            ScheduleBlockId = Guid.NewGuid(), Patient = _b.Patient with { PatientId = Guid.NewGuid() }
        };

        foreach (var (foreign, invented) in RequestsFor(_b).Zip(RequestsFor(unknown)))
        {
            var first = await SendAsync(_a.Admin.Client, foreign);
            var second = await SendAsync(_a.Admin.Client, invented);

            Assert.Equal(second.StatusCode, first.StatusCode);
            Assert.Equal(WithoutTraceId(await second.Content.ReadAsStringAsync()), WithoutTraceId(await first.Content.ReadAsStringAsync()));
        }
    }

    private static string WithoutTraceId(string body) =>
        System.Text.RegularExpressions.Regex.Replace(body, "\"traceId\":\"[^\"]*\"", "");

    // Prova que as mesmas requisições funcionam para a dona dos dados (o 404 acima não é por erro no teste).
    [Fact]
    public async Task OwnClinic_ShouldReachItsResources()
    {
        foreach (var request in RequestsFor(_b).Where(r => r.Method == "GET"))
        {
            var response = await SendAsync(_b.Admin.Client, request);
            Assert.True(response.IsSuccessStatusCode, $"{request.Url}: {response.StatusCode}");
        }

        Assert.Equal(HttpStatusCode.OK, (await _b.Receptionist.Client.PostAsJsonAsync(
            $"/api/appointments/{_b.AppointmentId}/confirm", new { contactId = _b.Patient.ContactId })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _b.Receptionist.Client.PostAsync(
            $"/api/appointments/{_b.AppointmentId}/cancel-by-clinic", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await _b.Admin.Client.DeleteAsync($"/api/schedule-blocks/{_b.ScheduleBlockId}")).StatusCode);
    }

    [Fact]
    public async Task ForeignIdsInBody_ShouldNotCrossClinics()
    {
        var before = await SnapshotAsync(_b);
        var client = _a.Receptionist.Client;

        // Paciente, profissional ou serviço de outra clínica na marcação.
        Assert.Equal(HttpStatusCode.NotFound,
            (await BookAsync(client, _b.Patient, _a.ProfessionalId, _a.ServiceId, _a.FreeSlot)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await BookAsync(client, _a.Patient, _b.ProfessionalId, _b.ServiceId, _b.FreeSlot)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await BookAsync(client, _a.Patient, _a.ProfessionalId, _b.ServiceId, _a.FreeSlot)).StatusCode);

        // Bloqueio na agenda de outra clínica (cancelaria as consultas dela).
        Assert.Equal(HttpStatusCode.NotFound, (await _a.Admin.Client.PostAsJsonAsync("/api/schedule-blocks", new
        {
            professionalId = _b.ProfessionalId,
            startAt = DateTime.UtcNow,
            endAt = DateTime.UtcNow.AddDays(30),
            reason = "Invasão"
        })).StatusCode);

        // Verificação de e-mail e responsável de outra clínica.
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/patients/verify-email",
            new { emailVerificationId = _b.Patient.EmailVerificationId, code = "000000" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/patients/resend-email-code",
            new { emailVerificationId = _b.Patient.EmailVerificationId })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/patients/dependents",
            new { guardianPatientId = _b.Patient.PatientId, guardianContactId = _b.Patient.ContactId, relationship = "Parent", firstName = "Pedro", lastName = "Silva", cpf = ChildCpf, birthDate = "2018-03-02" })).StatusCode);

        Assert.Equal(before, await SnapshotAsync(_b));
    }

    // O assistente não marca para cadastros com o mesmo nome: quem resolve é a equipe, que escolhe o cadastro na tela.
    [Fact]
    public async Task Staff_ShouldBeAbleToBook_ForRecordsWithTheSameName()
    {
        var staff = _a.Receptionist.Client;
        var children = new List<Guid>();

        foreach (var cpf in new[] { ChildCpf, OtherCpf })
        {
            var response = await staff.PostAsJsonAsync("/api/patients/dependents", new
            {
                guardianPatientId = _a.Patient.PatientId, guardianContactId = _a.Patient.ContactId, relationship = "Parent",
                firstName = "João", lastName = "Silva", cpf, birthDate = "2018-03-02"
            });
            children.Add((await ReadAsync<JsonElement>(response)).GetProperty("patientId").GetGuid());
        }

        var booked = await ReadAsync<AppointmentResponse>(await BookAsync(
            staff, _a.Patient with { PatientId = children[1] }, _a.ProfessionalId, _a.ServiceId, _a.FreeSlot));

        Assert.Equal(children[1], booked.PatientId);
    }

    [Fact]
    public async Task ClinicIdInBody_ShouldBeIgnored()
    {
        var before = await SnapshotAsync(_b);

        var patient = await ReadAsync<RegisterPatientResponse>(
            await RegisterAsync(_a.Receptionist.Client, "+5511933333333", OtherCpf, clinicId: _b.Admin.ClinicId));
        var service = await ReadAsync<ServiceResponse>(await _a.Admin.Client.PostAsJsonAsync(
            $"/api/clinics/{_a.Admin.ClinicId}/services",
            new { clinicId = _b.Admin.ClinicId, name = "Peeling", durationMinutes = 30, price = 10m }));

        Assert.Equal(_a.Admin.ClinicId, service.ClinicId);
        Assert.Equal(_a.Admin.ClinicId,
            await QueryAsync(db => db.Patients.Where(p => p.PatientId == patient.PatientId).Select(p => p.ClinicId).SingleAsync()));
        Assert.Equal(before, await SnapshotAsync(_b));
    }

    [Fact]
    public async Task SameCpfInTwoClinics_ShouldBeIndependentAndNotRevealed()
    {
        Assert.NotEqual(_a.Patient.PatientId, _b.Patient.PatientId);

        // Na mesma clínica continua único.
        Assert.Equal(HttpStatusCode.Conflict,
            (await RegisterAsync(_a.Receptionist.Client, "+5511944444444", Cpf)).StatusCode);
    }

    [Fact]
    public async Task GoogleConnection_ShouldStayInTheClinicThatStartedIt()
    {
        var connect = await _a.Admin.Client.GetFromJsonAsync<JsonElement>(
            $"/api/professionals/{_a.ProfessionalId}/google-calendar/connect");
        var state = new Uri(connect.GetProperty("authorizationUrl").GetString()!).Query.TrimStart('?')
            .Split('&').First(p => p.StartsWith("state=", StringComparison.Ordinal))["state=".Length..];

        var callback = await _factory.CreateClient().GetAsync($"/api/google-calendar/callback?code=abc&state={state}");

        Assert.Equal(HttpStatusCode.OK, callback.StatusCode);
        Assert.Equal([_a.ProfessionalId], await QueryAsync(db => db.GoogleCalendarConnections
            .Where(c => c.ProfessionalId == _a.ProfessionalId || c.ProfessionalId == _b.ProfessionalId)
            .Select(c => c.ProfessionalId).ToListAsync()));
        Assert.Equal(HttpStatusCode.NotFound,
            (await _b.Admin.Client.DeleteAsync($"/api/professionals/{_a.ProfessionalId}/google-calendar")).StatusCode);
    }
}
