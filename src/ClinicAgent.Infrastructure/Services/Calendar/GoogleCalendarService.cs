using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClinicAgent.Application.Abstractions.Services;

namespace ClinicAgent.Infrastructure.Services.Calendar;

// Integração com a API REST do Google Agenda (v3).
// Os eventos criados aqui levam a marca "clinicAgent" e são ignorados na leitura de horários ocupados,
// porque as consultas já vêm do banco (assim uma consulta cancelada nunca fica presa na agenda).
public sealed class GoogleCalendarService : ICalendarService
{
    public const string OwnEventMarker = "clinicAgent";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _httpClient;
    private readonly IGoogleAccessTokenProvider _tokenProvider;

    public GoogleCalendarService(
        HttpClient httpClient,
        IGoogleAccessTokenProvider tokenProvider,
        GoogleCalendarOptions options)
    {
        _httpClient = httpClient;
        _tokenProvider = tokenProvider;
        _httpClient.BaseAddress ??= new Uri(options.ApiBaseUrl);
    }

    public async Task<IReadOnlyList<BusyPeriod>> GetBusyPeriodsAsync(
        Guid professionalId,
        string calendarId,
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken cancellationToken = default)
    {
        var token = await GetTokenAsync(professionalId, cancellationToken);
        var busy = new List<BusyPeriod>();
        string? pageToken = null;

        do
        {
            var url = $"calendars/{Uri.EscapeDataString(calendarId)}/events" +
                      $"?timeMin={Uri.EscapeDataString(FormatUtc(fromUtc))}" +
                      $"&timeMax={Uri.EscapeDataString(FormatUtc(toUtc))}" +
                      "&singleEvents=true&maxResults=250" +
                      (pageToken is null ? "" : $"&pageToken={Uri.EscapeDataString(pageToken)}");

            using var request = CreateRequest(HttpMethod.Get, url, token);
            using var response = await SendAsync(request, cancellationToken);
            await EnsureSuccessAsync(response, "ler a agenda", cancellationToken);

            var page = await response.Content.ReadFromJsonAsync<EventList>(JsonOptions, cancellationToken)
                ?? new EventList();

            var calendarTimeZone = FindTimeZone(page.TimeZone);

            foreach (var item in page.Items ?? [])
            {
                if (!BlocksTime(item))
                    continue;

                var start = ToUtc(item.Start!, calendarTimeZone);
                var end = ToUtc(item.End!, calendarTimeZone);

                if (start is not null && end is not null && end > start)
                    busy.Add(new BusyPeriod(start.Value, end.Value));
            }

            pageToken = page.NextPageToken;
        }
        while (pageToken is not null);

        return busy;
    }

    public async Task<string> CreateEventAsync(
        Guid professionalId,
        string calendarId,
        CalendarEvent calendarEvent,
        CancellationToken cancellationToken = default)
    {
        var token = await GetTokenAsync(professionalId, cancellationToken);

        // Conta de serviço não pode convidar pessoas; só o login da dona da agenda pode.
        var invite = token.CanInvite && !string.IsNullOrWhiteSpace(calendarEvent.AttendeeEmail);

        var body = new EventItem
        {
            Id = calendarEvent.EventId,
            Summary = calendarEvent.Title,
            Description = calendarEvent.Description,
            Start = new EventTime { DateTime = FormatUtc(calendarEvent.StartUtc) },
            End = new EventTime { DateTime = FormatUtc(calendarEvent.EndUtc) },
            Attendees = invite ? [new EventAttendee { Email = calendarEvent.AttendeeEmail! }] : null,
            ExtendedProperties = new ExtendedProperties
            {
                Private = new Dictionary<string, string> { [OwnEventMarker] = "true" }
            }
        };

        var url = $"calendars/{Uri.EscapeDataString(calendarId)}/events" +
                  (invite ? "?sendUpdates=all" : "");

        using var request = CreateRequest(HttpMethod.Post, url, token);
        request.Content = JsonContent.Create(body, options: JsonOptions);

        using var response = await SendAsync(request, cancellationToken);

        // Id próprio já usado: o evento foi criado numa tentativa anterior.
        if (response.StatusCode == HttpStatusCode.Conflict && calendarEvent.EventId is not null)
            return await RecoverExistingEventAsync(calendarId, calendarEvent.EventId, token, cancellationToken);

        await EnsureSuccessAsync(response, "criar o evento", cancellationToken);

        var created = await response.Content.ReadFromJsonAsync<EventItem>(JsonOptions, cancellationToken);

        return created?.Id ?? throw new InvalidOperationException("O Google Agenda não retornou o id do evento.");
    }

