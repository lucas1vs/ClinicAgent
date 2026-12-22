using System.Net;
using System.Net.Http.Json;
using System.Text;
using ClinicAgent.API.Security;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Identity;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicAgent.Tests.Integration.Api;

public class AuthorizationTests : IClassFixture<DevelopmentApiFactory>
{
    // As únicas rotas abertas. Uma rota nova sem login faz este teste falhar.
    private static readonly string[] AnonymousRoutes =
    [
        "GET /health/ai",
        "GET /health/database",
        "GET api/google-calendar/callback",
        "POST api/auth/login",
        "POST api/auth/refresh",
        "POST api/dev/chat",
        "POST api/dev/test-email"
    ];

    private static readonly string[] AdminRoutes =
    [
        "DELETE api/clinics/{clinicId:guid}/users/{userId:guid}",
        "DELETE api/dev/conversations/{conversationId:guid}",
        "DELETE api/professionals/{professionalId:guid}/google-calendar",
        "DELETE api/schedule-blocks/{scheduleBlockId:guid}",
        "GET api/clinics/{clinicId:guid}/users",
        "GET api/professionals/{professionalId:guid}/google-calendar",
        "GET api/professionals/{professionalId:guid}/google-calendar/connect",
        "POST api/clinics",
        "POST api/clinics/{clinicId:guid}/privacy-notices",
        "POST api/clinics/{clinicId:guid}/professionals",
        "POST api/clinics/{clinicId:guid}/services",
        "POST api/clinics/{clinicId:guid}/users",
        "POST api/clinics/{clinicId:guid}/users/associations",
        "POST api/schedule-blocks",
        "PUT api/clinics/{clinicId:guid}",
        "PUT api/clinics/{clinicId:guid}/users/{userId:guid}/role",
        "PUT api/professionals/{professionalId:guid}/google-calendar",
        "PUT api/professionals/{professionalId:guid}/working-hours",
        "PUT api/services/{serviceId:guid}"
    ];

    private readonly DevelopmentApiFactory _factory;

    public AuthorizationTests(DevelopmentApiFactory factory)
    {
        _factory = factory;
    }

    private sealed record Route(string Method, RoutePattern Pattern, EndpointMetadataCollection Metadata)
    {
        public string Name => $"{Method} {Pattern.RawText}";

        public HttpRequestMessage ToRequest(Guid clinicId)
        {
            var path = string.Join('/', Pattern.PathSegments.Select(s => s.Parts[0] switch
            {
                RoutePatternParameterPart { Name: "clinicId" } => clinicId.ToString(),
                RoutePatternParameterPart => Guid.NewGuid().ToString(),
                RoutePatternLiteralPart literal => literal.Content,
                _ => throw new NotSupportedException()
            }));

            var request = new HttpRequestMessage(new HttpMethod(Method), "/" + path);

            if (Method is "POST" or "PUT")
                request.Content = new StringContent("{}", Encoding.UTF8, "application/json");

            return request;
        }
    }

    private List<Route> Routes()
    {
        _factory.CreateClient();

        return _factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(s => s.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods
                .Select(m => new Route(m, e.RoutePattern, e.Metadata)))
            .DistinctBy(r => r.Name)
            .ToList();
    }

