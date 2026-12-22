using System.Net;
using System.Net.Http.Json;
using ClinicAgent.API.DTOs.GoogleCalendar;
using ClinicAgent.API.DTOs.Professionals;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Infrastructure.Persistence.Context;
using ClinicAgent.Infrastructure.Services.Calendar;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ClinicAgent.Tests.Integration.Api;

// API com o app do Google configurado, mas sem falar com o Google de verdade.
public sealed class GoogleCalendarApiFactory : ApiFactory
{
    public FakeGoogleAuthorization Authorization { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.UseSetting("GoogleCalendar:ClientId", "client-id");
        builder.UseSetting("GoogleCalendar:ClientSecret", "client-secret");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IGoogleCalendarAuthorization>();
            services.AddSingleton<IGoogleCalendarAuthorization>(Authorization);
        });
    }
}

public sealed class FakeGoogleAuthorization : IGoogleCalendarAuthorization
{
    public string Email { get; set; } = "dona@clinica.com";

    public List<string> Revoked { get; } = [];

    public List<string> RedirectUris { get; } = [];

    public bool IsConfigured => true;

    public string BuildAuthorizationUrl(string redirectUri, string state) =>
        "https://accounts.google.com/o/oauth2/v2/auth?state=" + Uri.EscapeDataString(state) +
        "&redirect_uri=" + Uri.EscapeDataString(redirectUri);

    public Task<GoogleAuthorizationResult> ExchangeCodeAsync(
        string code, string redirectUri, CancellationToken cancellationToken = default)
    {
        RedirectUris.Add(redirectUri);

        return code == "invalido"
            ? throw new ArgumentException("O Google recusou a autorização. Tente conectar de novo.")
            : Task.FromResult(new GoogleAuthorizationResult(Email, "refresh-" + code));
    }

    public Task RevokeAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        Revoked.Add(refreshToken);
        return Task.CompletedTask;
    }
}

public class GoogleCalendarConnectionTests : IClassFixture<GoogleCalendarApiFactory>, IAsyncLifetime
{
    private readonly GoogleCalendarApiFactory _factory;
    private StaffLogin _admin = null!;
    private HttpClient _client = null!;

    // O navegador que volta do Google não tem token.
    private readonly HttpClient _browser;

    public GoogleCalendarConnectionTests(GoogleCalendarApiFactory factory)
    {
        _factory = factory;
        _browser = factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        _admin = await _factory.CreateClinicAsync();
        _client = _admin.Client;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<Guid> CreateProfessionalAsync()
    {
        var professional = (await (await _client.PostAsJsonAsync($"/api/clinics/{_admin.ClinicId}/professionals", new
        {
            firstName = "Ana",
            lastName = "Souza",
            specialty = "Estética",
            email = "ana@clinica.com"
        })).Content.ReadFromJsonAsync<ProfessionalResponse>())!;

        return professional.ProfessionalId;
    }

    private async Task<string> GetStateAsync(Guid professionalId)
    {
        var connect = await _client.GetFromJsonAsync<GoogleCalendarConnectResponse>(
            $"/api/professionals/{professionalId}/google-calendar/connect");

        var query = new Uri(connect!.AuthorizationUrl).Query.TrimStart('?').Split('&')
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));

