using System.Net.Http.Headers;
using System.Net.Http.Json;
using ClinicAgent.API.DTOs.Auth;
using ClinicAgent.API.DTOs.ClinicUsers;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Application.UseCases.ClinicUsers;
using ClinicAgent.Infrastructure.Persistence.Context;
using ClinicAgent.Tests.Unit.Application.UseCases;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ClinicAgent.Tests.Integration.Api;

// Sobe a API de verdade, trocando o SQL Server por SQLite em memória.
public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public const string Password = "Senha-Forte-123";
    public const string JwtKey = "chave-de-teste-com-mais-de-32-bytes-0123456789";

    private static int _sequence;

    public FakeEmailService Email { get; } = new();

    protected virtual string EnvironmentName => "Testing";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);

        // Chaves só de teste; em produção vêm de user-secrets ou variáveis de ambiente.
        builder.UseSetting("BackgroundJobs:Enabled", "false");
        builder.UseSetting("Database:ApplyMigrationsOnStartup", "false");
        builder.UseSetting("Jwt:SigningKey", JwtKey);
        builder.UseSetting("Security:VerificationCodeSecret", new string('t', 32));
        builder.UseSetting("Security:CpfHmacKey", Convert.ToBase64String(new byte[32]));
        builder.UseSetting("Security:CpfEncryptionKey", Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray()));
        builder.UseSetting("Security:TokenEncryptionKey", Convert.ToBase64String(Enumerable.Repeat((byte)9, 32).ToArray()));

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailService>();
            services.AddSingleton<IEmailService>(Email);

            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<DbContextOptions>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();

            services.AddDbContext<AppDbContext>(ConfigureDatabase);

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            CreateDatabase(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        });
    }

    protected virtual void ConfigureDatabase(DbContextOptionsBuilder options) => ConfigureSqlite(options);

    protected void ConfigureSqlite(DbContextOptionsBuilder options)
    {
        _connection.Open();
        options.UseSqlite(_connection);
    }

    protected virtual void CreateDatabase(AppDbContext context) => context.Database.EnsureCreated();

    // Clínica nova com o primeiro administrador, pelo mesmo caminho da produção (Bootstrap), e login real.
    // clinicId: cria o administrador de uma clínica que já existe.
    public async Task<StaffLogin> CreateClinicAsync(Guid? clinicId = null)
    {
        var n = Interlocked.Increment(ref _sequence);
        var email = $"admin{n}@clinica.com";

        using var scope = Services.CreateSystemScope();
        var result = await scope.ServiceProvider.GetRequiredService<BootstrapAdminUseCase>().ExecuteAsync(new BootstrapOptions
        {
            AdminEmail = email,
            AdminName = $"Admin {n}",
            AdminPassword = Password,
            ClinicId = clinicId,
            ClinicName = $"Clínica {n}",
            ClinicPhoneNumber = $"+55119{n:D8}",
            ClinicAddress = "Rua A, 100"
        });

        Assert.True(result.AdminCreated);
        return await LoginAsync(email, result.ClinicId);
    }

    public async Task<StaffLogin> LoginAsync(string email, Guid clinicId, string password = Password)
    {
        var response = await CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password, clinicId });
        response.EnsureSuccessStatusCode();

        return new StaffLogin(
            email, clinicId, (await response.Content.ReadFromJsonAsync<AuthResponse>())!, this);
    }

    // Usuário criado pela rota de gestão da clínica e já logado.
    public async Task<StaffLogin> AddUserAsync(StaffLogin admin, string role = "Receptionist")
    {
        var email = $"equipe{Interlocked.Increment(ref _sequence)}@clinica.com";
        var response = await admin.Client.PostAsJsonAsync($"/api/clinics/{admin.ClinicId}/users",
            new { email, fullName = "Pessoa da Equipe", password = Password, role });
        response.EnsureSuccessStatusCode();
        Assert.Equal(email, (await response.Content.ReadFromJsonAsync<ClinicUserResponse>())!.Email);

        return await LoginAsync(email, admin.ClinicId);
    }

    public HttpClient CreateClientWithToken(string accessToken)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _connection.Dispose();
    }
}

// Alguém da equipe logado numa clínica. Client já envia o token de acesso.
public sealed class StaffLogin(string email, Guid clinicId, AuthResponse tokens, ApiFactory factory)
{
    public string Email => email;
    public Guid ClinicId => clinicId;
    public Guid UserId => tokens.UserId;
    public AuthResponse Tokens => tokens;
    public HttpClient Client { get; } = factory.CreateClientWithToken(tokens.AccessToken);
}

// Mesma API, mas em ambiente de desenvolvimento (libera as rotas de diagnóstico).
public sealed class DevelopmentApiFactory : ApiFactory
{
    protected override string EnvironmentName => "Development";
}
