using System.Net;
using System.Net.Http.Json;
using ClinicAgent.API.DTOs.Patients;

namespace ClinicAgent.Tests.Integration.Api;

public class PatientRegistrationFlowTests : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private readonly ApiFactory _factory;
    private HttpClient _client = null!;

    public PatientRegistrationFlowTests(ApiFactory factory)
    {
        _factory = factory;
    }

    // Quem cadastra pacientes é a equipe da clínica.
    public async Task InitializeAsync() =>
        _client = (await _factory.AddUserAsync(await _factory.CreateClinicAsync())).Client;

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task RegisterAndVerify_ShouldConfirmEmail()
    {
        var response = await _client.PostAsJsonAsync("/api/patients/register", new
        {
            phoneNumber = "+5511977777777",
            firstName = "Maria",
            lastName = "Silva",
            cpf = "123.456.789-09",
            email = "maria.api@email.com",
            birthDate = "1990-05-10",
            privacyNoticeAccepted = true
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var registered = (await response.Content.ReadFromJsonAsync<RegisterPatientResponse>())!;

        var code = _factory.Email.Sent.Last(s => s.Email == "maria.api@email.com").Code;

        var wrong = await _client.PostAsJsonAsync("/api/patients/verify-email", new
        {
            emailVerificationId = registered.EmailVerificationId,
            code = code == "000000" ? "111111" : "000000"
        });
        Assert.Equal(HttpStatusCode.Conflict, wrong.StatusCode);

        var verify = await _client.PostAsJsonAsync("/api/patients/verify-email", new
        {
            emailVerificationId = registered.EmailVerificationId,
            code
        });
        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);

        var patient = await _client.GetFromJsonAsync<PatientResponse>($"/api/patients/{registered.PatientId}");
        Assert.True(patient!.IsEmailVerified);

        var json = await (await _client.GetAsync($"/api/patients/{registered.PatientId}")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("12345678909", json);
    }

    [Fact]
    public async Task Register_WithInvalidCpf_ShouldReturnBadRequest()
    {
        var response = await _client.PostAsJsonAsync("/api/patients/register", new
        {
            phoneNumber = "+5511966666666",
            firstName = "João",
            lastName = "Souza",
            cpf = "123.456.789-00",
            email = "joao@email.com",
            privacyNoticeAccepted = true
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
