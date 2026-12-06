using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Domain.Entities;
using static ClinicAgent.Tests.Unit.Application.Scheduling.SchedulingTestContext;

namespace ClinicAgent.Tests.Unit.Application.Scheduling;

public class AvailabilityServiceTests
{
    [Fact]
    public async Task Today_ShouldRespectMinimumNoticeOfFiveHours()
    {
        await using var ctx = await CreateAsync();

        var slots = await ctx.Availability.GetAvailableSlotsAsync(ctx.Professional, ctx.Service, Monday, Monday);

        // Agora são 09:00; o primeiro horário possível é 14:00 e o último que cabe é 17:00.
        Assert.Equal(Local(Monday, 14), slots.First().StartUtc);
        Assert.Equal(Local(Monday, 17), slots.Last().StartUtc);
        Assert.Equal(7, slots.Count);
    }

    [Fact]
    public async Task FullDay_ShouldSkipLunchAndKeepServiceInsideEachRange()
    {
        await using var ctx = await CreateAsync();

        var slots = await ctx.Availability.GetAvailableSlotsAsync(ctx.Professional, ctx.Service, Tuesday, Tuesday);

        Assert.Equal(16, slots.Count);
        Assert.Contains(slots, s => s.StartUtc == Local(Tuesday, 11));
        Assert.DoesNotContain(slots, s => s.StartUtc == Local(Tuesday, 11, 30));
        Assert.DoesNotContain(slots, s => s.StartUtc == Local(Tuesday, 12));
        Assert.Contains(slots, s => s.StartUtc == Local(Tuesday, 13));
    }

    [Fact]
    public async Task Weekend_ShouldHaveNoSlots()
    {
        await using var ctx = await CreateAsync();
        var saturday = Monday.AddDays(5);

        var slots = await ctx.Availability.GetAvailableSlotsAsync(ctx.Professional, ctx.Service, saturday, saturday.AddDays(1));

        Assert.Empty(slots);
    }

    [Fact]
    public async Task BeyondThirtyDays_ShouldHaveNoSlots()
    {
        await using var ctx = await CreateAsync();
        var farDay = Monday.AddDays(35);

        var slots = await ctx.Availability.GetAvailableSlotsAsync(ctx.Professional, ctx.Service, farDay, farDay);

        Assert.Empty(slots);
    }

    [Fact]
    public async Task BookedAppointment_ShouldBlockOverlappingSlots()
    {
        await using var ctx = await CreateAsync();
        await ctx.BookAsync(Local(Tuesday, 9));

        var slots = await ctx.Availability.GetAvailableSlotsAsync(ctx.Professional, ctx.Service, Tuesday, Tuesday);

        Assert.DoesNotContain(slots, s => s.StartUtc == Local(Tuesday, 8, 30));
        Assert.DoesNotContain(slots, s => s.StartUtc == Local(Tuesday, 9));
        Assert.DoesNotContain(slots, s => s.StartUtc == Local(Tuesday, 9, 30));
        // 10:00 fica livre só depois do intervalo de 10 minutos.
        Assert.DoesNotContain(slots, s => s.StartUtc == Local(Tuesday, 10));
        Assert.Contains(slots, s => s.StartUtc == Local(Tuesday, 10, 30));
    }

    [Fact]
    public async Task ExpiredHold_ShouldFreeTheSlot()
    {
        await using var ctx = await CreateAsync();
        await ctx.BookAsync(Local(Tuesday, 9));

        ctx.Time.Advance(TimeSpan.FromMinutes(31));

        var slots = await ctx.Availability.GetAvailableSlotsAsync(ctx.Professional, ctx.Service, Tuesday, Tuesday);

        Assert.Contains(slots, s => s.StartUtc == Local(Tuesday, 9));
    }

    [Fact]
    public async Task GoogleCalendarEvent_ShouldBlockSlots()
    {
        await using var ctx = await CreateAsync();
        ctx.Calendar.Busy.Add(new BusyPeriod(Local(Tuesday, 14), Local(Tuesday, 15)));

        var slots = await ctx.Availability.GetAvailableSlotsAsync(ctx.Professional, ctx.Service, Tuesday, Tuesday);

        Assert.DoesNotContain(slots, s => s.StartUtc == Local(Tuesday, 14));
        Assert.DoesNotContain(slots, s => s.StartUtc == Local(Tuesday, 13, 30));
        Assert.DoesNotContain(slots, s => s.StartUtc == Local(Tuesday, 15));
        Assert.Contains(slots, s => s.StartUtc == Local(Tuesday, 15, 30));
    }

    [Fact]
    public async Task ScheduleBlock_ShouldRemoveSlots()
    {
        await using var ctx = await CreateAsync();
        ctx.Context.ScheduleBlocks.Add(new ScheduleBlock(
            ctx.Professional.ProfessionalId, Local(Tuesday, 0), Local(Tuesday.AddDays(1), 0), "Imprevisto"));
        await ctx.Context.SaveChangesAsync();

        var slots = await ctx.Availability.GetAvailableSlotsAsync(ctx.Professional, ctx.Service, Tuesday, Tuesday);

        Assert.Empty(slots);
    }

    [Fact]
    public async Task SlotEndingRightBeforeAppointment_ShouldBeBlockedByGap()
    {
        await using var ctx = await CreateAsync();
        await ctx.BookAsync(Local(Tuesday, 15));

        var slots = await ctx.Availability.GetAvailableSlotsAsync(ctx.Professional, ctx.Service, Tuesday, Tuesday);

        // 14:00 terminaria às 15:00, sem os 10 minutos de intervalo.
        Assert.DoesNotContain(slots, s => s.StartUtc == Local(Tuesday, 14));
        Assert.Contains(slots, s => s.StartUtc == Local(Tuesday, 13, 30));
    }
}
