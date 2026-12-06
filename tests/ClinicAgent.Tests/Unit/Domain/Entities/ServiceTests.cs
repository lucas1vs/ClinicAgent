using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Tests.Unit.Domain.Entities;

public class ServiceTests
{
    [Fact]
    public void Constructor_WithValidData_ShouldCreateActiveService()
    {
        var service = new Service(Guid.NewGuid(), "Limpeza de pele", 40, 150m);

        Assert.NotEqual(Guid.Empty, service.ServiceId);
        Assert.Equal(TimeSpan.FromMinutes(40), service.Duration);
        Assert.Equal(150m, service.Price);
        Assert.True(service.IsActive);
    }

    [Fact]
    public void Constructor_WithEmptyClinic_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new Service(Guid.Empty, "Limpeza", 40, 150m));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(Service.MaxDurationMinutes + 1)]
    public void Constructor_WithInvalidDuration_ShouldThrowArgumentException(int duration)
    {
        Assert.Throws<ArgumentException>(() => new Service(Guid.NewGuid(), "Limpeza", duration, 150m));
    }

    [Fact]
    public void Constructor_WithNegativePrice_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new Service(Guid.NewGuid(), "Limpeza", 40, -1m));
    }

    [Fact]
    public void Deactivate_ShouldMarkAsInactive()
    {
        var service = new Service(Guid.NewGuid(), "Limpeza", 40, 150m);

        service.Deactivate();

        Assert.False(service.IsActive);
    }
}
