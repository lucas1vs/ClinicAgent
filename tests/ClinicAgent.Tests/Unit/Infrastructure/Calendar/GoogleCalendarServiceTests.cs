using System.Net;
using System.Text;
using System.Text.Json;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Infrastructure.Services.Calendar;

namespace ClinicAgent.Tests.Unit.Infrastructure.Calendar;

public class GoogleCalendarServiceTests
{
    private sealed class FakeTokenProvider(bool canInvite) : IGoogleAccessTokenProvider
    {
        public List<Guid> Professionals { get; } = [];

        public Task<GoogleAccessToken> GetAccessTokenAsync(Guid professionalId, CancellationToken cancellationToken)
        {
            Professionals.Add(professionalId);
            return Task.FromResult(new GoogleAccessToken("token-teste", canInvite));
        }
    }

    private sealed class FailingTokenProvider : IGoogleAccessTokenProvider
    {
        public Task<GoogleAccessToken> GetAccessTokenAsync(Guid professionalId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("invalid_grant");
    }

    private static readonly Guid ProfessionalId = Guid.NewGuid();

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new();

        public List<(HttpMethod Method, Uri Uri, string? Body, string? Auth)> Requests { get; } = [];

        public void Enqueue(HttpStatusCode status, string json = "{}") =>
            _responses.Enqueue(new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri!, body, request.Headers.Authorization?.ToString()));
            return _responses.Dequeue();
        }
    }

    // OAuth (conta conectada pela clínica) pode convidar; conta de serviço não.
    private const bool OAuth = true;
    private const bool ServiceAccount = false;

    private static (GoogleCalendarService Service, FakeHandler Handler) Create(bool canInvite)
    {
        var handler = new FakeHandler();
        var service = new GoogleCalendarService(
            new HttpClient(handler), new FakeTokenProvider(canInvite), new GoogleCalendarOptions());
        return (service, handler);
    }

    private static readonly DateTime From = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime To = new(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task GetBusyPeriods_ShouldReadEventsAndSkipFreeCancelledAndOwnEvents()
    {
        var (service, handler) = Create(OAuth);
        handler.Enqueue(HttpStatusCode.OK, """
        {
          "timeZone": "America/Sao_Paulo",
          "nextPageToken": "p2",
          "items": [
            { "id": "a", "start": { "dateTime": "2026-12-08T09:00:00-03:00" }, "end": { "dateTime": "2026-12-08T10:30:00-03:00" } },
            { "id": "b", "transparency": "transparent", "start": { "dateTime": "2026-12-08T11:00:00-03:00" }, "end": { "dateTime": "2026-12-08T12:00:00-03:00" } },
            { "id": "c", "status": "cancelled", "start": { "dateTime": "2026-12-08T13:00:00-03:00" }, "end": { "dateTime": "2026-12-08T14:00:00-03:00" } },
            { "id": "d", "extendedProperties": { "private": { "clinicAgent": "true" } }, "start": { "dateTime": "2026-12-08T15:00:00-03:00" }, "end": { "dateTime": "2026-12-08T16:00:00-03:00" } }
          ]
        }
        """);
        handler.Enqueue(HttpStatusCode.OK, """
        {
          "timeZone": "America/Sao_Paulo",
          "items": [
            { "id": "e", "start": { "date": "2026-12-09" }, "end": { "date": "2026-12-10" } }
          ]
        }
        """);

        var busy = await service.GetBusyPeriodsAsync(ProfessionalId, "agenda@clinica.com", From, To);

        Assert.Equal(2, busy.Count);
        Assert.Equal(new BusyPeriod(new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 8, 13, 30, 0, DateTimeKind.Utc)), busy[0]);
        // Dia inteiro no fuso da agenda (São Paulo, UTC-3).
        Assert.Equal(new BusyPeriod(new DateTime(2026, 12, 9, 3, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 10, 3, 0, 0, DateTimeKind.Utc)), busy[1]);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("calendars/agenda%40clinica.com/events", handler.Requests[0].Uri.ToString());
        Assert.Contains("timeMin=2026-12-08T00%3A00%3A00Z", handler.Requests[0].Uri.ToString());
        Assert.Contains("singleEvents=true", handler.Requests[0].Uri.ToString());
        Assert.Contains("pageToken=p2", handler.Requests[1].Uri.ToString());
        Assert.Equal("Bearer token-teste", handler.Requests[0].Auth);
    }

    [Fact]
    public async Task CreateEvent_WithOAuth_ShouldInvitePatientAndMarkEvent()
    {
        var (service, handler) = Create(OAuth);
        handler.Enqueue(HttpStatusCode.OK, """{ "id": "evento-1" }""");

        var id = await service.CreateEventAsync(ProfessionalId, "agenda", new CalendarEvent(
            "Limpeza de pele - Maria Silva", "Agendado pelo ClinicAgent.",
            new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 8, 13, 0, 0, DateTimeKind.Utc),
            "maria@email.com"));

        Assert.Equal("evento-1", id);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Contains("sendUpdates=all", request.Uri.ToString());

        using var json = JsonDocument.Parse(request.Body!);
        var root = json.RootElement;
        Assert.Equal("2026-12-08T12:00:00Z", root.GetProperty("start").GetProperty("dateTime").GetString());
        Assert.Equal("maria@email.com", root.GetProperty("attendees")[0].GetProperty("email").GetString());
        Assert.Equal("true", root.GetProperty("extendedProperties").GetProperty("private").GetProperty("clinicAgent").GetString());
    }

    [Fact]
    public async Task CreateEvent_WithOwnId_ShouldSendId()
    {
        var (service, handler) = Create(ServiceAccount);
        handler.Enqueue(HttpStatusCode.OK, """{ "id": "ca123456" }""");

        var id = await service.CreateEventAsync(ProfessionalId, "agenda", new CalendarEvent(
            "Consulta", null, From, From.AddHours(1), null, "ca123456"));

        Assert.Equal("ca123456", id);
        using var json = JsonDocument.Parse(Assert.Single(handler.Requests).Body!);
        Assert.Equal("ca123456", json.RootElement.GetProperty("id").GetString());
    }

    [Fact]
    public async Task CreateEvent_WhenOwnIdAlreadyExists_ShouldReturnExistingEventWithoutDuplicating()
    {
        var (service, handler) = Create(ServiceAccount);
        handler.Enqueue(HttpStatusCode.Conflict, """{ "error": { "code": 409 } }""");
        handler.Enqueue(HttpStatusCode.OK, """{ "id": "ca123456", "status": "confirmed" }""");

        var id = await service.CreateEventAsync(ProfessionalId, "agenda", new CalendarEvent(
            "Consulta", null, From, From.AddHours(1), null, "ca123456"));

        Assert.Equal("ca123456", id);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(HttpMethod.Get, handler.Requests[1].Method);
        Assert.EndsWith("/events/ca123456", handler.Requests[1].Uri.AbsolutePath);
    }

    [Fact]
    public async Task CreateEvent_WhenOwnIdExistsButWasCancelled_ShouldRestoreIt()
    {
        var (service, handler) = Create(ServiceAccount);
        handler.Enqueue(HttpStatusCode.Conflict);
        handler.Enqueue(HttpStatusCode.OK, """{ "id": "ca123456", "status": "cancelled" }""");
        handler.Enqueue(HttpStatusCode.OK, """{ "id": "ca123456", "status": "confirmed" }""");

        await service.CreateEventAsync(ProfessionalId, "agenda", new CalendarEvent(
            "Consulta", null, From, From.AddHours(1), null, "ca123456"));

        Assert.Equal(HttpMethod.Patch, handler.Requests[2].Method);
        Assert.Contains("\"status\":\"confirmed\"", handler.Requests[2].Body);
    }

    [Fact]
    public async Task CreateEvent_WithServiceAccount_ShouldNotInvite()
    {
        var (service, handler) = Create(ServiceAccount);
        handler.Enqueue(HttpStatusCode.OK, """{ "id": "evento-1" }""");

        await service.CreateEventAsync(ProfessionalId, "agenda", new CalendarEvent(
            "Consulta", null, From, From.AddHours(1), "maria@email.com"));

        var request = Assert.Single(handler.Requests);
        Assert.DoesNotContain("sendUpdates", request.Uri.ToString());
        Assert.DoesNotContain("attendees", request.Body);
    }

    [Fact]
    public async Task DeleteEvent_AlreadyRemoved_ShouldNotThrow()
    {
        var (service, handler) = Create(OAuth);
        handler.Enqueue(HttpStatusCode.Gone);

        await service.DeleteEventAsync(ProfessionalId, "agenda", "evento-1");

        Assert.Equal(HttpMethod.Delete, Assert.Single(handler.Requests).Method);
    }

    [Fact]
    public async Task Errors_ShouldBecomeCalendarUnavailableException()
    {
        var (service, handler) = Create(OAuth);
        handler.Enqueue(HttpStatusCode.Forbidden, """{ "error": { "message": "sem permissão" } }""");

        await Assert.ThrowsAsync<CalendarUnavailableException>(() =>
            service.GetBusyPeriodsAsync(ProfessionalId, "agenda", From, To));
    }

    [Fact]
    public async Task ShouldAskTokenForTheProfessional()
    {
        var handler = new FakeHandler();
        var tokens = new FakeTokenProvider(true);
        var service = new GoogleCalendarService(new HttpClient(handler), tokens, new GoogleCalendarOptions());
        handler.Enqueue(HttpStatusCode.OK, """{ "items": [] }""");

        await service.GetBusyPeriodsAsync(ProfessionalId, "primary", From, To);

        Assert.Equal([ProfessionalId], tokens.Professionals);
        Assert.Contains("calendars/primary/events", Assert.Single(handler.Requests).Uri.ToString());
    }

    [Fact]
    public async Task RevokedAccess_ShouldBecomeCalendarUnavailableException()
    {
        var service = new GoogleCalendarService(
            new HttpClient(new FakeHandler()), new FailingTokenProvider(), new GoogleCalendarOptions());

        await Assert.ThrowsAsync<CalendarUnavailableException>(() =>
            service.GetBusyPeriodsAsync(ProfessionalId, "primary", From, To));
    }
}
