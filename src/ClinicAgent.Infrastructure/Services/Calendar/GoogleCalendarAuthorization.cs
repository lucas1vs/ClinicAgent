using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClinicAgent.Application.Abstractions.Services;

namespace ClinicAgent.Infrastructure.Services.Calendar;

// Login do Google (OAuth 2.0) para a clínica autorizar o acesso à agenda dela.
public sealed class GoogleCalendarAuthorization : IGoogleCalendarAuthorization
{
    // Eventos da agenda + e-mail da conta (para mostrar qual conta foi conectada).
    public const string Scopes = "openid email " + GoogleAccessTokenProvider.CalendarScope;

    private readonly HttpClient _httpClient;
    private readonly GoogleCalendarOptions _options;

    public GoogleCalendarAuthorization(HttpClient httpClient, GoogleCalendarOptions options)
    {
        _httpClient = httpClient;
        _options = options;
    }

    public bool IsConfigured => _options.HasOAuthClient;

    public string BuildAuthorizationUrl(string redirectUri, string state)
    {
        EnsureConfigured();

        var query = new Dictionary<string, string>
        {
            ["client_id"] = _options.ClientId!,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = Scopes,
            ["state"] = state,
            // offline + consent: o Google sempre devolve o refresh token (acesso permanente).
            ["access_type"] = "offline",
            ["prompt"] = "consent select_account",
            ["include_granted_scopes"] = "true"
        };

        return _options.AuthorizationEndpoint + "?" +
               string.Join("&", query.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
    }

    public async Task<GoogleAuthorizationResult> ExchangeCodeAsync(
        string code, string redirectUri, CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = _options.ClientId!,
            ["client_secret"] = _options.ClientSecret!,
            ["redirect_uri"] = redirectUri,
            ["grant_type"] = "authorization_code"
        });

        HttpResponseMessage response;

        try
        {
            response = await _httpClient.PostAsync(_options.TokenEndpoint, content, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new CalendarUnavailableException($"Falha de comunicação com o Google: {exception.Message}");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var detail = await response.Content.ReadAsStringAsync(cancellationToken);

                // Código expirado ou já usado: a clínica precisa clicar em conectar de novo.
                if ((int)response.StatusCode is >= 400 and < 500)
                    throw new ArgumentException($"O Google recusou a autorização. Tente conectar de novo. ({detail})");

                throw new CalendarUnavailableException(
                    $"O Google não respondeu ao conectar a agenda (HTTP {(int)response.StatusCode}).");
            }

            var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken)
                ?? throw new CalendarUnavailableException("O Google não retornou o acesso.");

            if (string.IsNullOrWhiteSpace(token.RefreshToken))
                throw new ArgumentException(
                    "O Google não liberou o acesso permanente. Remova o app em myaccount.google.com/permissions e conecte de novo.");

            if (token.Scope is not null && !token.Scope.Split(' ').Contains(GoogleAccessTokenProvider.CalendarScope))
                throw new ArgumentException("A permissão de acesso à agenda não foi marcada. Conecte de novo e marque a agenda.");

            var email = ReadEmail(token.IdToken)
                ?? throw new CalendarUnavailableException("O Google não informou o e-mail da conta conectada.");

            return new GoogleAuthorizationResult(email, token.RefreshToken);
        }
    }

    public async Task RevokeAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = refreshToken });
        using var response = await _httpClient.PostAsync(_options.RevokeEndpoint, content, cancellationToken);
    }

    // O id_token veio direto do Google por HTTPS (troca do código), então basta ler o e-mail dele.
    public static string? ReadEmail(string? idToken)
    {
        var parts = idToken?.Split('.');

        if (parts is not { Length: 3 })
            return null;

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');

            using var json = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));

            return json.RootElement.TryGetProperty("email", out var email) ? email.GetString() : null;
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            return null;
        }
    }

    private void EnsureConfigured()
    {
        if (!IsConfigured)
            throw new InvalidOperationException(
                "O login com Google não está configurado (GoogleCalendar:ClientId e ClientSecret).");
    }

    private sealed class TokenResponse
    {
        [JsonPropertyName("refresh_token")]
        public string? RefreshToken { get; set; }

        [JsonPropertyName("id_token")]
        public string? IdToken { get; set; }

        [JsonPropertyName("scope")]
        public string? Scope { get; set; }
    }
}
