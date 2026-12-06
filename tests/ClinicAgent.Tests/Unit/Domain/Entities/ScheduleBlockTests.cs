using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Tests.Unit.Domain.Entities;

public class ScheduleBlockTests
{
    private static readonly DateTime Start =
        new(2026, 12, 10, 11, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Constructor_WithValidData_ShouldCreateBlock()
    {
        var block = new ScheduleBlock(Guid.NewGuid(), Start, Start.AddHours(10), " Imprevisto ");

        Assert.NotEqual(Guid.Empty, block.ScheduleBlockId);
        Assert.Equal("Imprevisto", block.Reason);
    }

    [Fact]
    public void Constructor_WithNonUtcDates_ShouldThrowArgumentException()
    {
        var local = DateTime.SpecifyKind(Start, DateTimeKind.Local);

        Assert.Throws<ArgumentException>(() =>
            new ScheduleBlock(Guid.NewGuid(), local, local.AddHours(1), "Imprevisto"));
    }

    [Fact]
    public void Constructor_WithEndBeforeStart_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new ScheduleBlock(Guid.NewGuid(), Start, Start, "Imprevisto"));
    }

    [Fact]
    public void Constructor_WithoutReason_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new ScheduleBlock(Guid.NewGuid(), Start, Start.AddHours(1), ""));
    }

    [Fact]
    public void Overlaps_ShouldDetectOverlappingPeriods()
    {
        var block = new ScheduleBlock(Guid.NewGuid(), Start, Start.AddHours(2), "Imprevisto");

        Assert.True(block.Overlaps(Start.AddHours(1), Start.AddHours(3)));
        Assert.False(block.Overlaps(Start.AddHours(2), Start.AddHours(3)));
        Assert.False(block.Overlaps(Start.AddHours(-1), Start));
    }
}