        Assert.Equal("http://localhost/api/google-calendar/callback", query["redirect_uri"]);
        return query["state"];
    }

    [Fact]
    public async Task ConnectFlow_ShouldStoreEncryptedAccessAndUsePrimaryCalendar()
    {
        var professionalId = await CreateProfessionalAsync();
        var state = await GetStateAsync(professionalId);

        var callback = await _browser.GetAsync(
            $"/api/google-calendar/callback?code=abc&state={Uri.EscapeDataString(state)}");
        var html = await callback.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, callback.StatusCode);
        Assert.Contains("Agenda conectada!", html);
        Assert.Contains("dona@clinica.com", html);
        Assert.Equal("http://localhost/api/google-calendar/callback", _factory.Authorization.RedirectUris[^1]);

        var status = await _client.GetFromJsonAsync<GoogleCalendarStatusResponse>(
            $"/api/professionals/{professionalId}/google-calendar");
        Assert.True(status!.Connected);
        Assert.Equal("dona@clinica.com", status.GoogleAccountEmail);
        Assert.Equal("primary", status.GoogleCalendarId);

        using (var scope = _factory.Services.CreateSystemScope())
        {
            var connection = await scope.ServiceProvider
                .GetRequiredService<IGoogleCalendarConnectionRepository>()
                .GetByProfessionalIdAsync(professionalId);

            Assert.NotNull(connection);
            Assert.DoesNotContain("refresh-abc", connection.RefreshTokenEncrypted);
            Assert.Equal("refresh-abc", scope.ServiceProvider
                .GetRequiredService<ISecretProtector>().Unprotect(connection.RefreshTokenEncrypted));
        }

        // Reconectar troca o acesso sem criar outra conexão.
        var again = await _browser.GetAsync(
            $"/api/google-calendar/callback?code=def&state={Uri.EscapeDataString(await GetStateAsync(professionalId))}");
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        var disconnect = await _client.DeleteAsync($"/api/professionals/{professionalId}/google-calendar");
        Assert.Equal(HttpStatusCode.NoContent, disconnect.StatusCode);
        Assert.Contains("refresh-def", _factory.Authorization.Revoked);

        status = await _client.GetFromJsonAsync<GoogleCalendarStatusResponse>(
            $"/api/professionals/{professionalId}/google-calendar");
        Assert.False(status!.Connected);
        Assert.Null(status.GoogleCalendarId);

        var secondDisconnect = await _client.DeleteAsync($"/api/professionals/{professionalId}/google-calendar");
        Assert.Equal(HttpStatusCode.NotFound, secondDisconnect.StatusCode);
    }

    [Fact]
    public async Task Callback_WithForgedState_ShouldNotConnect()
    {
        var professionalId = await CreateProfessionalAsync();

        var callback = await _browser.GetAsync(
            $"/api/google-calendar/callback?code=abc&state={professionalId}");

        Assert.Equal(HttpStatusCode.BadRequest, callback.StatusCode);
        Assert.Contains("expirou", await callback.Content.ReadAsStringAsync());

        var status = await _client.GetFromJsonAsync<GoogleCalendarStatusResponse>(
            $"/api/professionals/{professionalId}/google-calendar");
        Assert.False(status!.Connected);
    }

    [Fact]
    public async Task Callback_WhenClinicCancels_ShouldExplain()
    {
        var callback = await _browser.GetAsync("/api/google-calendar/callback?error=access_denied&state=x");

        Assert.Equal(HttpStatusCode.BadRequest, callback.StatusCode);
        Assert.Contains("cancelou", await callback.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Callback_WithRejectedCode_ShouldExplain()
    {
        var professionalId = await CreateProfessionalAsync();
        var state = await GetStateAsync(professionalId);

        var callback = await _browser.GetAsync(
            $"/api/google-calendar/callback?code=invalido&state={Uri.EscapeDataString(state)}");

        Assert.Equal(HttpStatusCode.BadRequest, callback.StatusCode);
        Assert.Contains("Tente conectar de novo", await callback.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Connect_UnknownProfessional_ShouldReturnNotFound()
    {
        var response = await _client.GetAsync($"/api/professionals/{Guid.NewGuid()}/google-calendar/connect");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task NotConnected_CalendarShouldBeUnavailable()
    {
        var provider = _factory.Services.GetRequiredService<IGoogleAccessTokenProvider>();

        await Assert.ThrowsAsync<CalendarUnavailableException>(() =>
            provider.GetAccessTokenAsync(Guid.NewGuid(), CancellationToken.None));
    }
}

public class GoogleCalendarNotConfiguredTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public GoogleCalendarNotConfiguredTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Connect_WithoutGoogleApp_ShouldExplain()
    {
        var admin = await _factory.CreateClinicAsync();
        var response = await admin.Client.GetAsync($"/api/professionals/{Guid.NewGuid()}/google-calendar/connect");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("ClientId", await response.Content.ReadAsStringAsync());
    }
}
