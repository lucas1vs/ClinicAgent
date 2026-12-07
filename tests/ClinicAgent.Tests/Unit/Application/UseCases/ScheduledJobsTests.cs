using ClinicAgent.Domain.Enums;
using ClinicAgent.Tests.Unit.Application.Scheduling;
using Microsoft.EntityFrameworkCore;
using static ClinicAgent.Tests.Unit.Application.Scheduling.SchedulingTestContext;

namespace ClinicAgent.Tests.Unit.Application.UseCases;

// "Agora" é segunda 07/12 09:00 (São Paulo). Consultas de quarta ficam a mais de 24h.
public class ScheduledJobsTests
{
    private static readonly DateOnly Wednesday = Monday.AddDays(2);

    [Fact]
    public async Task ExpireHolds_ShouldExpireOnlyHoldsPastThirtyMinutes()
    {
        await using var ctx = await CreateAsync();
        var old = await ctx.BookAsync(Local(Tuesday, 9));
        ctx.Time.Advance(TimeSpan.FromMinutes(20));
        var recent = await ctx.BookAsync(Local(Tuesday, 10, 30));
        ctx.Time.Advance(TimeSpan.FromMinutes(15));

        var count = await ctx.ExpireHolds.ExecuteAsync();

        Assert.Equal(1, count);
        var all = await ctx.Context.Appointments.AsNoTracking().ToListAsync();
        Assert.Equal(AppointmentStatus.Expired, all.Single(a => a.AppointmentId == old.AppointmentId).Status);
        Assert.Equal(AppointmentStatus.Pending, all.Single(a => a.AppointmentId == recent.AppointmentId).Status);
    }

    [Fact]
    public async Task Reminders_ShouldSendTwentyFourHoursBeforeOnlyOnce()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAndConfirmAsync(Local(Wednesday, 10));

        await ctx.Reminders.ExecuteAsync();
        Assert.Empty(ctx.Notifications.Reminders);

        // Terça 10:00: faltam 24h.
        ctx.Time.Advance(TimeSpan.FromHours(25));
        var result = await ctx.Reminders.ExecuteAsync();
        await ctx.Reminders.ExecuteAsync();

        Assert.Equal(1, result.Sent);
        Assert.Equal([appointment.AppointmentId], ctx.Notifications.Reminders);
    }

    [Fact]
    public async Task Reminders_BookedLessThanADayBefore_ShouldNotSend()
    {
        await using var ctx = await CreateAsync();
        await ctx.BookAndConfirmAsync(Local(Tuesday, 8));

        var result = await ctx.Reminders.ExecuteAsync();

        Assert.Equal(0, result.Sent);
    }

    [Fact]
    public async Task Reminders_WhenSendingFails_ShouldRetryLater()
    {
        await using var ctx = await CreateAsync();
        await ctx.BookAndConfirmAsync(Local(Wednesday, 10));
        ctx.Time.Advance(TimeSpan.FromHours(25));
        ctx.Notifications.FailReminders = true;

        Assert.Equal(0, (await ctx.Reminders.ExecuteAsync()).Sent);

        ctx.Notifications.FailReminders = false;
        Assert.Equal(1, (await ctx.Reminders.ExecuteAsync()).Sent);
    }

    [Fact]
    public async Task Reminders_WithoutAnswer_ShouldFlagAtCancellationDeadlineAndKeepAppointment()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAndConfirmAsync(Local(Wednesday, 10));
        ctx.Time.Advance(TimeSpan.FromHours(25));
        await ctx.Reminders.ExecuteAsync();

        // Quarta 06:00: faltam 4h.
        ctx.Time.Advance(TimeSpan.FromHours(20));
        var result = await ctx.Reminders.ExecuteAsync();

        Assert.Equal(1, result.FlaggedUnanswered);
        var saved = await ctx.Context.Appointments.AsNoTracking().SingleAsync();
        Assert.True(saved.ReminderUnanswered);
        Assert.Equal(AppointmentStatus.Confirmed, saved.Status);
    }

    [Fact]
    public async Task ConfirmAttendance_ShouldPreventFlag()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAndConfirmAsync(Local(Wednesday, 10));
        ctx.Time.Advance(TimeSpan.FromHours(25));
        await ctx.Reminders.ExecuteAsync();

        await ctx.ConfirmAttendance.ExecuteAsync(appointment.AppointmentId, ctx.Contact.ContactId);
        ctx.Time.Advance(TimeSpan.FromHours(20));
        var result = await ctx.Reminders.ExecuteAsync();

        Assert.Equal(0, result.FlaggedUnanswered);
        Assert.NotNull((await ctx.Context.Appointments.AsNoTracking().SingleAsync()).ReminderAnsweredAt);
    }

    [Fact]
    public async Task SyncCalendar_ShouldCreateMissingEventsAndRemoveLeftovers()
    {
        await using var ctx = await CreateAsync();
        var keep = await ctx.BookAsync(Local(Tuesday, 9));
        var cancel = await ctx.BookAndConfirmAsync(Local(Tuesday, 14));

        ctx.Calendar.Unavailable = true;
        await ctx.Confirm.ExecuteAsync(keep.AppointmentId, ctx.Contact.ContactId);
        await ctx.Cancel.ExecuteAsync(cancel.AppointmentId, ctx.Contact.ContactId);
        Assert.Equal(0, await ctx.SyncCalendar.ExecuteAsync());

        ctx.Calendar.Unavailable = false;
        var fixedCount = await ctx.SyncCalendar.ExecuteAsync();

        Assert.Equal(2, fixedCount);
        var all = await ctx.Context.Appointments.AsNoTracking().ToListAsync();
        Assert.NotNull(all.Single(a => a.AppointmentId == keep.AppointmentId).GoogleEventId);
        Assert.Null(all.Single(a => a.AppointmentId == cancel.AppointmentId).GoogleEventId);
        Assert.Single(ctx.Calendar.Events);
        Assert.Equal(0, await ctx.SyncCalendar.ExecuteAsync());
    }
}