    [Fact]
    public void AnonymousRoutes_ShouldBeOnlyTheExpectedOnes()
    {
        var anonymous = Routes().Where(r => r.Metadata.GetMetadata<IAllowAnonymous>() is not null).Select(r => r.Name);

        Assert.Equal(AnonymousRoutes.Order(StringComparer.Ordinal), anonymous.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task EveryOtherRoute_WithoutLogin_ShouldReturn401()
    {
        var client = _factory.CreateClient();
        var routes = Routes().Where(r => !AnonymousRoutes.Contains(r.Name)).ToList();
        Assert.True(routes.Count > 30);

        foreach (var route in routes)
        {
            var response = await client.SendAsync(route.ToRequest(Guid.NewGuid()));
            Assert.True(HttpStatusCode.Unauthorized == response.StatusCode, $"{route.Name}: {response.StatusCode}");
        }
    }

    [Fact]
    public async Task Receptionist_ShouldBeForbiddenExactlyOnAdminRoutes()
    {
        var admin = await _factory.CreateClinicAsync();
        var receptionist = await _factory.AddUserAsync(admin);
        // As rotas de sessão encerrariam o próprio login do teste.
        var routes = Routes().Where(r => !AnonymousRoutes.Contains(r.Name) && !r.Name.Contains("api/auth/")).ToList();

        var forbidden = new List<string>();
        foreach (var route in routes)
        {
            var response = await receptionist.Client.SendAsync(route.ToRequest(admin.ClinicId));
            Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);

            if (response.StatusCode == HttpStatusCode.Forbidden)
                forbidden.Add(route.Name);
        }

        Assert.Equal(AdminRoutes.Order(StringComparer.Ordinal), forbidden.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Admin_ShouldNotBeForbiddenOnAnyRoute()
    {
        var admin = await _factory.CreateClinicAsync();

        foreach (var route in Routes().Where(r => !AnonymousRoutes.Contains(r.Name) && !r.Name.Contains("api/auth/")))
        {
            var response = await admin.Client.SendAsync(route.ToRequest(admin.ClinicId));
            Assert.True(
                response.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden),
                $"{route.Name}: {response.StatusCode}");
        }
    }

    [Fact]
    public async Task Swagger_ShouldBeAvailableInDevelopment()
    {
        var response = await _factory.CreateClient().GetAsync("/swagger/v1/swagger.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"bearer\"", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task DevConversationRoutes_OutsideDevelopment_ShouldBeHiddenEvenWithLogin()
    {
        using var factory = new ApiFactory();
        var admin = await factory.CreateClinicAsync();

        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.Client.GetAsync("/api/dev/conversations/human")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.Client.DeleteAsync($"/api/dev/conversations/{Guid.NewGuid()}")).StatusCode);
    }

    // Uma rota anônima só enxerga dados se estiver marcada para isso.
    [Fact]
    public void SystemDataScope_ShouldBeOnlyOnGoogleCallbackAndDemoChat()
    {
        var marked = Routes().Where(r => r.Metadata.GetMetadata<SystemDataScopeAttribute>() is not null).Select(r => r.Name);

        Assert.Equal(["GET api/google-calendar/callback", "POST api/dev/chat"], marked.Order(StringComparer.Ordinal));
    }

    private sealed class CustomFactory(string environment, Dictionary<string, string> settings) : ApiFactory
    {
        protected override string EnvironmentName => environment;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);

            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("curta")]
    public void Production_WithoutStrongKey_ShouldNotStart(string key)
    {
        using var factory = new CustomFactory("Production", new() { ["Jwt:SigningKey"] = key });

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(exception);
        Assert.Contains("Jwt:SigningKey", exception.ToString());
    }

    [Fact]
    public async Task Development_WithoutKey_ShouldUseRandomKeyPerRun()
    {
        using var first = new CustomFactory("Development", new() { ["Jwt:SigningKey"] = "" });
        using var second = new CustomFactory("Development", new() { ["Jwt:SigningKey"] = "" });

        var admin = await first.CreateClinicAsync();

        Assert.Equal(HttpStatusCode.OK, (await admin.Client.GetAsync($"/api/clinics/{admin.ClinicId}")).StatusCode);
        Assert.NotEqual(
            first.Services.GetRequiredService<JwtOptions>().SigningKey,
            second.Services.GetRequiredService<JwtOptions>().SigningKey);
    }

    [Fact]
    public async Task Bootstrap_OnStartup_ShouldCreateFirstAdminOnlyWhenConfigured()
    {
        using var empty = new ApiFactory();
        empty.CreateClient();
        Assert.Equal(0, await CountUsersAsync(empty));

        using var configured = new CustomFactory("Production", new()
        {
            ["Bootstrap:AdminEmail"] = "dona@clinica.com",
            ["Bootstrap:AdminPassword"] = ApiFactory.Password,
            ["Bootstrap:ClinicName"] = "Clínica Nova",
            ["Bootstrap:ClinicPhoneNumber"] = "+5511900000000",
            ["Bootstrap:ClinicAddress"] = "Rua A, 1"
        });
        configured.CreateClient();
        Assert.Equal(1, await CountUsersAsync(configured));

        using var scope = configured.Services.CreateSystemScope();
        var clinic = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Clinics.SingleAsync();
        var login = await configured.LoginAsync("dona@clinica.com", clinic.ClinicId);
        Assert.Equal("ClinicAdmin", login.Tokens.Role);
    }

    private static async Task<int> CountUsersAsync(ApiFactory factory)
    {
        using var scope = factory.Services.CreateSystemScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.CountAsync();
    }
}
