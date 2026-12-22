using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.BackgroundJobs;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace ClinicAgent.Tests.Integration.Api;

// O alcance do banco nasce fechado: uma falha de injeção ou de contexto dá erro, nunca dados de todos.
public class ClinicScopeTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private sealed class FactoryWithoutScope(string environment) : ApiFactory
    {
        protected override string EnvironmentName => environment;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.RemoveAll<IClinicScope>());
        }
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public void MissingClinicScopeRegistration_ShouldPreventStartup(string environment)
    {
        using var broken = new FactoryWithoutScope(environment);

        var exception = Record.Exception(() => broken.CreateClient());

        Assert.NotNull(exception);
        Assert.Contains(nameof(IClinicScope), exception.ToString());
    }

    [Fact]
    public void AppDbContext_WithoutScope_ShouldNotBeCreated() =>
        Assert.Throws<ArgumentNullException>(() =>
            new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite().Options, null!));

    [Fact]
    public async Task OutsideRequest_WithoutSystemAccess_ShouldFailInsteadOfShowingEverything()
    {
        await factory.CreateClinicAsync();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Clinics.ToListAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Appointments.ToListAsync());
    }

    [Fact]
    public async Task SystemScope_ShouldSeeAllClinicsOnlyInItself()
    {
        var a = await factory.CreateClinicAsync();
        var b = await factory.CreateClinicAsync();

        using var system = factory.Services.CreateSystemScope();
        var ids = await system.ServiceProvider.GetRequiredService<AppDbContext>().Clinics.Select(c => c.ClinicId).ToListAsync();
        Assert.Contains(a.ClinicId, ids);
        Assert.Contains(b.ClinicId, ids);

        using var other = factory.Services.CreateScope();
        Assert.False(other.ServiceProvider.GetRequiredService<IClinicScope>().SeesAllClinics);
    }

    [Fact]
    public async Task SystemScope_InsideRequest_ShouldNotWidenAccess()
    {
        await factory.CreateClinicAsync();
        var accessor = factory.Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext();

        try
        {
            using var scope = factory.Services.CreateSystemScope();

            Assert.False(scope.ServiceProvider.GetRequiredService<IClinicScope>().SeesAllClinics);
            Assert.Empty(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Clinics.ToListAsync());
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    private sealed class ErrorCollector : ILogger<ScheduledJobsWorker>
    {
        public List<string> Errors { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (level >= LogLevel.Error)
                Errors.Add($"{formatter(state, exception)} {exception}");
        }
    }

    // As rotinas automáticas pedem o acesso do sistema e continuam cuidando de todas as clínicas.
    [Fact]
    public async Task ScheduledJobs_ShouldRunForEveryClinic()
    {
        var holds = new List<Guid>();

        foreach (var phone in new[] { "+5511966660001", "+5511966660002" })
        {
            var clinicId = (await factory.CreateClinicAsync()).ClinicId;
            var professional = new Professional(clinicId, "Ana", "Souza", "Estética", "ana@clinica.com");
            var service = new Service(clinicId, "Limpeza", 60, 100m);
            var contact = new Contact(phone);
            var patient = new Patient("Maria", "Silva", $"hmac{phone}", "cifrado");
            patient.AssignToClinic(clinicId);

            // Reserva feita há uma hora: já venceu.
            var start = DateTime.UtcNow.AddDays(3);
            var hold = new Appointment(patient.PatientId, contact.ContactId, professional.ProfessionalId,
                service.ServiceId, start, start.AddHours(1), DateTime.UtcNow.AddHours(-1));
            holds.Add(hold.AppointmentId);

            using var seed = factory.Services.CreateSystemScope();
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AddRange(professional, service, contact, patient, hold);
            await db.SaveChangesAsync();
        }

        var logger = new ErrorCollector();
        using var worker = new ScheduledJobsWorker(
            factory.Services.GetRequiredService<IServiceScopeFactory>(), logger, TimeSpan.FromMinutes(1));
        await worker.RunOnceAsync(CancellationToken.None);

        Assert.Empty(logger.Errors);
        using var scope = factory.Services.CreateSystemScope();
        Assert.Equal(2, await scope.ServiceProvider.GetRequiredService<AppDbContext>().Appointments
            .CountAsync(a => holds.Contains(a.AppointmentId) && a.Status == AppointmentStatus.Expired));
    }
}
