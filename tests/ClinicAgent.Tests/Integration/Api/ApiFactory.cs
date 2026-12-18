using ClinicAgent.Application.Abstractions.Services;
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

    public FakeEmailService Email { get; } = new();

    protected virtual string EnvironmentName => "Testing";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);

        // Chaves só de teste; em produção vêm de user-secrets ou variáveis de ambiente.
        builder.UseSetting("BackgroundJobs:Enabled", "false");
        builder.UseSetting("Database:ApplyMigrationsOnStartup", "false");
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

            _connection.Open();

            services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _connection.Dispose();
    }
}

// Mesma API, mas em ambiente de desenvolvimento (libera as rotas de diagnóstico).
// O appsettings.Development.json deixa Ai:Model vazio para cada dev preencher; aqui vai um nome de teste.
public sealed class DevelopmentApiFactory : ApiFactory
{
    protected override string EnvironmentName => "Development";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Ai:Model", "modelo-de-teste");
    }
}
