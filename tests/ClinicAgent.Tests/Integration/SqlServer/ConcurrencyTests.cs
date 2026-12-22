using System.Net;
using System.Net.Http.Json;
using ClinicAgent.API.DTOs.Auth;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Tests.Integration.Api;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Tests.Integration.SqlServer;

// Requisições HTTP simultâneas contra um SQL Server real. O SaveBarrier faz todas lerem e validarem antes
// de qualquer uma gravar, que é a pior ordem possível.
public class ConcurrencyTests(SqlServerApiFactory factory) : IClassFixture<SqlServerApiFactory>
{
    [SqlServerTheory]
    [InlineData("desativar", "desativar")]
    [InlineData("rebaixar", "rebaixar")]
    [InlineData("desativar", "rebaixar")]
    public async Task TwoAdminsRemovingEachOther_ShouldAlwaysKeepOne(string firstAction, string secondAction)
    {
        var first = await factory.CreateClinicAsync();
        var second = await factory.AddUserAsync(first, "ClinicAdmin");

        factory.Barrier.Arm<ClinicMembership>(participants: 2);
        var responses = await Task.WhenAll(
            RemoveAdminAsync(first, second, firstAction),
            RemoveAdminAsync(second, first, secondAction));

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());

        await using var db = factory.Database.CreateContext();
        var admin = Assert.Single(await db.ClinicMemberships
            .Where(m => m.ClinicId == first.ClinicId && m.IsActive && m.Role == ClinicRole.ClinicAdmin)
            .ToListAsync());

        // Quem conseguiu remover o outro é quem ficou, e continua administrando a clínica.
        var winner = responses[0].StatusCode == HttpStatusCode.NoContent ? first : second;
        Assert.Equal(winner.UserId, admin.UserId);
        Assert.Equal(HttpStatusCode.OK, (await winner.Client.GetAsync($"/api/clinics/{first.ClinicId}/users")).StatusCode);
    }

    private static Task<HttpResponseMessage> RemoveAdminAsync(StaffLogin author, StaffLogin target, string action)
    {
        var url = $"/api/clinics/{author.ClinicId}/users/{target.UserId}";

        return action == "desativar"
            ? author.Client.DeleteAsync(url)
            : author.Client.PutAsJsonAsync($"{url}/role", new { role = "Receptionist" });
    }

    [SqlServerTheory]
    [InlineData(2)]
    [InlineData(5)]
    public async Task SimultaneousRefreshes_ShouldRotateOnceAndRevokeTheSession(int requests)
    {
        var admin = await factory.CreateClinicAsync();
        var otherSession = await factory.LoginAsync(admin.Email, admin.ClinicId);
        using var anonymous = factory.CreateClient();

        Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
            anonymous.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });

        factory.Barrier.Arm<RefreshToken>(participants: requests);
        var responses = await Task.WhenAll(
            Enumerable.Range(0, requests).Select(_ => RefreshAsync(admin.Tokens.RefreshToken)));

        // Só uma troca acontece; as outras contam como reutilização.
        var rotated = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(requests - 1, responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));

        // A sessão inteira cai, inclusive para quem ganhou a corrida.
        var tokens = (await rotated.Content.ReadFromJsonAsync<AuthResponse>())!;
        var url = $"/api/clinics/{admin.ClinicId}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(tokens.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await factory.CreateClientWithToken(tokens.AccessToken).GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.Client.GetAsync(url)).StatusCode);

        // As outras sessões do mesmo usuário continuam.
        Assert.Equal(HttpStatusCode.OK, (await otherSession.Client.GetAsync(url)).StatusCode);

        await using var db = factory.Database.CreateContext();
        var sessions = await db.UserSessions.Where(s => s.UserId == admin.UserId).ToListAsync();
        var revoked = Assert.Single(sessions, s => s.RevokedAt is not null);
        Assert.Equal(2, sessions.Count);
        Assert.Equal(2, await db.RefreshTokens.CountAsync(t => t.UserSessionId == revoked.UserSessionId));
    }
}
