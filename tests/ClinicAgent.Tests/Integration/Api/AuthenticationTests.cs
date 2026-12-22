using System.Net;
using System.Net.Http.Json;
using ClinicAgent.API.DTOs.Auth;
using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Identity;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace ClinicAgent.Tests.Integration.Api;

public class AuthenticationTests : IClassFixture<ApiFactory>
{
    private const string NewPassword = "Outra-Senha-456";

    private readonly ApiFactory _factory;
    private readonly HttpClient _anonymous;

    public AuthenticationTests(ApiFactory factory)
    {
        _factory = factory;
        _anonymous = factory.CreateClient();
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string password, Guid clinicId) =>
        _anonymous.PostAsJsonAsync("/api/auth/login", new { email, password, clinicId });

    private Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        _anonymous.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });

    private static Task<HttpResponseMessage> GetClinicAsync(HttpClient client, Guid clinicId) =>
        client.GetAsync($"/api/clinics/{clinicId}");

    private async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        using var scope = _factory.Services.CreateSystemScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    [Fact]
    public async Task Login_Valid_ShouldReturnWorkingTokens()
    {
        var admin = await _factory.CreateClinicAsync();

        Assert.Equal("ClinicAdmin", admin.Tokens.Role);
        Assert.Equal(admin.ClinicId, admin.Tokens.ClinicId);
        Assert.InRange(admin.Tokens.AccessTokenExpiresAt, DateTime.UtcNow.AddMinutes(13), DateTime.UtcNow.AddMinutes(16));
        Assert.Equal(HttpStatusCode.OK, (await GetClinicAsync(admin.Client, admin.ClinicId)).StatusCode);
    }

    [Fact]
    public async Task Login_Failures_ShouldAllLookTheSame()
    {
        var admin = await _factory.CreateClinicAsync();
        var otherClinic = await _factory.CreateClinicAsync();
        var disabled = await _factory.AddUserAsync(admin);
        await WithDbAsync(db => db.Users.Where(u => u.Id == disabled.UserId)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, false)));

        var responses = new[]
        {
            await LoginAsync(admin.Email, "Senha-Errada-1", admin.ClinicId),
            await LoginAsync("ninguem@clinica.com", ApiFactory.Password, admin.ClinicId),
            await LoginAsync(disabled.Email, ApiFactory.Password, admin.ClinicId),
            await LoginAsync(admin.Email, ApiFactory.Password, otherClinic.ClinicId),
            await LoginAsync(admin.Email, ApiFactory.Password, Guid.NewGuid())
        };

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));

        // O corpo não diz qual foi o motivo.
        var bodies = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
        Assert.Single(bodies.Distinct());
    }

    [Fact]
    public async Task Login_AfterFiveWrongPasswords_ShouldLockAccount()
    {
        var admin = await _factory.CreateClinicAsync();

        for (var i = 0; i < 5; i++)
            await LoginAsync(admin.Email, "Senha-Errada-1", admin.ClinicId);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await LoginAsync(admin.Email, ApiFactory.Password, admin.ClinicId)).StatusCode);
    }

    [Fact]
    public async Task DisabledUser_ShouldLoseAccessImmediately()
    {
        var admin = await _factory.CreateClinicAsync();
        var user = await _factory.AddUserAsync(admin);
        Assert.Equal(HttpStatusCode.OK, (await GetClinicAsync(user.Client, admin.ClinicId)).StatusCode);

        await WithDbAsync(db => db.Users.Where(u => u.Id == user.UserId)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, false)));

        Assert.Equal(HttpStatusCode.Unauthorized, (await GetClinicAsync(user.Client, admin.ClinicId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(user.Tokens.RefreshToken)).StatusCode);
    }

    // Token para a sessão real do administrador, mas com relógio, chave ou claims à escolha do teste.
    private static string ForgeToken(
        StaffLogin login, Guid sessionId, string? key = null, DateTimeOffset? now = null,
        Guid? clinicId = null, ClinicRole role = ClinicRole.ClinicAdmin) =>
        new JwtAccessTokenIssuer(
                new JwtOptions { SigningKey = key ?? ApiFactory.JwtKey },
                new FakeTimeProvider(now ?? DateTimeOffset.UtcNow))
            .Issue(new AccessTokenData(login.UserId, "Teste", clinicId ?? login.ClinicId, role, sessionId)).Value;

    private async Task<Guid> SessionOfAsync(StaffLogin login)
    {
        var id = Guid.Empty;
        await WithDbAsync(async db => id = (await db.UserSessions.SingleAsync(s => s.UserId == login.UserId)).UserSessionId);
        return id;
    }

    [Fact]
    public async Task ExpiredToken_ShouldBeRejected()
    {
        var admin = await _factory.CreateClinicAsync();
        var session = await SessionOfAsync(admin);

        var valid = _factory.CreateClientWithToken(ForgeToken(admin, session));
        var expired = _factory.CreateClientWithToken(ForgeToken(admin, session, now: DateTimeOffset.UtcNow.AddHours(-1)));

        Assert.Equal(HttpStatusCode.OK, (await GetClinicAsync(valid, admin.ClinicId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetClinicAsync(expired, admin.ClinicId)).StatusCode);
    }

    [Fact]
    public async Task InvalidTokens_ShouldBeRejected()
    {
        var admin = await _factory.CreateClinicAsync();
        var other = await _factory.CreateClinicAsync();
        var session = await SessionOfAsync(admin);

        string[] tokens =
        [
            "isto-nao-e-um-token",
            // Assinado com outra chave.
            ForgeToken(admin, session, key: new string('x', 40)),
            // Assinatura certa, mas a sessão não existe ou é de outra clínica.
            ForgeToken(admin, Guid.NewGuid()),
            ForgeToken(admin, session, clinicId: other.ClinicId),
            // Papel diferente do que está no banco.
            ForgeToken(admin, session, role: ClinicRole.Receptionist)
        ];

        foreach (var token in tokens)
        {
            var client = _factory.CreateClientWithToken(token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await GetClinicAsync(client, admin.ClinicId)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await GetClinicAsync(client, other.ClinicId)).StatusCode);
        }
    }

    [Fact]
    public async Task Refresh_Valid_ShouldRotateTokenAndKeepSessionDeadline()
    {
        var admin = await _factory.CreateClinicAsync();

        var response = await RefreshAsync(admin.Tokens.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var renewed = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        Assert.NotEqual(admin.Tokens.RefreshToken, renewed.RefreshToken);
        Assert.Equal(admin.Tokens.SessionExpiresAt, renewed.SessionExpiresAt);
        Assert.Equal(HttpStatusCode.OK,
            (await GetClinicAsync(_factory.CreateClientWithToken(renewed.AccessToken), admin.ClinicId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(renewed.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_Reused_ShouldRevokeWholeSession()
    {
        var admin = await _factory.CreateClinicAsync();
        var renewed = (await (await RefreshAsync(admin.Tokens.RefreshToken)).Content.ReadFromJsonAsync<AuthResponse>())!;

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(admin.Tokens.RefreshToken)).StatusCode);

        // Nem o token mais novo nem o de acesso continuam valendo.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(renewed.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await GetClinicAsync(_factory.CreateClientWithToken(renewed.AccessToken), admin.ClinicId)).StatusCode);
    }

    [Fact]
    public async Task Refresh_RevokedExpiredOrUnknown_ShouldBeRejected()
    {
        var revoked = await _factory.CreateClinicAsync();
        await WithDbAsync(db => db.UserSessions.Where(s => s.UserId == revoked.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, DateTime.UtcNow)));

        var expired = await _factory.CreateClinicAsync();
        await WithDbAsync(db => db.UserSessions.Where(s => s.UserId == expired.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAt, DateTime.UtcNow.AddMinutes(-1))));

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(revoked.Tokens.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(expired.Tokens.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync("desconhecido")).StatusCode);
    }

    [Fact]
    public async Task RefreshToken_ShouldBeStoredOnlyAsHash()
    {
        var admin = await _factory.CreateClinicAsync();

        await WithDbAsync(async db =>
        {
            var token = await db.RefreshTokens.SingleAsync(t => t.Session.UserId == admin.UserId);
            Assert.NotEqual(admin.Tokens.RefreshToken, token.TokenHash);
            Assert.Equal(RefreshToken.HashLength, token.TokenHash.Length);

            var user = await db.Users.SingleAsync(u => u.Id == admin.UserId);
            Assert.DoesNotContain(ApiFactory.Password, user.PasswordHash);
        });
    }

    [Fact]
    public async Task Logout_ShouldEndOnlyCurrentSession()
    {
        var first = await _factory.CreateClinicAsync();
        var second = await _factory.LoginAsync(first.Email, first.ClinicId);

        Assert.Equal(HttpStatusCode.NoContent, (await first.Client.PostAsync("/api/auth/logout", null)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(first.Tokens.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetClinicAsync(first.Client, first.ClinicId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetClinicAsync(second.Client, first.ClinicId)).StatusCode);
    }

    [Fact]
    public async Task LogoutAll_ShouldEndEverySession()
    {
        var first = await _factory.CreateClinicAsync();
        var second = await _factory.LoginAsync(first.Email, first.ClinicId);

        await first.Client.PostAsync("/api/auth/logout-all", null);

        Assert.Equal(HttpStatusCode.Unauthorized, (await GetClinicAsync(second.Client, first.ClinicId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(second.Tokens.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_ShouldReplacePasswordAndEndOtherSessions()
    {
        var current = await _factory.CreateClinicAsync();
        var other = await _factory.LoginAsync(current.Email, current.ClinicId);

        var wrong = await current.Client.PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = "Senha-Errada-1", newPassword = NewPassword });
        var weak = await current.Client.PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = ApiFactory.Password, newPassword = "fraca" });
        var changed = await current.Client.PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = ApiFactory.Password, newPassword = NewPassword });

        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetClinicAsync(current.Client, current.ClinicId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetClinicAsync(other.Client, current.ClinicId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await LoginAsync(current.Email, ApiFactory.Password, current.ClinicId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(current.Email, NewPassword, current.ClinicId)).StatusCode);
    }
}
