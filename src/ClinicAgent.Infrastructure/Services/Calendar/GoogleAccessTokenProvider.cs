using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Infrastructure.Persistence.Context;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicAgent.Infrastructure.Services.Calendar;

// CanInvite: só o login da própria conta (OAuth) pode convidar o paciente; conta de serviço não.
public sealed record GoogleAccessToken(string Token, bool CanInvite);

public interface IGoogleAccessTokenProvider
{
    Task<GoogleAccessToken> GetAccessTokenAsync(Guid professionalId, CancellationToken cancellationToken);
}

// Gera e renova o token de acesso com a biblioteca oficial do Google.
// Ordem: conta conectada pelo profissional > conta fixa da configuração > conta de serviço.
public sealed class GoogleAccessTokenProvider : IGoogleAccessTokenProvider
{
    public const string CalendarScope = "https://www.googleapis.com/auth/calendar.events";

    private readonly GoogleCalendarOptions _options;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly Lazy<(ITokenAccess Credential, bool CanInvite)?> _fallback;

    // Uma credencial por profissional; a chave inclui o hash do token para trocar quando reconectar.
    private readonly ConcurrentDictionary<Guid, (string TokenHash, UserCredential Credential)> _credentials = new();

    public GoogleAccessTokenProvider(GoogleCalendarOptions options, IServiceScopeFactory scopeFactory)
    {
        _options = options;
        _scopeFactory = scopeFactory;
        _fallback = new Lazy<(ITokenAccess, bool)?>(CreateFallback);
    }

    public async Task<GoogleAccessToken> GetAccessTokenAsync(Guid professionalId, CancellationToken cancellationToken)
    {
        var refreshToken = await LoadRefreshTokenAsync(professionalId);

        if (refreshToken is not null && _options.HasOAuthClient)
        {
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));

            var entry = _credentials.AddOrUpdate(
                professionalId,
                _ => (hash, CreateUserCredential(refreshToken)),
                (_, current) => current.TokenHash == hash ? current : (hash, CreateUserCredential(refreshToken)));

            return new GoogleAccessToken(
                await entry.Credential.GetAccessTokenForRequestAsync(cancellationToken: cancellationToken), true);
        }

        _credentials.TryRemove(professionalId, out _);

        if (_fallback.Value is { } fallback)
        {
            return new GoogleAccessToken(
                await fallback.Credential.GetAccessTokenForRequestAsync(cancellationToken: cancellationToken),
                fallback.CanInvite);
        }

        throw new CalendarUnavailableException(
            "Este profissional ainda não conectou o Google Agenda. Use 'Conectar Google Agenda'.");
    }

    private async Task<string?> LoadRefreshTokenAsync(Guid professionalId)
    {
        // Também roda nas rotinas automáticas, que não têm usuário. Numa requisição vale a clínica do token.
        using var scope = _scopeFactory.CreateSystemScope();

        var connection = await scope.ServiceProvider
            .GetRequiredService<IGoogleCalendarConnectionRepository>()
            .GetByProfessionalIdAsync(professionalId);

        return connection is null
            ? null
            : scope.ServiceProvider.GetRequiredService<ISecretProtector>().Unprotect(connection.RefreshTokenEncrypted);
    }

    private UserCredential CreateUserCredential(string refreshToken)
    {
        var flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
        {
            ClientSecrets = new ClientSecrets
            {
                ClientId = _options.ClientId,
                ClientSecret = _options.ClientSecret
            },
            Scopes = [CalendarScope]
        });

        return new UserCredential(flow, "clinic", new TokenResponse { RefreshToken = refreshToken });
    }

    private (ITokenAccess, bool)? CreateFallback()
    {
        if (_options.UsesOAuth)
            return (CreateUserCredential(_options.RefreshToken!), true);

        if (_options.UsesServiceAccount)
        {
            var credential = CredentialFactory
                .FromFile<ServiceAccountCredential>(_options.ServiceAccountKeyPath!)
                .ToGoogleCredential()
                .CreateScoped(CalendarScope);

            return (credential, false);
        }

        return null;
    }
}
