using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Tests.Unit.Infrastructure.Persistence;

public class AppointmentPersistenceTests
{
    [Fact]
    public async Task SaveAppointment_ShouldPersistWithRelationships()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var context = database.Context;
        var data = await TestData.SeedAsync(context);

        var start = new DateTime(2026, 12, 10, 13, 0, 0, DateTimeKind.Utc);
        var appointment = new Appointment(
            data.Patient.PatientId,
            data.Contact.ContactId,
            data.Professional.ProfessionalId,
            data.Service.ServiceId,
            start,
            start.Add(data.Service.Duration));

        context.Appointments.Add(appointment);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var saved = await context.Appointments
            .Include(a => a.Patient)
            .Include(a => a.Professional)
            .Include(a => a.Service)
            .SingleAsync(a => a.AppointmentId == appointment.AppointmentId);

        Assert.Equal(AppointmentStatus.Pending, saved.Status);
        Assert.Equal(start, saved.StartAt);
        Assert.Equal(DateTimeKind.Utc, saved.StartAt.Kind);
        Assert.Equal(DateTimeKind.Utc, saved.HoldExpiresAt.Kind);
        Assert.Equal("Maria", saved.Patient.FirstName);
        Assert.Equal("Ana", saved.Professional.FirstName);
        Assert.Equal("Limpeza de pele", saved.Service.Name);
    }

    [Fact]
    public async Task CancelAppointment_ShouldPersistCancellationSource()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var context = database.Context;
        var data = await TestData.SeedAsync(context);

        var start = new DateTime(2026, 12, 10, 13, 0, 0, DateTimeKind.Utc);
        var appointment = new Appointment(
            data.Patient.PatientId, data.Contact.ContactId, data.Professional.ProfessionalId,
            data.Service.ServiceId, start, start.AddMinutes(40));
        appointment.Cancel(CancellationSource.Clinic);

        context.Appointments.Add(appointment);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var saved = await context.Appointments.SingleAsync();

        Assert.Equal(AppointmentStatus.Cancelled, saved.Status);
        Assert.Equal(CancellationSource.Clinic, saved.CancelledBy);
    }

    [Fact]
    public async Task SaveContact_WithDuplicatePhone_ShouldFail()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var context = database.Context;

        context.Contacts.Add(new Contact("+5511999999999"));
        await context.SaveChangesAsync();

        context.Contacts.Add(new Contact("+5511999999999"));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }
}