    // Busca o evento que já existe com o nosso id. Se ele estiver apagado (status cancelled), restaura.
    private async Task<string> RecoverExistingEventAsync(
        string calendarId, string eventId, GoogleAccessToken token, CancellationToken cancellationToken)
    {
        var url = $"calendars/{Uri.EscapeDataString(calendarId)}/events/{Uri.EscapeDataString(eventId)}";

        using var getRequest = CreateRequest(HttpMethod.Get, url, token);
        using var getResponse = await SendAsync(getRequest, cancellationToken);
        await EnsureSuccessAsync(getResponse, "consultar o evento existente", cancellationToken);

        var existing = await getResponse.Content.ReadFromJsonAsync<EventItem>(JsonOptions, cancellationToken)
            ?? throw new CalendarUnavailableException("O Google Agenda não retornou o evento existente.");

        if (existing.Status == "cancelled")
        {
            using var patch = CreateRequest(HttpMethod.Patch, url, token);
            patch.Content = JsonContent.Create(new EventItem { Status = "confirmed" }, options: JsonOptions);
            using var patchResponse = await SendAsync(patch, cancellationToken);
            await EnsureSuccessAsync(patchResponse, "restaurar o evento", cancellationToken);
        }

        return eventId;
    }

    public async Task DeleteEventAsync(
        Guid professionalId,
        string calendarId,
        string eventId,
        CancellationToken cancellationToken = default)
    {
        var token = await GetTokenAsync(professionalId, cancellationToken);

        var url = $"calendars/{Uri.EscapeDataString(calendarId)}/events/{Uri.EscapeDataString(eventId)}" +
                  (token.CanInvite ? "?sendUpdates=all" : "");

        using var request = CreateRequest(HttpMethod.Delete, url, token);
        using var response = await SendAsync(request, cancellationToken);

        // Evento já apagado direto na agenda: nada a fazer.
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            return;

        await EnsureSuccessAsync(response, "apagar o evento", cancellationToken);
    }

    private static bool BlocksTime(EventItem item) =>
        item.Status != "cancelled" &&
        item.Transparency != "transparent" &&
        item.Start is not null &&
        item.End is not null &&
        item.ExtendedProperties?.Private?.ContainsKey(OwnEventMarker) != true;

    private static HttpRequestMessage CreateRequest(HttpMethod method, string url, GoogleAccessToken token)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return request;
    }

    private async Task<GoogleAccessToken> GetTokenAsync(Guid professionalId, CancellationToken cancellationToken)
    {
        try
        {
            return await _tokenProvider.GetAccessTokenAsync(professionalId, cancellationToken);
        }
        catch (CalendarUnavailableException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Ex.: a clínica removeu o acesso direto na conta Google (invalid_grant).
            throw new CalendarUnavailableException($"Não foi possível autenticar no Google Agenda: {exception.Message}");
        }
    }

    // Falha de rede ou de autenticação vira CalendarUnavailableException.
    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await _httpClient.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new CalendarUnavailableException($"Falha de comunicação com o Google Agenda: {exception.Message}");
        }
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response, string action, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        var detail = await response.Content.ReadAsStringAsync(cancellationToken);

        throw new CalendarUnavailableException(
            $"Não foi possível {action} no Google Agenda (HTTP {(int)response.StatusCode}): {detail}");
    }

    private static string FormatUtc(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    // Eventos com horário trazem o fuso; eventos de dia inteiro (ex.: feriado) usam o fuso da agenda.
    private static DateTime? ToUtc(EventTime time, TimeZoneInfo calendarTimeZone)
    {
        if (time.DateTime is not null &&
            DateTimeOffset.TryParse(time.DateTime, CultureInfo.InvariantCulture, DateTimeStyles.None, out var offset))
            return offset.UtcDateTime;

        if (time.Date is not null &&
            DateOnly.TryParseExact(time.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), calendarTimeZone);

        return null;
    }

    private static TimeZoneInfo FindTimeZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return TimeZoneInfo.Utc;

        return TimeZoneInfo.TryFindSystemTimeZoneById(id, out var timeZone) ? timeZone : TimeZoneInfo.Utc;
    }

    private sealed class EventList
    {
        public string? TimeZone { get; set; }
        public string? NextPageToken { get; set; }
        public List<EventItem>? Items { get; set; }
    }

    private sealed class EventItem
    {
        public string? Id { get; set; }
        public string? Status { get; set; }
        public string? Summary { get; set; }
        public string? Description { get; set; }
        public string? Transparency { get; set; }
        public EventTime? Start { get; set; }
        public EventTime? End { get; set; }
        public List<EventAttendee>? Attendees { get; set; }
        public ExtendedProperties? ExtendedProperties { get; set; }
    }

    private sealed class EventTime
    {
        public string? DateTime { get; set; }
        public string? Date { get; set; }
    }

    private sealed class EventAttendee
    {
        public string Email { get; set; } = null!;
    }

    private sealed class ExtendedProperties
    {
        public Dictionary<string, string>? Private { get; set; }
    }
}
