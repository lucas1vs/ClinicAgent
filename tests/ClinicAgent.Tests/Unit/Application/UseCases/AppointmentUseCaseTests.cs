using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Application.UseCases.Appointments;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using static ClinicAgent.Tests.Unit.Application.Scheduling.SchedulingTestContext;

namespace ClinicAgent.Tests.Unit.Application.UseCases;

public class AppointmentUseCaseTests
{
    [Fact]
    public async Task Book_WithFreeSlot_ShouldCreatePendingAppointmentWithServiceDuration()
    {
        await using var ctx = await CreateAsync();

        var appointment = await ctx.BookAsync(Local(Tuesday, 9));

        Assert.Equal(AppointmentStatus.Pending, appointment.Status);
        Assert.Equal(Local(Tuesday, 10), appointment.EndAt);
    }

    [Fact]
    public async Task Book_SameSlotTwice_ShouldFail()
    {
        await using var ctx = await CreateAsync();
        await ctx.BookAsync(Local(Tuesday, 9));

        await Assert.ThrowsAsync<InvalidOperationException>(() => ctx.BookAsync(Local(Tuesday, 9)));
    }

    [Fact]
    public async Task Book_WithLessThanFiveHoursNotice_ShouldFail()
    {
        await using var ctx = await CreateAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => ctx.BookAsync(Local(Monday, 13)));
    }

    [Fact]
    public async Task Book_OutsideWorkingHours_ShouldFail()
    {
        await using var ctx = await CreateAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => ctx.BookAsync(Local(Tuesday, 12)));
    }

    [Fact]
    public async Task Book_WithUnverifiedEmail_ShouldFail()
    {
        await using var ctx = await CreateAsync();
        ctx.Patient.SetEmail("novo@email.com");
        await ctx.Context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ctx.BookAsync(Local(Tuesday, 9)));

        Assert.Contains("e-mail", exception.Message);
    }

    private static Task ClearPrivacyAcceptanceAsync(Scheduling.SchedulingTestContext ctx) =>
        ctx.Context.Patients.ExecuteUpdateAsync(s => s.SetProperty(p => p.PrivacyAcceptedAt, (DateTime?)null));

    [Fact]
    public async Task Book_WithoutPrivacyAcceptance_ShouldFailUntilItIsRecorded()
    {
        await using var ctx = await CreateAsync();
        await ClearPrivacyAcceptanceAsync(ctx);
        await using var request = ctx.WithNewContext();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => request.BookAsync(Local(Tuesday, 9)));
        Assert.Contains("aviso de privacidade", exception.Message);
        Assert.Empty(await request.Context.Appointments.ToListAsync());

        var patient = await request.Context.Patients.SingleAsync();
        patient.AcceptPrivacyNotice(ctx.Time.GetUtcNow().UtcDateTime);
        await request.Context.SaveChangesAsync();

        Assert.Equal(AppointmentStatus.Pending, (await request.BookAsync(Local(Tuesday, 9))).Status);
    }

    [Fact]
    public async Task ExistingAppointment_WithoutPrivacyAcceptance_ShouldStillConfirmRescheduleAndCancel()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAsync(Local(Tuesday, 9));
        await ClearPrivacyAcceptanceAsync(ctx);
        await using var request = ctx.WithNewContext();
        var contactId = ctx.Contact.ContactId;

        await request.Confirm.ExecuteAsync(appointment.AppointmentId, contactId);
        var moved = await request.Reschedule.ExecuteAsync(appointment.AppointmentId, contactId, Local(Tuesday, 14));
        await request.Cancel.ExecuteAsync(moved.AppointmentId, contactId);

        Assert.Equal(AppointmentStatus.Cancelled,
            (await request.Context.Appointments.SingleAsync(a => a.AppointmentId == moved.AppointmentId)).Status);
    }

    [Fact]
    public async Task Book_MinorDependentWithoutEmail_ShouldSucceed()
    {
        await using var ctx = await CreateAsync();
        var child = new Patient("Pedro", "Silva", "hmac-pedro", "encrypted-pedro");
        child.AssignToClinic(ctx.Clinic.ClinicId);
        child.SetBirthDate(new DateOnly(2018, 3, 2), Monday);
        child.AcceptPrivacyNotice(ctx.Time.GetUtcNow().UtcDateTime);
        var authorization = new PatientContactAuthorization(child.PatientId, ctx.Contact.ContactId, ctx.Contact.ContactId);
        authorization.Accept();
        ctx.Context.AddRange(child, authorization);
        await ctx.Context.SaveChangesAsync();

        var appointment = await ctx.Book.ExecuteAsync(new BookAppointmentCommand(
            child.PatientId, ctx.Contact.ContactId, ctx.Professional.ProfessionalId,
            ctx.Service.ServiceId, Local(Tuesday, 9)));

        Assert.Equal(child.PatientId, appointment.PatientId);
    }

    [Fact]
    public async Task Book_FromUnauthorizedContact_ShouldFail()
    {
        await using var ctx = await CreateAsync();
        var stranger = new Contact("+5511888888888");
        ctx.Context.Contacts.Add(stranger);
        await ctx.Context.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctx.Book.ExecuteAsync(new BookAppointmentCommand(
                ctx.Patient.PatientId, stranger.ContactId, ctx.Professional.ProfessionalId,
                ctx.Service.ServiceId, Local(Tuesday, 9))));
    }

    [Fact]
    public async Task Confirm_WithinHold_ShouldConfirmAndCreateCalendarEvent()
    {
        await using var ctx = await CreateAsync();

        var appointment = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));

        Assert.Equal(AppointmentStatus.Confirmed, appointment.Status);
        Assert.NotNull(appointment.GoogleEventId);
        Assert.Single(ctx.Calendar.Events);
    }

    [Fact]
    public async Task Confirm_AfterHoldExpired_ShouldExpireAndFail()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAsync(Local(Tuesday, 9));

        ctx.Time.Advance(TimeSpan.FromMinutes(31));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctx.Confirm.ExecuteAsync(appointment.AppointmentId, ctx.Contact.ContactId));

        Assert.Equal(AppointmentStatus.Expired, appointment.Status);
    }

    [Fact]
    public async Task Confirm_FromAnotherContact_ShouldLookLikeNotFound()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAsync(Local(Tuesday, 9));

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            ctx.Confirm.ExecuteAsync(appointment.AppointmentId, Guid.NewGuid()));
    }

    [Fact]
    public async Task Cancel_MoreThanFourHoursBefore_ShouldCancelAndRemoveEvent()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));

        await ctx.Cancel.ExecuteAsync(appointment.AppointmentId, ctx.Contact.ContactId);

        Assert.Equal(AppointmentStatus.Cancelled, appointment.Status);
        Assert.Equal(CancellationSource.Patient, appointment.CancelledBy);
        Assert.Empty(ctx.Calendar.Events);
    }

    [Fact]
    public async Task Confirm_WhenGoogleIsDown_ShouldConfirmWithoutEvent()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAsync(Local(Tuesday, 9));
        ctx.Calendar.Unavailable = true;

        var confirmed = await ctx.Confirm.ExecuteAsync(appointment.AppointmentId, ctx.Contact.ContactId);

        Assert.Equal(AppointmentStatus.Confirmed, confirmed.Status);
        Assert.Null(confirmed.GoogleEventId);
    }

    [Fact]
    public async Task Cancel_WhenGoogleIsDown_ShouldCancelAndKeepEventForRetry()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));
        ctx.Calendar.Unavailable = true;

        await ctx.Cancel.ExecuteAsync(appointment.AppointmentId, ctx.Contact.ContactId);

        var cancelled = await ctx.Context.Appointments.SingleAsync();
        Assert.Equal(AppointmentStatus.Cancelled, cancelled.Status);
        Assert.NotNull(cancelled.GoogleEventId);
    }

    [Fact]
    public async Task Book_WhenGoogleIsDown_ShouldFailInsteadOfRiskingDoubleBooking()
    {
        await using var ctx = await CreateAsync();
        ctx.Calendar.Unavailable = true;

        await Assert.ThrowsAsync<CalendarUnavailableException>(() => ctx.BookAsync(Local(Tuesday, 9)));
    }

    [Fact]
    public async Task Cancel_WithinFourHours_ShouldFail()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));

        // Terça, 05:30 em São Paulo: faltam 3h30.
        ctx.Time.SetUtcNow(new DateTimeOffset(Local(Tuesday, 5, 30)));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctx.Cancel.ExecuteAsync(appointment.AppointmentId, ctx.Contact.ContactId));

        Assert.Equal(AppointmentStatus.Confirmed, appointment.Status);
    }

    [Fact]
    public async Task Reschedule_ShouldLinkAppointmentsAndMoveCalendarEvent()
    {
        await using var ctx = await CreateAsync();
        var current = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));

        var next = await ctx.Reschedule.ExecuteAsync(current.AppointmentId, ctx.Contact.ContactId, Local(Tuesday, 15));

        Assert.Equal(AppointmentStatus.Rescheduled, current.Status);
        Assert.Equal(AppointmentStatus.Confirmed, next.Status);
        Assert.Equal(current.AppointmentId, next.RescheduledFromAppointmentId);
        Assert.Single(ctx.Calendar.Events);
        Assert.Equal(Local(Tuesday, 15), ctx.Calendar.Events.Values.Single().StartUtc);
    }

    [Fact]
    public async Task Reschedule_ToOverlappingTimeOfSameAppointment_ShouldBeAllowed()
    {
        await using var ctx = await CreateAsync();
        var current = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));

        var next = await ctx.Reschedule.ExecuteAsync(current.AppointmentId, ctx.Contact.ContactId, Local(Tuesday, 9, 30));

        Assert.Equal(Local(Tuesday, 9, 30), next.StartAt);
    }

    [Fact]
    public async Task Reschedule_ThirdTimeOnSameDay_ShouldFail()
    {
        await using var ctx = await CreateAsync();
        var first = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));

        var second = await ctx.Reschedule.ExecuteAsync(first.AppointmentId, ctx.Contact.ContactId, Local(Tuesday, 10));
        var third = await ctx.Reschedule.ExecuteAsync(second.AppointmentId, ctx.Contact.ContactId, Local(Tuesday, 14));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctx.Reschedule.ExecuteAsync(third.AppointmentId, ctx.Contact.ContactId, Local(Tuesday, 16)));

        Assert.Contains("Limite", exception.Message);
    }

    [Fact]
    public async Task Reschedule_LimitResetsOnNextDay()
    {
        await using var ctx = await CreateAsync();
        var first = await ctx.BookAndConfirmAsync(Local(Tuesday.AddDays(1), 9));
        var second = await ctx.Reschedule.ExecuteAsync(first.AppointmentId, ctx.Contact.ContactId, Local(Tuesday.AddDays(1), 10));
        var third = await ctx.Reschedule.ExecuteAsync(second.AppointmentId, ctx.Contact.ContactId, Local(Tuesday.AddDays(1), 14));

        // Terça, 08:00 em São Paulo: novo dia.
        ctx.Time.SetUtcNow(new DateTimeOffset(Local(Tuesday, 8)));

        var fourth = await ctx.Reschedule.ExecuteAsync(third.AppointmentId, ctx.Contact.ContactId, Local(Tuesday.AddDays(1), 16));

        Assert.Equal(AppointmentStatus.Confirmed, fourth.Status);
    }

    [Fact]
    public async Task BlockSchedule_ShouldCancelAppointmentsByClinicAndNotifyPatients()
    {
        await using var ctx = await CreateAsync();
        var morning = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));
        var afternoon = await ctx.BookAndConfirmAsync(Local(Tuesday, 15));
        var otherDay = await ctx.BookAndConfirmAsync(Local(Tuesday.AddDays(1), 9));

        var result = await ctx.BlockSchedule.ExecuteAsync(
            ctx.Professional.ProfessionalId, Local(Tuesday, 0), Local(Tuesday.AddDays(1), 0), "Imprevisto da profissional");

        Assert.Equal(2, result.CancelledAppointmentIds.Count);
        Assert.Equal(CancellationSource.Clinic, morning.CancelledBy);
        Assert.Equal(CancellationSource.Clinic, afternoon.CancelledBy);
        Assert.Equal(AppointmentStatus.Confirmed, otherDay.Status);
        Assert.Equal(2, ctx.Notifications.CancelledByClinic.Count);
        Assert.Single(ctx.Calendar.Events);
        Assert.Equal(1, await ctx.Context.ScheduleBlocks.CountAsync());
    }
}
