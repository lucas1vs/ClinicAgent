using System.Net;
using System.Net.Http.Json;
using ClinicAgent.API.DTOs.Professionals;
using ClinicAgent.API.DTOs.Services;

namespace ClinicAgent.Tests.Integration.Api;

public class SetupFlowTests : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private readonly ApiFactory _factory;
    private StaffLogin _admin = null!;
    private HttpClient _client = null!;

    public SetupFlowTests(ApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        _admin = await _factory.CreateClinicAsync();
        _client = _admin.Client;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ClinicSetup_ShouldExposeAvailability()
    {
        var service = (await (await _client.PostAsJsonAsync($"/api/clinics/{_admin.ClinicId}/services", new
        {
            name = "Limpeza de pele",
            durationMinutes = 60,
            price = 150m
        })).Content.ReadFromJsonAsync<ServiceResponse>())!;

        var professional = (await (await _client.PostAsJsonAsync($"/api/clinics/{_admin.ClinicId}/professionals", new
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
        var response = await _client.PutAsJsonAsync($"/api/clinics/{_admin.ClinicId}", new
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
        var professional = (await (await _client.PostAsJsonAsync($"/api/clinics/{_admin.ClinicId}/professionals", new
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
