namespace ClinicAgent.Infrastructure.Services.Calendar;

// Configuração do Google Agenda (seção "GoogleCalendar"). Use uma das duas formas de acesso:
// - OAuth da conta dona da agenda (ClientId, ClientSecret, RefreshToken): permite convidar o paciente por e-mail.
// - Conta de serviço (ServiceAccountKeyPath): mais simples, mas o Google não deixa ela convidar pessoas.
public sealed class GoogleCalendarOptions
{
    public const string SectionName = "GoogleCalendar";

    public string? ClientId { get; set; }

    public string? ClientSecret { get; set; }

    public string? RefreshToken { get; set; }

    public string? ServiceAccountKeyPath { get; set; }

    public string ApiBaseUrl { get; set; } = "https://www.googleapis.com/calendar/v3/";

    public bool UsesOAuth =>
        !string.IsNullOrWhiteSpace(ClientId) &&
        !string.IsNullOrWhiteSpace(ClientSecret) &&
        !string.IsNullOrWhiteSpace(RefreshToken);

    public bool UsesServiceAccount => !string.IsNullOrWhiteSpace(ServiceAccountKeyPath);

    public bool IsConfigured => UsesOAuth || UsesServiceAccount;
}
