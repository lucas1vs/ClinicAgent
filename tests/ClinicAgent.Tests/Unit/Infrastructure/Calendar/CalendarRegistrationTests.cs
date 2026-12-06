using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Infrastructure;
using ClinicAgent.Infrastructure.Services.Calendar;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicAgent.Tests.Unit.Infrastructure.Calendar;

public class CalendarRegistrationTests
{
    private static ICalendarService Resolve(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ICalendarService>();
    }

    [Fact]
    public void WithoutConfiguration_ShouldUseNullCalendar()
    {
        Assert.IsType<NullCalendarService>(Resolve([]));
    }

    [Fact]
    public void WithOAuthConfiguration_ShouldUseGoogleCalendar()
    {
        var service = Resolve(new()
        {
            ["GoogleCalendar:ClientId"] = "id",
            ["GoogleCalendar:ClientSecret"] = "secret",
            ["GoogleCalendar:RefreshToken"] = "refresh"
        });

        Assert.IsType<GoogleCalendarService>(service);
    }

    [Fact]
    public void WithOnlyClient_ShouldUseGoogleCalendarForConnectedClinics()
    {
        var service = Resolve(new()
        {
            ["GoogleCalendar:ClientId"] = "id",
            ["GoogleCalendar:ClientSecret"] = "secret"
        });

        Assert.IsType<GoogleCalendarService>(service);
    }
}
