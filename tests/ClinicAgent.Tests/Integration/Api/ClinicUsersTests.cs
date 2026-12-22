using System.Net;
using System.Net.Http.Json;
using ClinicAgent.API.DTOs.Clinics;
using ClinicAgent.API.DTOs.ClinicUsers;
using ClinicAgent.Application.UseCases.ClinicUsers;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicAgent.Tests.Integration.Api;

public class ClinicUsersTests : IClassFixture<ApiFactory>
{
    private const string NewPassword = "Outra-Senha-456";

    private readonly ApiFactory _factory;

    public ClinicUsersTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static string UsersOf(StaffLogin login) => $"/api/clinics/{login.ClinicId}/users";

    private static async Task ChangePasswordAsync(StaffLogin login) =>
        (await login.Client.PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = ApiFactory.Password, newPassword = NewPassword })).EnsureSuccessStatusCode();

    [Fact]
    public async Task List_ShouldShowOnlyUsersOfTheClinic()
    {
        var admin = await _factory.CreateClinicAsync();
        var receptionist = await _factory.AddUserAsync(admin);
        await _factory.CreateClinicAsync();

        var users = await admin.Client.GetFromJsonAsync<List<ClinicUserResponse>>(UsersOf(admin));

        Assert.Equal(
            new[] { admin.UserId, receptionist.UserId }.Order(), users!.Select(u => u.UserId).Order());
        Assert.Equal("Receptionist", users!.Single(u => u.UserId == receptionist.UserId).Role);
    }

    [Fact]
    public async Task Create_InvalidData_ShouldFailWithoutLeavingUserBehind()
    {
        var admin = await _factory.CreateClinicAsync();

        async Task<HttpStatusCode> CreateAsync(object body) =>
            (await admin.Client.PostAsJsonAsync(UsersOf(admin), body)).StatusCode;

        Assert.Equal(HttpStatusCode.BadRequest,
            await CreateAsync(new { email = "nova@x.com", fullName = "Nova", password = "fraca", role = "Receptionist" }));
        Assert.Equal(HttpStatusCode.BadRequest,
            await CreateAsync(new { email = "nova@x.com", fullName = "Nova", password = ApiFactory.Password }));
        Assert.Equal(HttpStatusCode.BadRequest,
            await CreateAsync(new { email = "nova@x.com", fullName = "Nova", password = ApiFactory.Password, role = "Dono" }));
        Assert.Equal(HttpStatusCode.BadRequest,
            await CreateAsync(new { email = "sem-arroba", fullName = "Nova", password = ApiFactory.Password, role = "Receptionist" }));
        Assert.Equal(HttpStatusCode.Conflict,
            await CreateAsync(new { email = admin.Email.ToUpperInvariant(), fullName = "Nova", password = ApiFactory.Password, role = "Receptionist" }));

        Assert.Single((await admin.Client.GetFromJsonAsync<List<ClinicUserResponse>>(UsersOf(admin)))!);
    }

    [Fact]
    public async Task Deactivate_ShouldEndAccessImmediately_AndAssociationShouldRestoreIt()
    {
        var admin = await _factory.CreateClinicAsync();
        var user = await _factory.AddUserAsync(admin);

        var response = await admin.Client.DeleteAsync($"{UsersOf(admin)}/{user.UserId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await user.Client.GetAsync($"/api/clinics/{admin.ClinicId}")).StatusCode);
        var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/auth/refresh",
            new { refreshToken = user.Tokens.RefreshToken })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/auth/login",
            new { email = user.Email, password = ApiFactory.Password, clinicId = admin.ClinicId })).StatusCode);

        var restored = await admin.Client.PostAsJsonAsync($"{UsersOf(admin)}/associations",
            new { email = user.Email, role = "Receptionist" });

        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        await _factory.LoginAsync(user.Email, admin.ClinicId);

        // A sessão antiga continua encerrada.
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await user.Client.GetAsync($"/api/clinics/{admin.ClinicId}")).StatusCode);
    }

    [Fact]
    public async Task ChangeRole_ShouldInvalidateOldTokenAndApplyOnRefresh()
    {
        var admin = await _factory.CreateClinicAsync();
        var user = await _factory.AddUserAsync(admin);

        var response = await admin.Client.PutAsJsonAsync($"{UsersOf(admin)}/{user.UserId}/role", new { role = "ClinicAdmin" });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await user.Client.GetAsync($"/api/clinics/{admin.ClinicId}")).StatusCode);

        var promoted = await _factory.LoginAsync(user.Email, admin.ClinicId);
        Assert.Equal("ClinicAdmin", promoted.Tokens.Role);
        Assert.Equal(HttpStatusCode.OK, (await promoted.Client.GetAsync(UsersOf(admin))).StatusCode);
    }

    [Fact]
    public async Task LastAdmin_ShouldNotBeRemovedOrDemoted()
    {
        var admin = await _factory.CreateClinicAsync();
        var second = await _factory.AddUserAsync(admin, "ClinicAdmin");

        // Um administrador com a conta desativada não conta.
        await SetUserActiveAsync(second.UserId, false);
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.Client.DeleteAsync($"{UsersOf(admin)}/{admin.UserId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.Client.PutAsJsonAsync($"{UsersOf(admin)}/{admin.UserId}/role", new { role = "Receptionist" })).StatusCode);

        await SetUserActiveAsync(second.UserId, true);
        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.Client.DeleteAsync($"{UsersOf(admin)}/{admin.UserId}")).StatusCode);

        second = await _factory.LoginAsync(second.Email, admin.ClinicId);
        Assert.Equal(HttpStatusCode.Conflict,
            (await second.Client.DeleteAsync($"{UsersOf(admin)}/{second.UserId}")).StatusCode);
    }

    private async Task SetUserActiveAsync(Guid userId, bool active)
    {
        using var scope = _factory.Services.CreateSystemScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, active));
    }

    [Fact]
    public async Task UserInTwoClinics_ShouldHaveIndependentRolesAndAccess()
    {
        var clinicA = await _factory.CreateClinicAsync();
        var clinicB = await _factory.CreateClinicAsync();
        var user = await _factory.AddUserAsync(clinicA, "ClinicAdmin");
        var association = new { email = user.Email, role = "Receptionist" };

        // O administrador de A ainda sabe a senha inicial: B não aceita a conta assim.
        Assert.Equal(HttpStatusCode.Conflict,
            (await clinicB.Client.PostAsJsonAsync($"{UsersOf(clinicB)}/associations", association)).StatusCode);

        await ChangePasswordAsync(user);
        Assert.Equal(HttpStatusCode.OK,
            (await clinicB.Client.PostAsJsonAsync($"{UsersOf(clinicB)}/associations", association)).StatusCode);

        var inA = await _factory.LoginAsync(user.Email, clinicA.ClinicId, NewPassword);
        var inB = await _factory.LoginAsync(user.Email, clinicB.ClinicId, NewPassword);

        Assert.Equal("ClinicAdmin", inA.Tokens.Role);
        Assert.Equal("Receptionist", inB.Tokens.Role);

        // Cada token só vale na clínica em que o login foi feito.
        Assert.Equal(HttpStatusCode.OK, (await inA.Client.GetAsync(UsersOf(clinicA))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await inA.Client.GetAsync(UsersOf(clinicB))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await inB.Client.GetAsync(UsersOf(clinicB))).StatusCode);

        // Sair de B não mexe em A.
        await clinicB.Client.DeleteAsync($"{UsersOf(clinicB)}/{user.UserId}");
        Assert.Equal(HttpStatusCode.Unauthorized, (await inB.Client.GetAsync($"/api/clinics/{clinicB.ClinicId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await inA.Client.GetAsync($"/api/clinics/{clinicA.ClinicId}")).StatusCode);
    }

    [Fact]
    public async Task Associate_UnknownUser_ShouldReturn404()
    {
        var admin = await _factory.CreateClinicAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await admin.Client.PostAsJsonAsync($"{UsersOf(admin)}/associations",
            new { email = "ninguem@clinica.com", role = "Receptionist" })).StatusCode);
    }

    [Fact]
    public async Task NewClinic_ShouldBelongToCreatorAndRequireNewLogin()
    {
        var admin = await _factory.CreateClinicAsync();
        var body = new { name = "Filial", phoneNumber = "+5511988880001", address = "Rua B, 2" };

        Assert.Equal(HttpStatusCode.Conflict, (await admin.Client.PostAsJsonAsync("/api/clinics", body)).StatusCode);
        await ChangePasswordAsync(admin);
        var created = await admin.Client.PostAsJsonAsync("/api/clinics", body);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var clinic = (await created.Content.ReadFromJsonAsync<ClinicResponse>())!;
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Client.GetAsync($"/api/clinics/{clinic.ClinicId}")).StatusCode);

        var inNew = await _factory.LoginAsync(admin.Email, clinic.ClinicId, NewPassword);
        Assert.Equal("ClinicAdmin", inNew.Tokens.Role);
        Assert.Equal(HttpStatusCode.OK, (await inNew.Client.GetAsync($"/api/clinics/{clinic.ClinicId}")).StatusCode);
    }

    [Fact]
    public async Task Bootstrap_WhenClinicAlreadyHasAdmin_ShouldChangeNothing()
    {
        var admin = await _factory.CreateClinicAsync();

        using var scope = _factory.Services.CreateSystemScope();
        var result = await scope.ServiceProvider.GetRequiredService<BootstrapAdminUseCase>().ExecuteAsync(new BootstrapOptions
        {
            AdminEmail = "invasor@clinica.com",
            AdminPassword = ApiFactory.Password,
            ClinicId = admin.ClinicId
        });

        Assert.False(result.AdminCreated);
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users
            .AnyAsync(u => u.Email == "invasor@clinica.com"));
    }
}
