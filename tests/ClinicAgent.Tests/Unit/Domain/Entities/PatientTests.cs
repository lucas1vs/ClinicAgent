using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Tests.Unit.Domain.Entities;

public class PatientTests
{
    [Fact]
    public void Constructor_WithValidData_ShouldCreateActivePatient()
    {
        var patient = new Patient("Maria", "Silva", "hmac", "encrypted");

        Assert.NotEqual(Guid.Empty, patient.PatientId);
        Assert.Equal("Maria", patient.FirstName);
        Assert.Equal("Silva", patient.LastName);
        Assert.True(patient.IsActive);
        Assert.Empty(patient.Appointments);
        Assert.Empty(patient.ContactAuthorizations);
    }

    [Theory]
    [InlineData("", "Silva", "hmac", "encrypted")]
    [InlineData("Maria", "", "hmac", "encrypted")]
    [InlineData("Maria", "Silva", "", "encrypted")]
    [InlineData("Maria", "Silva", "hmac", "")]
    public void Constructor_WithMissingData_ShouldThrowArgumentException(
        string firstName, string lastName, string cpfHmac, string cpfEncrypted)
    {
        Assert.Throws<ArgumentException>(() =>
            new Patient(firstName, lastName, cpfHmac, cpfEncrypted));
    }

    [Fact]
    public void SetEmail_ShouldNormalizeAndResetVerification()
    {
        var patient = new Patient("Maria", "Silva", "hmac", "encrypted");
        patient.SetEmail(" Maria@Email.com ");
        patient.MarkEmailAsVerified();

        patient.SetEmail("outro@email.com");

        Assert.Equal("outro@email.com", patient.Email);
        Assert.False(patient.IsEmailVerified);
    }

    [Fact]
    public void SetEmail_WithSameEmail_ShouldKeepVerification()
    {
        var patient = new Patient("Maria", "Silva", "hmac", "encrypted");
        patient.SetEmail("maria@email.com");
        patient.MarkEmailAsVerified();

        patient.SetEmail("MARIA@email.com");

        Assert.True(patient.IsEmailVerified);
    }

    [Fact]
    public void MarkEmailAsVerified_WithoutEmail_ShouldThrowInvalidOperationException()
    {
        var patient = new Patient("Maria", "Silva", "hmac", "encrypted");

        Assert.Throws<InvalidOperationException>(patient.MarkEmailAsVerified);
    }

    [Theory]
    [InlineData("2010-06-15", true)]
    [InlineData("2008-12-10", false)]
    [InlineData("2008-12-11", true)]
    public void IsMinor_ShouldUseAgeOnGivenDate(string birthDate, bool expected)
    {
        var today = new DateOnly(2026, 12, 10);
        var patient = new Patient("Joao", "Silva", "hmac", "encrypted");
        patient.SetBirthDate(DateOnly.Parse(birthDate), today);

        Assert.Equal(expected, patient.IsMinor(today));
    }

    [Fact]
    public void SetBirthDate_InTheFuture_ShouldThrowArgumentException()
    {
        var today = new DateOnly(2026, 12, 10);
        var patient = new Patient("Joao", "Silva", "hmac", "encrypted");

        Assert.Throws<ArgumentException>(() => patient.SetBirthDate(today.AddDays(1), today));
    }
}
