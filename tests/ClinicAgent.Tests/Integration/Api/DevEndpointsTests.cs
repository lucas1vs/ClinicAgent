using System.Net;
using System.Net.Http.Json;

namespace ClinicAgent.Tests.Integration.Api;

public class DevEndpointsTests : IClassFixture<DevelopmentApiFactory>
{
    private readonly DevelopmentApiFactory _factory;

    public DevEndpointsTests(DevelopmentApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task TestEmail_InDevelopment_ShouldSend()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/dev/test-email",
            new { email = "domingoslucas81@gmail.com" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("domingoslucas81@gmail.com", _factory.Email.TestEmails);
    }
}

public class DevEndpointsOutsideDevelopmentTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public DevEndpointsOutsideDevelopmentTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task TestEmail_OutsideDevelopment_ShouldBeHidden()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/dev/test-email",
            new { email = "domingoslucas81@gmail.com" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(_factory.Email.TestEmails);
    }
}
