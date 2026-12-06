namespace ClinicAgent.Infrastructure.Services.Calendar;

// Configuração do Google Agenda (seção "GoogleCalendar").
// - ClientId + ClientSecret: app do Google Cloud. Cada clínica conecta a própria conta pelo botão
//   "Conectar Google Agenda" e o acesso fica guardado (criptografado) por profissional.
// - RefreshToken (opcional): conta fixa usada por quem ainda não conectou (modo antigo, uma clínica só).
// - ServiceAccountKeyPath (opcional): conta de serviço; não consegue convidar o paciente por e-mail.
public sealed class GoogleCalendarOptions
{
    public const string SectionName = "GoogleCalendar";

    public string? ClientId { get; set; }

    public string? ClientSecret { get; set; }

    public string? RefreshToken { get; set; }

    public string? ServiceAccountKeyPath { get; set; }

    // Endereço de retorno do login do Google. Vazio = calculado a partir da requisição.
    public string? RedirectUri { get; set; }

    public string ApiBaseUrl { get; set; } = "https://www.googleapis.com/calendar/v3/";

    public string AuthorizationEndpoint { get; set; } = "https://accounts.google.com/o/oauth2/v2/auth";

    public string TokenEndpoint { get; set; } = "https://oauth2.googleapis.com/token";

    public string RevokeEndpoint { get; set; } = "https://oauth2.googleapis.com/revoke";

    public bool HasOAuthClient =>
        !string.IsNullOrWhiteSpace(ClientId) &&
        !string.IsNullOrWhiteSpace(ClientSecret);

    public bool UsesOAuth => HasOAuthClient && !string.IsNullOrWhiteSpace(RefreshToken);

    public bool UsesServiceAccount => !string.IsNullOrWhiteSpace(ServiceAccountKeyPath);

    public bool IsConfigured => HasOAuthClient || UsesServiceAccount;
}
