using System.Net;
using System.Text;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Infrastructure.Services.Calendar;

namespace ClinicAgent.Tests.Unit.Infrastructure.Calendar;

public class GoogleCalendarAuthorizationTests
{
    private sealed class FakeHandler(HttpStatusCode status, string json) : HttpMessageHandler
    {
        public List<(Uri Uri, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!, await request.Content!.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static readonly GoogleCalendarOptions Options = new() { ClientId = "client-id", ClientSecret = "client-secret" };

    private const string RedirectUri = "http://localhost:8080/api/google-calendar/callback";

    // id_token falso só com o payload (o e-mail da conta conectada).
    private static string IdToken(string email)
    {
        static string Encode(string text) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        return $"{Encode("{\"alg\":\"RS256\"}")}.{Encode($"{{\"email\":\"{email}\",\"email_verified\":true}}")}.assinatura";
    }

    private static string TokenJson(string? refreshToken, string scope = "openid email " + GoogleAccessTokenProvider.CalendarScope) =>
        $$"""
        {
          "access_token": "acesso",
          "expires_in": 3599,
          {{(refreshToken is null ? "" : $"\"refresh_token\": \"{refreshToken}\",")}}
          "scope": "{{scope}}",
          "id_token": "{{IdToken("Clinica@Gmail.com")}}"
        }
        """;

    [Fact]
    public void BuildAuthorizationUrl_ShouldAskOfflineAccessToTheCalendar()
    {
        var authorization = new GoogleCalendarAuthorization(new HttpClient(), Options);

        var url = authorization.BuildAuthorizationUrl(RedirectUri, "estado-assinado");

        Assert.StartsWith("https://accounts.google.com/o/oauth2/v2/auth?", url);
        Assert.Contains("client_id=client-id", url);
        Assert.Contains("redirect_uri=" + Uri.EscapeDataString(RedirectUri), url);
        Assert.Contains("response_type=code", url);
        Assert.Contains("access_type=offline", url);
        Assert.Contains("prompt=consent", url);
        Assert.Contains("state=estado-assinado", url);
        Assert.Contains(Uri.EscapeDataString(GoogleAccessTokenProvider.CalendarScope), url);
        Assert.DoesNotContain("client-secret", url);
    }

    [Fact]
    public async Task ExchangeCode_ShouldReturnRefreshTokenAndAccountEmail()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, TokenJson("1//refresh"));
        var authorization = new GoogleCalendarAuthorization(new HttpClient(handler), Options);

        var result = await authorization.ExchangeCodeAsync("codigo", RedirectUri);

        Assert.Equal("1//refresh", result.RefreshToken);
        Assert.Equal("Clinica@Gmail.com", result.GoogleAccountEmail);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://oauth2.googleapis.com/token", request.Uri.ToString());
        Assert.Contains("grant_type=authorization_code", request.Body);
        Assert.Contains("code=codigo", request.Body);
        Assert.Contains("client_secret=client-secret", request.Body);
    }

    [Fact]
    public async Task ExchangeCode_WithoutRefreshToken_ShouldAskToReconnect()
    {
        var authorization = new GoogleCalendarAuthorization(
            new HttpClient(new FakeHandler(HttpStatusCode.OK, TokenJson(null))), Options);

        await Assert.ThrowsAsync<ArgumentException>(() => authorization.ExchangeCodeAsync("codigo", RedirectUri));
    }

    [Fact]
    public async Task ExchangeCode_WithoutCalendarPermission_ShouldFail()
    {
        var authorization = new GoogleCalendarAuthorization(
            new HttpClient(new FakeHandler(HttpStatusCode.OK, TokenJson("1//refresh", "openid email"))), Options);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => authorization.ExchangeCodeAsync("codigo", RedirectUri));
        Assert.Contains("agenda", exception.Message);
    }

    [Fact]
    public async Task ExchangeCode_InvalidCode_ShouldBeBadRequest()
    {
        var authorization = new GoogleCalendarAuthorization(
            new HttpClient(new FakeHandler(HttpStatusCode.BadRequest, """{ "error": "invalid_grant" }""")), Options);

        await Assert.ThrowsAsync<ArgumentException>(() => authorization.ExchangeCodeAsync("velho", RedirectUri));
    }

    [Fact]
    public async Task ExchangeCode_GoogleDown_ShouldBeUnavailable()
    {
        var authorization = new GoogleCalendarAuthorization(
            new HttpClient(new FakeHandler(HttpStatusCode.BadGateway, "{}")), Options);

        await Assert.ThrowsAsync<CalendarUnavailableException>(() => authorization.ExchangeCodeAsync("codigo", RedirectUri));
    }

    [Fact]
    public void WithoutClient_ShouldNotBeConfigured()
    {
        var authorization = new GoogleCalendarAuthorization(new HttpClient(), new GoogleCalendarOptions());

        Assert.False(authorization.IsConfigured);
        Assert.Throws<InvalidOperationException>(() => authorization.BuildAuthorizationUrl(RedirectUri, "s"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("so-uma-parte")]
    [InlineData("a.!!!.c")]
    public void ReadEmail_InvalidToken_ShouldReturnNull(string? idToken)
    {
        Assert.Null(GoogleCalendarAuthorization.ReadEmail(idToken));
    }
}
