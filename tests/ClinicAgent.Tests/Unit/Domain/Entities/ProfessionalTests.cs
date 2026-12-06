using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Tests.Unit.Domain.Entities;

public class ProfessionalTests
{
    private static Professional CreateProfessional() =>
        new(Guid.NewGuid(), "Ana", "Souza", "Dermatologia", "ana@clinica.com");

    [Fact]
    public void Constructor_WithValidData_ShouldCreateActiveProfessional()
    {
        var clinicId = Guid.NewGuid();

        var professional = new Professional(
            clinicId, "Ana", "Souza", "Dermatologia", "  ana@clinica.com  ");

        Assert.NotEqual(Guid.Empty, professional.ProfessionalId);
        Assert.Equal(clinicId, professional.ClinicId);
        Assert.Equal("Dermatologia", professional.Specialty);
        Assert.Equal("ana@clinica.com", professional.Email);
        Assert.True(professional.IsActive);
        Assert.Empty(professional.WorkingHours);
    }

    [Fact]
    public void Constructor_WithEmptyClinic_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new Professional(Guid.Empty, "Ana", "Souza", "Dermatologia", "ana@clinica.com"));
    }

    [Theory]
    [InlineData("", "Souza", "Dermatologia", "ana@clinica.com")]
    [InlineData("Ana", "", "Dermatologia", "ana@clinica.com")]
    [InlineData("Ana", "Souza", "", "ana@clinica.com")]
    [InlineData("Ana", "Souza", "Dermatologia", "")]
    public void Constructor_WithMissingData_ShouldThrowArgumentException(
        string firstName, string lastName, string specialty, string email)
    {
        Assert.Throws<ArgumentException>(() =>
            new Professional(Guid.NewGuid(), firstName, lastName, specialty, email));
    }

    [Fact]
    public void AddWorkingHours_WithLunchBreak_ShouldAcceptTwoRangesOnSameDay()
    {
        var professional = CreateProfessional();

        professional.AddWorkingHours(DayOfWeek.Monday, new TimeOnly(8, 0), new TimeOnly(12, 0));
        professional.AddWorkingHours(DayOfWeek.Monday, new TimeOnly(13, 0), new TimeOnly(18, 0));

        Assert.Equal(2, professional.WorkingHours.Count);
    }

    [Fact]
    public void AddWorkingHours_WithOverlappingRange_ShouldThrowInvalidOperationException()
    {
        var professional = CreateProfessional();
        professional.AddWorkingHours(DayOfWeek.Monday, new TimeOnly(8, 0), new TimeOnly(12, 0));

        Assert.Throws<InvalidOperationException>(() =>
            professional.AddWorkingHours(DayOfWeek.Monday, new TimeOnly(11, 0), new TimeOnly(14, 0)));
    }

    [Fact]
    public void AddWorkingHours_SameRangeOnAnotherDay_ShouldBeAccepted()
    {
        var professional = CreateProfessional();
        professional.AddWorkingHours(DayOfWeek.Monday, new TimeOnly(8, 0), new TimeOnly(12, 0));

        professional.AddWorkingHours(DayOfWeek.Tuesday, new TimeOnly(8, 0), new TimeOnly(12, 0));

        Assert.Equal(2, professional.WorkingHours.Count);
    }

    [Fact]
    public void RemoveWorkingHours_ShouldRemoveRange()
    {
        var professional = CreateProfessional();
        var range = professional.AddWorkingHours(DayOfWeek.Monday, new TimeOnly(8, 0), new TimeOnly(12, 0));

        professional.RemoveWorkingHours(range.WorkingHoursId);

        Assert.Empty(professional.WorkingHours);
    }

    [Fact]
    public void SetGoogleCalendarId_WithBlank_ShouldClearValue()
    {
        var professional = CreateProfessional();
        professional.SetGoogleCalendarId("agenda@group.calendar.google.com");

        professional.SetGoogleCalendarId("  ");

        Assert.Null(professional.GoogleCalendarId);
    }
}
