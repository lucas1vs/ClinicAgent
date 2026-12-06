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

        var patient = new Patient("Maria", "Silva", "hmac", "encrypted");
        var contact = new Contact("+5511999999999");
        var professional = new Professional("Ana", "Souza", "Dermatologia", "ana@clinica.com");

        context.AddRange(patient, contact, professional);
        await context.SaveChangesAsync();

        var start = new DateTime(2026, 12, 10, 13, 0, 0, DateTimeKind.Utc);
        var appointment = new Appointment(
            patient.PatientId,
            contact.ContactId,
            professional.ProfessionalId,
            start,
            start.AddMinutes(30));

        context.Appointments.Add(appointment);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var saved = await context.Appointments
            .Include(a => a.Patient)
            .Include(a => a.Professional)
            .SingleAsync(a => a.AppointmentId == appointment.AppointmentId);

        Assert.Equal(AppointmentStatus.Pending, saved.Status);
        Assert.Equal(start, saved.StartAt);
        Assert.Equal(DateTimeKind.Utc, saved.StartAt.Kind);
        Assert.Equal("Maria", saved.Patient.FirstName);
        Assert.Equal("Ana", saved.Professional.FirstName);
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
