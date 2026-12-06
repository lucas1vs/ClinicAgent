using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Tests.Unit.Domain.Entities;

public class AppointmentTests
{
    private static readonly DateTime Start =
        new(2026, 12, 10, 13, 0, 0, DateTimeKind.Utc);

    private static Appointment CreateAppointment() =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Start, Start.AddMinutes(30));

    [Fact]
    public void Constructor_WithValidData_ShouldCreatePendingAppointment()
    {
        var appointment = CreateAppointment();

        Assert.NotEqual(Guid.Empty, appointment.AppointmentId);
        Assert.Equal(AppointmentStatus.Pending, appointment.Status);
        Assert.Equal(Start, appointment.StartAt);
        Assert.Equal(Start.AddMinutes(30), appointment.EndAt);
        Assert.Null(appointment.RescheduledFromAppointmentId);
        Assert.Equal(appointment.CreatedAt.Add(Appointment.HoldDuration), appointment.HoldExpiresAt);
        Assert.True(appointment.IsActive);
    }

    [Fact]
    public void Constructor_WithEmptyService_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new Appointment(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, Start, Start.AddMinutes(30)));
    }

    [Fact]
    public void Constructor_WithEmptyPatient_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new Appointment(Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Start, Start.AddMinutes(30)));
    }

    [Fact]
    public void Constructor_WithEmptyContact_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new Appointment(Guid.NewGuid(), Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), Start, Start.AddMinutes(30)));
    }

    [Fact]
    public void Constructor_WithEmptyProfessional_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new Appointment(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, Guid.NewGuid(), Start, Start.AddMinutes(30)));
    }

    [Fact]
    public void Constructor_WithNonUtcDates_ShouldThrowArgumentException()
    {
        var localStart = DateTime.SpecifyKind(Start, DateTimeKind.Local);

        Assert.Throws<ArgumentException>(() =>
            new Appointment(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), localStart, localStart.AddMinutes(30)));
    }

    [Fact]
    public void Constructor_WithEndBeforeStart_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new Appointment(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Start, Start));
    }

    [Fact]
    public void Confirm_WhenPending_ShouldConfirm()
    {
        var appointment = CreateAppointment();

        appointment.Confirm();

        Assert.Equal(AppointmentStatus.Confirmed, appointment.Status);
    }

    [Fact]
    public void Confirm_WhenAlreadyConfirmed_ShouldThrowInvalidOperationException()
    {
        var appointment = CreateAppointment();
        appointment.Confirm();

        Assert.Throws<InvalidOperationException>(appointment.Confirm);
    }

    [Fact]
    public void Cancel_WhenPendingOrConfirmed_ShouldCancel()
    {
        var pending = CreateAppointment();
        var confirmed = CreateAppointment();
        confirmed.Confirm();

        pending.Cancel(CancellationSource.Patient);
        confirmed.Cancel(CancellationSource.Clinic);

        Assert.Equal(AppointmentStatus.Cancelled, pending.Status);
        Assert.Equal(CancellationSource.Patient, pending.CancelledBy);
        Assert.Equal(AppointmentStatus.Cancelled, confirmed.Status);
        Assert.Equal(CancellationSource.Clinic, confirmed.CancelledBy);
        Assert.NotNull(confirmed.CancelledAt);
    }

    [Fact]
    public void Cancel_WhenAlreadyCancelled_ShouldThrowInvalidOperationException()
    {
        var appointment = CreateAppointment();
        appointment.Cancel(CancellationSource.Patient);

        Assert.Throws<InvalidOperationException>(() => appointment.Cancel(CancellationSource.Patient));
    }

    [Fact]
    public void MarkAsRescheduled_WhenConfirmed_ShouldMarkAsRescheduled()
    {
        var appointment = CreateAppointment();
        appointment.Confirm();

        appointment.MarkAsRescheduled();

        Assert.Equal(AppointmentStatus.Rescheduled, appointment.Status);
    }

    [Fact]
    public void MarkAsRescheduled_WhenCancelled_ShouldThrowInvalidOperationException()
    {
        var appointment = CreateAppointment();
        appointment.Cancel(CancellationSource.Patient);

        Assert.Throws<InvalidOperationException>(appointment.MarkAsRescheduled);
    }

    [Fact]
    public void MarkAsExpired_WhenPending_ShouldExpire()
    {
        var appointment = CreateAppointment();

        appointment.MarkAsExpired();

        Assert.Equal(AppointmentStatus.Expired, appointment.Status);
    }

    [Fact]
    public void MarkAsExpired_WhenConfirmed_ShouldThrowInvalidOperationException()
    {
        var appointment = CreateAppointment();
        appointment.Confirm();

        Assert.Throws<InvalidOperationException>(appointment.MarkAsExpired);
    }

    [Fact]
    public void MarkAsFailed_WhenPending_ShouldFail()
    {
        var appointment = CreateAppointment();

        appointment.MarkAsFailed();

        Assert.Equal(AppointmentStatus.Failed, appointment.Status);
    }

    [Fact]
    public void MarkAsFailed_WhenConfirmed_ShouldThrowInvalidOperationException()
    {
        var appointment = CreateAppointment();
        appointment.Confirm();

        Assert.Throws<InvalidOperationException>(appointment.MarkAsFailed);
    }

    [Fact]
    public void SetRescheduledFrom_WithSamePatient_ShouldLinkAppointments()
    {
        var patientId = Guid.NewGuid();
        var previous = new Appointment(patientId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Start, Start.AddMinutes(30));
        var next = new Appointment(patientId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Start.AddDays(1), Start.AddDays(1).AddMinutes(30));

        next.SetRescheduledFrom(previous);

        Assert.Equal(previous.AppointmentId, next.RescheduledFromAppointmentId);
    }

    [Fact]
    public void SetRescheduledFrom_WithAnotherPatient_ShouldThrowInvalidOperationException()
    {
        var previous = CreateAppointment();
        var next = CreateAppointment();

        Assert.Throws<InvalidOperationException>(() => next.SetRescheduledFrom(previous));
    }

    [Fact]
    public void MarkReminderSent_WhenPending_ShouldThrowInvalidOperationException()
    {
        var appointment = CreateAppointment();

        Assert.Throws<InvalidOperationException>(appointment.MarkReminderSent);
    }

    [Fact]
    public void MarkReminderUnanswered_AfterReminderSent_ShouldFlagAppointment()
    {
        var appointment = CreateAppointment();
        appointment.Confirm();
        appointment.MarkReminderSent();

        appointment.MarkReminderUnanswered();

        Assert.NotNull(appointment.ReminderSentAt);
        Assert.True(appointment.ReminderUnanswered);
        Assert.Equal(AppointmentStatus.Confirmed, appointment.Status);
    }

    [Fact]
    public void MarkReminderUnanswered_WithoutReminder_ShouldThrowInvalidOperationException()
    {
        var appointment = CreateAppointment();
        appointment.Confirm();

        Assert.Throws<InvalidOperationException>(appointment.MarkReminderUnanswered);
    }
}
