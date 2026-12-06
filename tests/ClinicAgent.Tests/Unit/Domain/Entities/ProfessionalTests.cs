using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Tests.Unit.Domain.Entities;

public class ProfessionalTests
{
    [Fact]
    public void Constructor_WithValidData_ShouldCreateActiveProfessional()
    {
        var professional = new Professional(
            "Ana", "Souza", "Dermatologia", "  ana@clinica.com  ");

        Assert.NotEqual(Guid.Empty, professional.ProfessionalId);
        Assert.Equal("Dermatologia", professional.Specialty);
        Assert.Equal("ana@clinica.com", professional.Email);
        Assert.True(professional.IsActive);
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
            new Professional(firstName, lastName, specialty, email));
    }
}
