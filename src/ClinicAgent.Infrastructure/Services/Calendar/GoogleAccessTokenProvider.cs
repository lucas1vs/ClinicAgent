using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;

namespace ClinicAgent.Infrastructure.Services.Calendar;

public interface IGoogleAccessTokenProvider
{
    Task<string> GetAccessTokenAsync(CancellationToken cancellationToken);
}

// Gera e renova o token de acesso do Google com a biblioteca oficial de autenticação.
public sealed class GoogleAccessTokenProvider : IGoogleAccessTokenProvider
{
    private const string CalendarScope = "https://www.googleapis.com/auth/calendar.events";

    private readonly Lazy<ITokenAccess> _credential;

    public GoogleAccessTokenProvider(GoogleCalendarOptions options)
    {
        _credential = new Lazy<ITokenAccess>(() => CreateCredential(options));
    }

    public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken) =>
        _credential.Value.GetAccessTokenForRequestAsync(cancellationToken: cancellationToken);

    private static ITokenAccess CreateCredential(GoogleCalendarOptions options)
    {
        if (options.UsesOAuth)
        {
            var flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
            {
                ClientSecrets = new ClientSecrets
                {
                    ClientId = options.ClientId,
                    ClientSecret = options.ClientSecret
                },
                Scopes = [CalendarScope]
            });

            return new UserCredential(flow, "clinic", new TokenResponse { RefreshToken = options.RefreshToken });
        }

        if (options.UsesServiceAccount)
        {
            return CredentialFactory
                .FromFile<ServiceAccountCredential>(options.ServiceAccountKeyPath!)
                .ToGoogleCredential()
                .CreateScoped(CalendarScope);
        }

        throw new InvalidOperationException("O Google Agenda não está configurado.");
    }
}
