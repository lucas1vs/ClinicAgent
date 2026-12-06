using System.Net;
using System.Net.Http.Json;
using ClinicAgent.API.DTOs.Clinics;
using ClinicAgent.API.DTOs.Professionals;
using ClinicAgent.API.DTOs.Services;

namespace ClinicAgent.Tests.Integration.Api;

public class SetupFlowTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client;

    public SetupFlowTests(ApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task ClinicSetup_ShouldExposeAvailability()
    {
        var clinicResponse = await _client.PostAsJsonAsync("/api/clinics", new
        {
            name = "Clínica Bem Estar",
            phoneNumber = "+5511000000001",
            address = "Rua A, 100",
            pixKey = "dona@clinica.com"
        });
        Assert.Equal(HttpStatusCode.Created, clinicResponse.StatusCode);
        var clinic = (await clinicResponse.Content.ReadFromJsonAsync<ClinicResponse>())!;

        var service = (await (await _client.PostAsJsonAsync($"/api/clinics/{clinic.ClinicId}/services", new
        {
            name = "Limpeza de pele",
            durationMinutes = 60,
            price = 150m
        })).Content.ReadFromJsonAsync<ServiceResponse>())!;

        var professional = (await (await _client.PostAsJsonAsync($"/api/clinics/{clinic.ClinicId}/professionals", new
        {
            firstName = "Ana",
            lastName = "Souza",
            specialty = "Estética",
            email = "ana@clinica.com"
        })).Content.ReadFromJsonAsync<ProfessionalResponse>())!;

        var allDays = Enum.GetValues<DayOfWeek>()
            .Select(d => new { dayOfWeek = d, startTime = "08:00", endTime = "12:00" });

        var hoursResponse = await _client.PutAsJsonAsync(
            $"/api/professionals/{professional.ProfessionalId}/working-hours", allDays);
        Assert.Equal(HttpStatusCode.OK, hoursResponse.StatusCode);

        var from = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2));
        var slots = await _client.GetFromJsonAsync<List<object>>(
            $"/api/professionals/{professional.ProfessionalId}/availability" +
            $"?serviceId={service.ServiceId}&from={from:yyyy-MM-dd}&to={from:yyyy-MM-dd}");

        Assert.NotNull(slots);
        Assert.Equal(7, slots.Count);
    }

    [Fact]
    public async Task InvalidData_ShouldReturnBadRequest()
    {
        var response = await _client.PostAsJsonAsync("/api/clinics", new
        {
            name = "",
            phoneNumber = "+5511000000002",
            address = "Rua A, 100"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UnknownAppointment_ShouldReturnNotFound()
    {
        var response = await _client.PostAsJsonAsync(
            $"/api/appointments/{Guid.NewGuid()}/confirm", new { contactId = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task OverlappingWorkingHours_ShouldReturnConflict()
    {
        var clinic = (await (await _client.PostAsJsonAsync("/api/clinics", new
        {
            name = "Clínica Dois",
            phoneNumber = "+5511000000003",
            address = "Rua B, 200"
        })).Content.ReadFromJsonAsync<ClinicResponse>())!;

        var professional = (await (await _client.PostAsJsonAsync($"/api/clinics/{clinic.ClinicId}/professionals", new
        {
            firstName = "Bia",
            lastName = "Lima",
            specialty = "Odontologia",
            email = "bia@clinica.com"
        })).Content.ReadFromJsonAsync<ProfessionalResponse>())!;

        var response = await _client.PutAsJsonAsync(
            $"/api/professionals/{professional.ProfessionalId}/working-hours",
            new[]
            {
                new { dayOfWeek = DayOfWeek.Monday, startTime = "08:00", endTime = "12:00" },
                new { dayOfWeek = DayOfWeek.Monday, startTime = "11:00", endTime = "14:00" }
            });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}
