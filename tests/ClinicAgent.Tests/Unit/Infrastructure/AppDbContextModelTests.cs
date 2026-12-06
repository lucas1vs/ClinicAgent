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
        Assert.NotNull(context.Model.FindEntityType(typeof(Clinic)));
        Assert.NotNull(context.Model.FindEntityType(typeof(Service)));
        Assert.NotNull(context.Model.FindEntityType(typeof(WorkingHours)));
        Assert.NotNull(context.Model.FindEntityType(typeof(EmailVerification)));
        Assert.NotNull(context.Model.FindEntityType(typeof(ScheduleBlock)));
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

    [Fact]
    public void Service_PriceShouldHaveTwoDecimalPlaces()
    {
        using var context = CreateContext();

        var price = context.Model.FindEntityType(typeof(Service))!
            .FindProperty(nameof(Service.Price))!;

        Assert.Equal(10, price.GetPrecision());
        Assert.Equal(2, price.GetScale());
    }

    [Fact]
    public void Keys_ShouldBeGeneratedByTheEntities()
    {
        using var context = CreateContext();

        foreach (var entityType in context.Model.GetEntityTypes())
        {
            var key = entityType.FindPrimaryKey()!.Properties.Single();

            Assert.Equal(Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never, key.ValueGenerated);
        }
    }
}
