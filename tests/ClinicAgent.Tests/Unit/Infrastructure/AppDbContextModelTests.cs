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

        return new AppDbContext(options, TestClinicScope.AllClinics);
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
    public void Patient_ShouldHaveUniqueCpfHmacPerClinic()
    {
        using var context = CreateContext();

        var index = context.Model.FindEntityType(typeof(Patient))!
            .GetIndexes()
            .Single(i => i.Properties.Any(p => p.Name == nameof(Patient.CpfHmac)));

        Assert.True(index.IsUnique);
        Assert.Equal([nameof(Patient.ClinicId), nameof(Patient.CpfHmac)], index.Properties.Select(p => p.Name));
    }

    // Uma entidade nova ligada a uma clínica precisa entrar no filtro ou ser listada aqui, com motivo.
    [Fact]
    public void ClinicEntities_ShouldHaveClinicFilter()
    {
        using var context = CreateContext();
        Type[] withoutFilter =
        [
            typeof(Contact), // só um telefone, compartilhado entre clínicas
            typeof(ClinicMembership), typeof(UserSession), typeof(RefreshToken) // usados antes de haver clínica ativa
        ];

        var missing = context.Model.GetEntityTypes()
            .Where(e => e.ClrType.Namespace == typeof(Clinic).Namespace)
            .Where(e => e.GetDeclaredQueryFilters().Count == 0)
            .Select(e => e.ClrType);

        Assert.Equal(withoutFilter.OrderBy(t => t.Name), missing.OrderBy(t => t.Name));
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

        // As tabelas do Identity têm chaves próprias (compostas ou numéricas).
        foreach (var entityType in context.Model.GetEntityTypes()
            .Where(e => e.ClrType.Namespace == typeof(Clinic).Namespace))
        {
            var key = entityType.FindPrimaryKey()!.Properties.Single();

            Assert.Equal(Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never, key.ValueGenerated);
        }
    }
}
