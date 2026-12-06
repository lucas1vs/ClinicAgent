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
}
