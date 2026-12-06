using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Tests.Unit.Domain.Entities;

public class WorkingHoursTests
{
    [Fact]
    public void Constructor_WithEndBeforeStart_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new WorkingHours(Guid.NewGuid(), DayOfWeek.Monday, new TimeOnly(12, 0), new TimeOnly(8, 0)));
    }

    [Fact]
    public void Constructor_WithEmptyProfessional_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new WorkingHours(Guid.Empty, DayOfWeek.Monday, new TimeOnly(8, 0), new TimeOnly(12, 0)));
    }

    [Theory]
    [InlineData(7, 0, 9, 0, true)]
    [InlineData(11, 0, 13, 0, true)]
    [InlineData(12, 0, 13, 0, false)]
    [InlineData(6, 0, 8, 0, false)]
    public void Overlaps_ShouldDetectOverlapOnSameDay(
        int startHour, int startMinute, int endHour, int endMinute, bool expected)
    {
        var range = new WorkingHours(Guid.NewGuid(), DayOfWeek.Monday, new TimeOnly(8, 0), new TimeOnly(12, 0));

        var overlaps = range.Overlaps(
            DayOfWeek.Monday,
            new TimeOnly(startHour, startMinute),
            new TimeOnly(endHour, endMinute));

        Assert.Equal(expected, overlaps);
    }

    [Fact]
    public void Overlaps_OnAnotherDay_ShouldBeFalse()
    {
        var range = new WorkingHours(Guid.NewGuid(), DayOfWeek.Monday, new TimeOnly(8, 0), new TimeOnly(12, 0));

        Assert.False(range.Overlaps(DayOfWeek.Tuesday, new TimeOnly(8, 0), new TimeOnly(12, 0)));
    }
}
