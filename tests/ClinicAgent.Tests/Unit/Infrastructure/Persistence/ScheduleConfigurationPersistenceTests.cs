using ClinicAgent.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Tests.Unit.Infrastructure.Persistence;

public class ScheduleConfigurationPersistenceTests
{
    [Fact]
    public async Task SaveWorkingHours_ShouldLoadWithProfessional()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var context = database.Context;
        var data = await TestData.SeedAsync(context);

        data.Professional.AddWorkingHours(DayOfWeek.Monday, new TimeOnly(8, 0), new TimeOnly(12, 0));
        data.Professional.AddWorkingHours(DayOfWeek.Monday, new TimeOnly(13, 0), new TimeOnly(18, 0));
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var professional = await context.Professionals
            .Include(p => p.WorkingHours)
            .SingleAsync();

        Assert.Equal(2, professional.WorkingHours.Count);
        Assert.Contains(professional.WorkingHours, w => w.StartTime == new TimeOnly(13, 0));
    }

    [Fact]
    public async Task SaveScheduleBlock_ShouldKeepUtcDates()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var context = database.Context;
        var data = await TestData.SeedAsync(context);

        var start = new DateTime(2026, 12, 10, 11, 0, 0, DateTimeKind.Utc);
        context.ScheduleBlocks.Add(new ScheduleBlock(data.Professional.ProfessionalId, start, start.AddHours(10), "Imprevisto"));
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var block = await context.ScheduleBlocks.SingleAsync();

        Assert.Equal(start, block.StartAt);
        Assert.Equal(DateTimeKind.Utc, block.StartAt.Kind);
    }

    [Fact]
    public async Task SaveService_WithDuplicateNameInSameClinic_ShouldFail()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var context = database.Context;
        var data = await TestData.SeedAsync(context);

        context.Services.Add(new Service(data.Clinic.ClinicId, "Limpeza de pele", 60, 200m));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task SavePatient_ShouldPersistEmailAndBirthDate()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var context = database.Context;

        var patient = new Patient("Joao", "Silva", "hmac-joao", "encrypted");
        patient.SetEmail("joao@email.com");
        patient.SetBirthDate(new DateOnly(2015, 3, 20), new DateOnly(2026, 12, 10));
        context.Patients.Add(patient);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var saved = await context.Patients.SingleAsync();

        Assert.Equal("joao@email.com", saved.Email);
        Assert.Equal(new DateOnly(2015, 3, 20), saved.BirthDate);
        Assert.True(saved.IsMinor(new DateOnly(2026, 12, 10)));
    }
}
