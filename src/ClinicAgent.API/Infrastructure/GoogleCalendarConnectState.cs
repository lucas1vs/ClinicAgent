using ClinicAgent.Infrastructure.Services.Calendar;
using Microsoft.AspNetCore.DataProtection;

namespace ClinicAgent.API.Infrastructure;

// "state" do login do Google: leva o profissional assinado e com validade curta,
// assim ninguém consegue ligar a própria conta Google à agenda de outro profissional.
public sealed class GoogleCalendarConnectState
{
    public const string CallbackPath = "/api/google-calendar/callback";

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly ITimeLimitedDataProtector _protector;
    private readonly GoogleCalendarOptions _options;

    public GoogleCalendarConnectState(IDataProtectionProvider provider, GoogleCalendarOptions options)
    {
        _protector = provider.CreateProtector("ClinicAgent.GoogleCalendar.Connect").ToTimeLimitedDataProtector();
        _options = options;
    }

    public string Create(Guid professionalId) =>
        _protector.Protect(professionalId.ToString("N"), Lifetime);

    public Guid? Read(string? state)
    {
        if (string.IsNullOrWhiteSpace(state))
            return null;

        try
        {
            return Guid.TryParseExact(_protector.Unprotect(state), "N", out var id) ? id : null;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    // Precisa ser exatamente um dos endereços cadastrados no Google Cloud.
    public string RedirectUri(HttpRequest request) =>
        !string.IsNullOrWhiteSpace(_options.RedirectUri)
            ? _options.RedirectUri
            : $"{request.Scheme}://{request.Host}{request.PathBase}{CallbackPath}";
}
