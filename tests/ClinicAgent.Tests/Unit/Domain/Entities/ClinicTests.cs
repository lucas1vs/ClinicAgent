using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Tests.Unit.Domain.Entities;

public class ClinicTests
{
    [Fact]
    public void Constructor_WithValidData_ShouldCreateActiveClinicWithDefaultTimeZone()
    {
        var clinic = new Clinic(" Clínica Bem Estar ", "+5511999999999", "Rua A, 100");

        Assert.NotEqual(Guid.Empty, clinic.ClinicId);
        Assert.Equal("Clínica Bem Estar", clinic.Name);
        Assert.Equal(Clinic.DefaultTimeZoneId, clinic.TimeZoneId);
        Assert.True(clinic.IsActive);
        Assert.Null(clinic.PixKey);
    }

    [Theory]
    [InlineData("", "+5511999999999", "Rua A, 100")]
    [InlineData("Clínica", "", "Rua A, 100")]
    [InlineData("Clínica", "+5511999999999", "")]
    public void Constructor_WithMissingData_ShouldThrowArgumentException(
        string name, string phone, string address)
    {
        Assert.Throws<ArgumentException>(() => new Clinic(name, phone, address));
    }

    [Fact]
    public void SetPixKey_ShouldTrimAndClearWhenBlank()
    {
        var clinic = new Clinic("Clínica", "+5511999999999", "Rua A, 100");

        clinic.SetPixKey("  dona@clinica.com ");
        Assert.Equal("dona@clinica.com", clinic.PixKey);

        clinic.SetPixKey(" ");
        Assert.Null(clinic.PixKey);
    }

    [Fact]
    public void SetInformation_ShouldStoreText()
    {
        var clinic = new Clinic("Clínica", "+5511999999999", "Rua A, 100");

        clinic.SetInformation("Estacionamento gratuito no local.");

        Assert.Equal("Estacionamento gratuito no local.", clinic.Information);
    }
}
