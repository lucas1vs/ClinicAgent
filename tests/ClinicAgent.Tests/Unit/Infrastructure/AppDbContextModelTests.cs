using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Tests.Unit.Infrastructure;

public class AppDbContextModelTests
{
    // Usa o provider do SQL Server só para montar o modelo; nenhuma conexão é aberta.
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=localhost;Database=ClinicAgentModelTests;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        return new AppDbContext(options);
    }

    [Fact]
    public void Model_ShouldContainAllEntities()
    {
        using var context = CreateContext();

        Assert.NotNull(context.Model.FindEntityType(typeof(Patient)));
        Assert.NotNull(context.Model.FindEntityType(typeof(Contact)));
        Assert.NotNull(context.Model.FindEntityType(typeof(Professional)));
        Assert.NotNull(context.Model.FindEntityType(typeof(Appointment)));
        Assert.NotNull(context.Model.FindEntityType(typeof(PatientContactAuthorization)));
    }

    [Fact]
    public void Patient_ShouldHaveUniqueCpfHmac()
    {
        using var context = CreateContext();

        var index = context.Model.FindEntityType(typeof(Patient))!
            .GetIndexes()
            .Single(i => i.Properties.Any(p => p.Name == nameof(Patient.CpfHmac)));

        Assert.True(index.IsUnique);
    }

    [Fact]
    public void Appointment_ShouldNotAllowTwoActiveAppointmentsAtSameTimeForProfessional()
    {
        using var context = CreateContext();

        var index = context.Model.FindEntityType(typeof(Appointment))!
            .GetIndexes()
            .Single(i => i.Properties.Select(p => p.Name).SequenceEqual(
                [nameof(Appointment.ProfessionalId), nameof(Appointment.StartAt)]));

        Assert.True(index.IsUnique);
        Assert.Equal("[Status] IN (0, 1)", index.GetFilter());
    }
}
