using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Tests.Unit.Application.Scheduling;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

public class AssistantSessionResolverTests
{
    private static AssistantSessionResolver CreateResolver(SchedulingTestContext ctx, Guid clinicId) => new(
        new AssistantOptions { ClinicId = clinicId },
        new ClinicRepository(ctx.Context),
        new ContactRepository(ctx.Context));

    [Fact]
    public async Task Resolve_ShouldReturnConfiguredClinicAndContactOfPhone()
    {
        await using var ctx = await SchedulingTestContext.CreateAsync();

        var session = await CreateResolver(ctx, ctx.Clinic.ClinicId).ResolveAsync(" +5511999999999 ");

        Assert.Equal(new AssistantSession(ctx.Clinic.ClinicId, ctx.Contact.ContactId), session);
    }

    [Fact]
    public async Task Resolve_WithoutClinicConfigured_ShouldThrowUnavailable()
    {
        await using var ctx = await SchedulingTestContext.CreateAsync();

        await Assert.ThrowsAsync<AssistantUnavailableException>(
            () => CreateResolver(ctx, Guid.Empty).ResolveAsync("+5511999999999"));
    }

    [Fact]
    public async Task Resolve_WithUnknownOrInactiveClinic_ShouldThrowUnavailable()
    {
        await using var ctx = await SchedulingTestContext.CreateAsync();

        await Assert.ThrowsAsync<AssistantUnavailableException>(
            () => CreateResolver(ctx, Guid.NewGuid()).ResolveAsync("+5511999999999"));

        ctx.Clinic.Deactivate();
        await ctx.Context.SaveChangesAsync();

        await Assert.ThrowsAsync<AssistantUnavailableException>(
            () => CreateResolver(ctx, ctx.Clinic.ClinicId).ResolveAsync("+5511999999999"));
    }

    [Fact]
    public async Task Resolve_WithUnknownPhone_ShouldThrowNotFound()
    {
        await using var ctx = await SchedulingTestContext.CreateAsync();

        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => CreateResolver(ctx, ctx.Clinic.ClinicId).ResolveAsync("+5511000001111"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Resolve_WithBlankPhone_ShouldThrowArgument(string phone)
    {
        await using var ctx = await SchedulingTestContext.CreateAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => CreateResolver(ctx, ctx.Clinic.ClinicId).ResolveAsync(phone));
    }
}
