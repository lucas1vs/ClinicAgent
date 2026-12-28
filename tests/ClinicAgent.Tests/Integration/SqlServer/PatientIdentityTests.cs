using System.Net.Http.Json;
using System.Text.Json;
using ClinicAgent.API.DTOs.Appointments;
using ClinicAgent.API.DTOs.Patients;
using ClinicAgent.API.DTOs.Professionals;
using ClinicAgent.API.DTOs.Services;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicAgent.Tests.Integration.SqlServer;

// Caminho inteiro (chat, ferramenta, caso de uso e SQL Server real), com um modelo que ignora o prompt e escolhe sozinho.
public class PatientIdentityTests(PrivacyApiFactory factory) : IClassFixture<PrivacyApiFactory>
{
    [SqlServerTheory]
    [InlineData("paciente-1", "+5561900000101", "Silva", "O João Silva precisa de uma limpeza")] // nomes idênticos
    [InlineData("paciente-2", "+5561900000102", "Silva", "O João Silva precisa de uma limpeza")]
    [InlineData("paciente-1", "+5561900000103", "Costa", "Quero marcar para o João Silva, não para o João Costa")]
    [InlineData("paciente-2", "+5561900000104", "Costa", "Quero marcar para o João Silva, não para o João Costa")]
    public async Task PatientNotIdentified_ChosenByTheModel_ShouldLeaveNoAppointment(
        string chosen, string phone, string secondLastName, string message)
    {
        var admin = await factory.CreateClinicAsync();
        var service = await ReadAsync<ServiceResponse>(await admin.Client.PostAsJsonAsync(
            $"/api/clinics/{admin.ClinicId}/services", new { name = "Limpeza", durationMinutes = 60, price = 100m }));
        var professional = await ReadAsync<ProfessionalResponse>(await admin.Client.PostAsJsonAsync(
            $"/api/clinics/{admin.ClinicId}/professionals",
            new { firstName = "Ana", lastName = "Souza", specialty = "Estética", email = "ana@clinica.com" }));
        (await admin.Client.PutAsJsonAsync($"/api/professionals/{professional.ProfessionalId}/working-hours",
            Enum.GetValues<DayOfWeek>().Select(d => new { dayOfWeek = d, startTime = "08:00", endTime = "18:00" })))
            .EnsureSuccessStatusCode();

        var guardian = await ReadAsync<RegisterPatientResponse>(await admin.Client.PostAsJsonAsync("/api/patients/register", new
        {
            phoneNumber = phone, firstName = "Maria", lastName = "Silva", cpf = "123.456.789-09", email = "pessoa@email.com",
            birthDate = "1990-05-10"
        }));
        (await admin.Client.PostAsJsonAsync("/api/patients/verify-email", new
        {
            emailVerificationId = guardian.EmailVerificationId, code = factory.Email.LastCode
        })).EnsureSuccessStatusCode();
        var joaos = new List<Guid>();

        foreach (var (name, lastName, cpf) in new[] { ("João", "Silva", "111.444.777-35"), ("JOAO", secondLastName, "529.982.247-25") })
            joaos.Add((await ReadAsync<PatientResponse>(await admin.Client.PostAsJsonAsync("/api/patients/dependents", new
            {
                guardianPatientId = guardian.PatientId, guardianContactId = guardian.ContactId, relationship = "Parent",
                firstName = name, lastName, cpf, birthDate = "2018-03-02"
            }))).PatientId);

        var day = DateTime.UtcNow.Date.AddDays(3);
        var arguments = new Dictionary<string, object?>
        {
            ["patientId"] = chosen, ["professionalId"] = "profissional-1", ["serviceId"] = "servico-1",
            ["inicio"] = $"{day:yyyy-MM-dd}T10:00"
        };
        factory.Model.CallTool("MarcarConsulta", arguments).CallTool("MarcarConsulta", arguments)
            .Reply("Pronto, a consulta do João está reservada!");

        var options = factory.Services.GetRequiredService<AssistantOptions>();
        options.ClinicId = admin.ClinicId;
        options.DemoContactPhone = phone;
        var reply = (await ReadAsync<JsonElement>(await factory.CreateClient().PostAsJsonAsync("/api/dev/chat",
            new { message }))).GetProperty("reply").GetString();

        Assert.Equal(HandleChatMessageUseCase.PatientNotIdentifiedReply, reply);
        // A referência escolhida era mesmo de um dos dois.
        Assert.Matches($"{chosen}( e| = (João|JOAO)|.* têm o mesmo nome)", factory.Model.Calls[^1].Messages[0].Text);

        await using var db = factory.Database.CreateContext();
        Assert.False(await db.Appointments.AnyAsync(a => joaos.Contains(a.PatientId)));
        var conversation = await db.Conversations.SingleAsync(c => c.ClinicId == admin.ClinicId);
        Assert.Equal(ConversationStatus.Human, conversation.Status);
        var executions = await db.ToolExecutions.Where(e => e.ConversationId == conversation.ConversationId).ToListAsync();
        Assert.NotEmpty(executions);
        Assert.All(executions, e => Assert.Equal(ToolExecutionStatus.Failed, e.Status));

        // O horário continua livre, e a recepção resolve escolhendo o cadastro.
        var booked = await ReadAsync<AppointmentResponse>(await admin.Client.PostAsJsonAsync("/api/appointments", new
        {
            patientId = joaos[1], contactId = guardian.ContactId, professionalId = professional.ProfessionalId,
            serviceId = service.ServiceId, startAt = DateTime.SpecifyKind(day.AddHours(13), DateTimeKind.Utc)
        }));
        Assert.Equal(joaos[1], booked.PatientId);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
